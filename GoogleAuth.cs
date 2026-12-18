using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Twin;

// Sign-in for Google Drive: OAuth 2.0 for installed apps, authorization code + PKCE, loopback redirect (127.0.0.1). One account.
// Google gives no public client ID that Twin could ship: the user makes an OAuth client of type "Desktop app" in a Google Cloud project of their
// own (see README) and Twin keeps its ID and secret in settings.json (for an installed app the secret is not secret, Google asks for it all the same).
// Only accounts.google.com and oauth2.googleapis.com are contacted here. The listener lives only while the browser page is open (2 min at most,
// Esc cancels) and accepts one request carrying the random `state` that was sent. The refresh token is kept in %LOCALAPPDATA%\Twin\google.dat,
// encrypted for the current Windows user (DPAPI); the access token only in memory.
internal static class GoogleAuth
{
    private const string AuthUrl = "https://accounts.google.com/o/oauth2/v2/auth", TokenUrl = "https://oauth2.googleapis.com/token";
    private const string Scopes = "https://www.googleapis.com/auth/drive openid email";
    internal static HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public static Action<string> OpenBrowser = url => OnlineAuth.OpenBrowser(url);
    public static Func<(string Id, string Secret)?>? AskClient;      // set by MainForm: asks for the client ID and secret (runs on the UI thread)
    public static Action<string>? Notify;

    // `Gate` only protects the fields and is never held while waiting (browser, network, dialogs): the UI thread asks `SignedIn` while a sign-in is
    // pending. `Flow` serialises refreshes and sign-ins, so concurrent requests wait for one sign-in instead of opening several.
    private static readonly object Gate = new(), Flow = new();
    private static string? _access, _refresh; private static DateTime _expires;
    private static string _id = "", _name = "";      // _id is made anew at every sign-in: tells the account of the paths in a cache from another one
    private static DateTime _stamp; private static bool _read;
    private static volatile string? _failure;

    private static string StorePath => Path.Combine(OnlineAuth.StoreFolder, "google.dat");

