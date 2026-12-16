using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Twin;

// Sign-in for the online OneDrive: Microsoft identity platform v2, authorization code + PKCE, loopback redirect, no client
// secret (the app is a public client with a built-in application ID). Nothing but login.microsoftonline.com is
// contacted. The listener lives only while the browser page is open (2 min at most, Esc cancels), is bound to the loopback address
// and accepts one request carrying the random `state` that was sent. The refresh token is kept in
// %LOCALAPPDATA%\Twin\online.dat, encrypted for the current Windows user (DPAPI); the access token only in memory.
internal static class OnlineAuth
{
    private const string Authority = "https://login.microsoftonline.com/consumers/oauth2/v2.0/";
    private const string Scopes = "Files.ReadWrite.All offline_access";
    internal static HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly object Gate = new(), Flow = new();
    private static string? _access, _refresh;
    private static DateTime _expires;
    private static string _account = "";                 // made anew at every sign-in and kept next to the token: tells another account (also one another window signed in to)
    private static DateTime _stamp;                       // the token file as this window knows it
    private static bool _read;

    // Changes with the account: what was learned about the old one (its drive) does not count any more.
    public static string Account { get { lock (Gate) { Load(); return _account; } } }

    public static Action<string> OpenBrowser = url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });      // the system default browser (replaced by the diagnostic)
    public static Func<string?>? AskClientId;            // set by MainForm: asks for the application (client) ID (runs on the UI thread)
    public static Action<string>? Notify;                // progress text for the user ("Sign in in the browser...")

    internal static string? StoreDir;      // diagnostics only: keeps the test away from the real sign-in
    private static string StorePath => StoreDir != null ? Path.Combine(StoreDir, "online.dat") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Twin", "online.dat");

    public static bool SignedIn { get { lock (Gate) { Load(); return _refresh != null; } } }

    public static void SignOut()
    {
        lock (Gate)
        {
            _access = _refresh = null; _expires = default; _account = ""; _read = true;
            try { File.Delete(StorePath); } catch { }
            _stamp = Stamp();
        }
    }

    // A valid access token (refreshed or, when there is no usable refresh token, signed in interactively). Blocks: call it from a pool thread.
    // `Gate` only protects the fields and is never held while waiting (browser, network, dialogs): the UI thread asks `SignedIn` while a sign-in is pending.
    // `Flow` serialises refreshes and sign-ins, so concurrent requests wait for one sign-in instead of opening several.
    public static string GetToken(bool forceRefresh = false)
    {
        lock (Gate) { Load(); if (Fresh(forceRefresh)) return _access!; }
        var clientId = ClientId();
        // A sign-in is already waiting for the browser (the page was closed, or hides behind other windows): ask again by opening the same page.
        bool queued = false;
        if (_pendingUrl is { } again) { queued = true; Notify?.Invoke("Sign in to OneDrive in your browser… (Esc cancels)"); try { OpenBrowser(again); } catch { } }
        lock (Flow)
        {
            string? rt;
            lock (Gate) { if (Fresh(forceRefresh)) return _access!; rt = _refresh; }
            // the sign-in this request queued behind has ended without a token (cancelled / timed out): do not start another one on its own
            if (queued) throw new OnlineException(_lastFailure ?? "Sign-in cancelled", offline: true);
            for (int i = 0; i < 3 && rt != null && Refresh(clientId, rt); i++) lock (Gate) { if (_access != null) return _access; rt = _refresh; }      // none: another window has signed in with another account meanwhile
            try { SignIn(clientId); }
            catch (OnlineException ex) { _lastFailure = ex.Message; throw; }
            catch (Exception ex) { _lastFailure = "Sign-in failed: " + ex.Message; throw new OnlineException(_lastFailure, offline: true); }      // no browser could be opened
            finally { _cancel = null; _pendingUrl = null; }
            lock (Gate) return _access!;
        }
    }

    private static bool Fresh(bool force) => !force && _access != null && DateTime.UtcNow < _expires - TimeSpan.FromMinutes(2);

    // Escape while Twin waits for the browser: gives up the sign-in.
    private static CancellationTokenSource? _cancel;
    private static volatile string? _pendingUrl, _lastFailure;      // the page a pending sign-in waits for; why the last one ended
    public static bool Waiting => _cancel != null;
    public static bool CancelSignIn() { var c = _cancel; if (c == null) return false; c.Cancel(); return true; }

    // Application (client) ID of the app registration shipped with Twin. It is public by design (a public client: PKCE, no secret).
    // `Settings.OnlineClientId` overrides it, for a registration of one's own; with neither, Twin asks for one.
    private const string BuiltInClientId = "f8e63399-9e90-42d6-8e03-4c38a7b34b65";

    private static string ClientId()
    {
        var s = OnlineDrive.Config ?? throw new OnlineException("OneDrive is not available");
        if (!Guid.TryParse(s.OnlineClientId, out _) && Guid.TryParse(BuiltInClientId, out _)) return BuiltInClientId;
        if (!Guid.TryParse(s.OnlineClientId, out _))
        {
            var id = AskClientId?.Invoke()?.Trim();
            if (!Guid.TryParse(id, out _)) throw new OnlineException("OneDrive needs the application (client) ID of your own app registration - see the README");
            s.Change(x => x.OnlineClientId = id);
        }
        return s.OnlineClientId!;
    }

    // ---- interactive sign-in ----
    private static void SignIn(string clientId)
    {
        var verifier = B64(RandomNumberGenerator.GetBytes(32));
        var challenge = B64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = B64(RandomNumberGenerator.GetBytes(16));
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        var redirect = $"http://localhost:{port}/";
        using var listener = new HttpListener();
        listener.Prefixes.Add(redirect);
        listener.Start();
        var url = Authority + "authorize?" + Form(("client_id", clientId), ("response_type", "code"), ("redirect_uri", redirect), ("response_mode", "query"),
            ("scope", Scopes), ("state", state), ("code_challenge", challenge), ("code_challenge_method", "S256"), ("prompt", "select_account"));
        Notify?.Invoke("Sign in to OneDrive in your browser… (Esc cancels)");
        _pendingUrl = url;
        OpenBrowser(url);

        string? code = null, error = null;
        using var cts = new CancellationTokenSource(); _cancel = cts;
        var deadline = DateTime.UtcNow.AddMinutes(2);
        while (code == null && error == null)
        {
            var next = listener.GetContextAsync();
            var left = deadline - DateTime.UtcNow;
            bool got;
            try { got = left > TimeSpan.Zero && next.Wait(left, cts.Token); }
            catch (OperationCanceledException) { throw new OnlineException("Sign-in cancelled", offline: true); }
            if (!got) throw new OnlineException("Sign-in timed out", offline: true);
            var ctx = next.Result;
            var q = ctx.Request.QueryString;
            bool mine = ctx.Request.HttpMethod == "GET" && q["state"] == state && (q["code"] != null || q["error"] != null);
            if (mine) { code = q["code"]; error = q["error_description"] ?? q["error"]; }
            try
            {
                ctx.Response.StatusCode = mine ? 200 : 404;
                if (mine)
                {
                    var page = Encoding.UTF8.GetBytes(code != null ? "<html><body style='font-family:Segoe UI;padding:2em'>Signed in. You can close this tab and return to Twin.</body></html>"
                                                                   : "<html><body style='font-family:Segoe UI;padding:2em'>Sign-in failed. You can close this tab.</body></html>");
                    ctx.Response.ContentType = "text/html; charset=utf-8"; ctx.Response.OutputStream.Write(page);
                }
                ctx.Response.Close();
            }
            catch { }
        }
        if (code == null) throw new OnlineException("Sign-in failed: " + error, offline: true);
        Token(Form(("client_id", clientId), ("scope", Scopes), ("code", code), ("redirect_uri", redirect), ("grant_type", "authorization_code"), ("code_verifier", verifier)), Guid.NewGuid().ToString("N"));
        Notify?.Invoke("Signed in to OneDrive");
    }

    private static bool Refresh(string clientId, string refresh)
    {
        try { Token(Form(("client_id", clientId), ("scope", Scopes), ("refresh_token", refresh), ("grant_type", "refresh_token"))); return true; }
        catch (OnlineException ex) when (ex.Data.Contains("grant")) { return false; }     // refresh token expired / revoked: sign in again
    }

    private static void Token(string body, string? account = null)      // account: a new sign-in
    {
        string before; lock (Gate) before = _account;
        HttpResponseMessage r;
        try { r = Http.PostAsync(Authority + "token", new StringContent(body, Encoding.ASCII, "application/x-www-form-urlencoded")).GetAwaiter().GetResult(); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { throw new OnlineException("No connection to the Microsoft sign-in service", offline: true); }
        using (r)
        {
            using var doc = JsonDocument.Parse(r.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            var root = doc.RootElement;
            if (!r.IsSuccessStatusCode)
            {
                var err = root.TryGetProperty("error", out var e) ? e.GetString() : "error";
                var ex = new OnlineException("Sign-in failed: " + (root.TryGetProperty("error_description", out var d) ? d.GetString()?.Split('\n')[0] : err));
                if (err is "invalid_grant" or "interaction_required") ex.Data["grant"] = true;
                throw ex;
            }
            var access = root.GetProperty("access_token").GetString(); int secs = root.GetProperty("expires_in").GetInt32();
            lock (Gate)
            {
                if (account != null) _account = account;
                else { Load(); if (_refresh == null) throw new OnlineException("Signed out of OneDrive", offline: true); if (_account != before) return; }      // signed out while the token was renewed: do not bring it back; another account: this answer is not for it
                _access = access; _expires = DateTime.UtcNow.AddSeconds(secs);
                if (root.TryGetProperty("refresh_token", out var rt) && rt.GetString() is { Length: > 0 } nr) { _refresh = nr; Save(); }
            }
        }
    }

    // ---- storage ----
    private static void Load()
    {
        var now = Stamp();
        if (_read && now == _stamp) return;
        _read = true; _stamp = now;      // first time, or another window has signed in, signed out or renewed the token
        string? refresh = null, account = "";
        try
        {
            if (File.Exists(StorePath))
            {
                var kept = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(StorePath), null, DataProtectionScope.CurrentUser)).Split('\n');
                refresh = kept[0]; account = kept.Length > 1 ? kept[1] : "";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _read = false; return; }      // another window is writing it: what is known stays, look again next time
        catch { }      // not readable on this account: signed out
        if (refresh == null || account != _account) _access = null;
        _refresh = refresh; _account = account;
    }

    private static DateTime Stamp() { try { return File.GetLastWriteTimeUtc(StorePath); } catch { return default; } }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            var fresh = StorePath + ".new";      // other windows never see half of it
            File.WriteAllBytes(fresh, ProtectedData.Protect(Encoding.UTF8.GetBytes(_refresh + "\n" + _account), null, DataProtectionScope.CurrentUser));
            File.Move(fresh, StorePath, overwrite: true);
        }
        catch { }
        _stamp = Stamp();
    }

    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string Form(params (string K, string V)[] p) => string.Join("&", p.Select(x => Uri.EscapeDataString(x.K) + "=" + Uri.EscapeDataString(x.V)));
}