    private static void Load()      // (inside Gate)
    {
        var now = Stamp();
        if (_read && now == _stamp) return;
        _read = true; _stamp = now;      // first time, or another window has signed in, signed out or renewed the token
        string? refresh = null; string id = "", name = "";
        try
        {
            if (File.Exists(StorePath))
            {
                var kept = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(StorePath), null, DataProtectionScope.CurrentUser)).Split('\n');
                refresh = kept[0]; id = kept.ElementAtOrDefault(1) ?? ""; name = kept.ElementAtOrDefault(2) ?? "";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _read = false; return; }      // another window is writing it: look again next time
        catch { }      // not readable for this Windows user: signed out
        if (refresh == null || id != _id) _access = null;
        _refresh = refresh; _id = id; _name = name;
    }

    private static DateTime Stamp() { try { return File.GetLastWriteTimeUtc(StorePath); } catch { return default; } }

    private static void Save()      // (inside Gate)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            var fresh = StorePath + ".new";      // other windows never see half of it
            File.WriteAllBytes(fresh, ProtectedData.Protect(Encoding.UTF8.GetBytes(string.Join("\n", _refresh, _id, _name)), null, DataProtectionScope.CurrentUser));
            File.Move(fresh, StorePath, overwrite: true);
        }
        catch { }
        _stamp = Stamp();
    }

    public static bool SignedIn() { lock (Gate) { Load(); return _refresh != null; } }
    public static string Name() { lock (Gate) { Load(); return _name; } }      // the e-mail address; "" = not signed in
    public static string Id() { lock (Gate) { Load(); return _id; } }

    public static void SignOut()
    {
        lock (Gate)
        {
            _access = _refresh = null; _expires = default; _id = _name = ""; _read = true;
            try { File.Delete(StorePath); } catch { }
            _stamp = Stamp();
        }
    }

    // ---- waiting for the browser ------------------------------------------------------------------------------------
    private static CancellationTokenSource? _cancel;
    private static volatile string? _pending;
    public static bool Waiting => _cancel != null;
    public static bool CancelSignIn() { var c = _cancel; if (c == null) return false; c.Cancel(); return true; }

    // A valid access token (refreshed or, when there is no usable refresh token, signed in interactively). Blocks: call it from a pool thread.
    // quiet = never opens a sign-in page.
    public static string GetToken(bool forceRefresh = false, bool quiet = false)
    {
        lock (Gate) { Load(); if (Fresh(forceRefresh)) return _access!; }
        var (id, secret) = Client();
        bool queued = false;
        if (_pending is { } again)      // a sign-in is waiting for the browser (the page was closed or hides behind other windows): open the same page again
        {
            if (quiet) throw new OnlineException("Not signed in to Google Drive", offline: true);
            queued = true; Notify?.Invoke("Sign in to Google Drive in your browser… (Esc cancels)"); try { OpenBrowser(again); } catch { }
        }
        lock (Flow)
        {
            string? rt;
            lock (Gate) { if (Fresh(forceRefresh)) return _access!; rt = _refresh; }
            if (queued) throw new OnlineException(_failure ?? "Sign-in cancelled", offline: true);      // the sign-in this request queued behind ended without a token
            if (rt != null && Refresh(id, secret, rt)) lock (Gate) { if (_access != null) return _access; }
            if (quiet) throw new OnlineException("Not signed in to Google Drive", offline: true);
            Interactive(id, secret);
            lock (Gate) return _access!;
        }
    }

    private static bool Fresh(bool force) => !force && _access != null && DateTime.UtcNow < _expires - TimeSpan.FromMinutes(2);

    // Signs in (a first sign-in or again) and says whether anything was new.
    public static bool SignInNow()
    {
        if (SignedIn()) { try { GetToken(quiet: true); return false; } catch (OnlineException ex) when (ex.Offline) { } }
        var (id, secret) = Client();
        lock (Flow) Interactive(id, secret);
        return true;
    }

    private static void Interactive(string id, string secret)
    {
        try { SignIn(id, secret); }
        catch (OnlineException ex) { _failure = ex.Message; throw; }
        catch (Exception ex) { _failure = "Sign-in failed: " + ex.Message; throw new OnlineException(_failure, offline: true); }      // no browser could be opened
        finally { _cancel = null; _pending = null; }
    }

    private static (string Id, string Secret) Client()
    {
        var s = OnlineDrive.Config ?? throw new OnlineException("Google Drive is not available");
        if (string.IsNullOrWhiteSpace(s.GoogleClientId) || string.IsNullOrWhiteSpace(s.GoogleClientSecret))
        {
            var got = AskClient?.Invoke();
            if (got is not { } c || string.IsNullOrWhiteSpace(c.Id) || string.IsNullOrWhiteSpace(c.Secret))
                throw new OnlineException("Google Drive needs the client ID and secret of your own OAuth client (type Desktop app) - see the README");
            s.Change(x => { x.GoogleClientId = c.Id.Trim(); x.GoogleClientSecret = c.Secret.Trim(); });
        }
        return (s.GoogleClientId!, s.GoogleClientSecret!);
    }

    // ---- interactive sign-in ----------------------------------------------------------------------------------------
    private static void SignIn(string clientId, string secret)
    {
        var verifier = B64(RandomNumberGenerator.GetBytes(32));
        var challenge = B64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = B64(RandomNumberGenerator.GetBytes(16));
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        var redirect = $"http://127.0.0.1:{port}/";
        using var listener = new HttpListener();
        listener.Prefixes.Add(redirect);
        listener.Start();
        string hint; lock (Gate) hint = _name;      // signing in again: the page can offer the right account
        var url = AuthUrl + "?" + Form(("client_id", clientId), ("response_type", "code"), ("redirect_uri", redirect), ("scope", Scopes), ("state", state),
            ("code_challenge", challenge), ("code_challenge_method", "S256"), ("access_type", "offline"), ("prompt", "select_account consent")) + (hint.Length > 0 ? "&" + Form(("login_hint", hint)) : "");
        Notify?.Invoke("Sign in to Google Drive in your browser… (Esc cancels)");
        _pending = url;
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
            if (mine) { code = q["code"]; error = q["error"]; }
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
        Token(Form(("client_id", clientId), ("client_secret", secret), ("code", code), ("redirect_uri", redirect), ("grant_type", "authorization_code"), ("code_verifier", verifier)), signIn: true);
        Notify?.Invoke("Signed in to Google Drive");
    }

    private static bool Refresh(string clientId, string secret, string refresh)
    {
        try { Token(Form(("client_id", clientId), ("client_secret", secret), ("refresh_token", refresh), ("grant_type", "refresh_token")), signIn: false, expected: refresh); return true; }
        catch (OnlineException ex) when (ex.Data.Contains("grant")) { return false; }      // refresh token expired / revoked: sign in again
    }

    private static void Token(string body, bool signIn, string? expected = null)
    {
        HttpResponseMessage r;
        try { r = Http.PostAsync(TokenUrl, new StringContent(body, Encoding.ASCII, "application/x-www-form-urlencoded")).GetAwaiter().GetResult(); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { throw new OnlineException("No connection to the Google sign-in service", offline: true); }
        using (r)
        {
            using var doc = JsonDocument.Parse(r.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            var root = doc.RootElement;
            if (!r.IsSuccessStatusCode)
            {
                var err = root.TryGetProperty("error", out var e) ? e.GetString() : "error";
                var ex = new OnlineException("Sign-in failed: " + (root.TryGetProperty("error_description", out var d) ? d.GetString() : err));
                if (err is "invalid_grant") ex.Data["grant"] = true;
                throw ex;
            }
            var access = root.GetProperty("access_token").GetString(); int secs = root.GetProperty("expires_in").GetInt32();
            // Google lets the user untick single permissions on its page: without the one for Drive nothing would work, and nothing is kept
            if (signIn && root.TryGetProperty("scope", out var granted) && !(granted.GetString() ?? "").Split(' ').Contains("https://www.googleapis.com/auth/drive"))
                throw new OnlineException("Sign-in failed: the permission to see and manage your Google Drive files was not given. Sign in again and tick it");
            lock (Gate)
            {
                if (signIn)
                {
                    _id = Guid.NewGuid().ToString("N");
                    _name = root.TryGetProperty("id_token", out var it) ? Email(it.GetString() ?? "") : "";
                }
                else
                {
                    Load();
                    if (_refresh == null) throw new OnlineException("Signed out of Google Drive", offline: true);      // signed out while the token was renewed: do not bring it back
                    if (_refresh != expected) return;                                                                   // another window signed in meanwhile: this answer is not for it
                }
                _access = access; _expires = DateTime.UtcNow.AddSeconds(secs);
                if (root.TryGetProperty("refresh_token", out var rt) && rt.GetString() is { Length: > 0 } nr) _refresh = nr;
                if (signIn && _refresh == null) throw new OnlineException("Sign-in failed: Google did not allow Twin to stay signed in");
                Save();
            }
        }
    }

    // The e-mail address in the ID token (it comes straight from the sign-in service, so its signature adds nothing).
    private static string Email(string idToken)
    {
        try
        {
            var part = idToken.Split('.')[1].Replace('-', '+').Replace('_', '/');
            using var d = JsonDocument.Parse(Convert.FromBase64String(part.PadRight((part.Length + 3) / 4 * 4, '=')));
            return (d.RootElement.TryGetProperty("email", out var v) ? v.GetString() : null)?.Replace('\n', ' ') ?? "";
        }
        catch { return ""; }
    }

    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string Form(params (string K, string V)[] p) => string.Join("&", p.Select(x => Uri.EscapeDataString(x.K) + "=" + Uri.EscapeDataString(x.V)));
}
