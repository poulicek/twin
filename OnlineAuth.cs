using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Twin;

// Sign-in for the online OneDrive: Microsoft identity platform v2, authorization code + PKCE, loopback redirect, no client
// secret (the app is a public client the user registers once, see README). Nothing but login.microsoftonline.com is
// contacted. The listener lives only while the browser page is open (3 min at most), is bound to the loopback address
// and accepts one request carrying the random `state` that was sent. The refresh token is kept in
// %LOCALAPPDATA%\Twin\online.dat, encrypted for the current Windows user (DPAPI); the access token only in memory.
internal static class OnlineAuth
{
    private const string Authority = "https://login.microsoftonline.com/consumers/oauth2/v2.0/";
    private const string Scopes = "Files.ReadWrite.All offline_access";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly object Gate = new();
    private static string? _access, _refresh;
    private static DateTime _expires;
    private static bool _loaded;

    public static Action<string>? OpenSignIn;            // set by MainForm: puts the sign-in link on the clipboard and opens the chosen browser (default: the system one)
    public static Func<string?>? AskClientId;            // set by MainForm: asks for the application (client) ID (runs on the UI thread)
    public static Action<string>? Notify;                // progress text for the user ("Sign in in the browser...")

    private static string StorePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Twin", "online.dat");

    public static bool SignedIn { get { lock (Gate) { Load(); return _refresh != null; } } }

    public static void SignOut()
    {
        lock (Gate)
        {
            _access = _refresh = null; _expires = default; _loaded = true;
            try { File.Delete(StorePath); } catch { }
        }
    }

    // A valid access token (refreshed or, when there is no usable refresh token, signed in interactively). Blocks: call it from a pool thread.
    public static string GetToken(bool forceRefresh = false)
    {
        lock (Gate)
        {
            Load();
            if (!forceRefresh && _access != null && DateTime.UtcNow < _expires - TimeSpan.FromMinutes(2)) return _access;
            var clientId = ClientId();
            if (_refresh != null && Refresh(clientId)) return _access!;
            SignIn(clientId);
            return _access!;
        }
    }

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
            s.OnlineClientId = id; s.Save();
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
        Notify?.Invoke("Sign in to OneDrive in your browser…");
        if (OpenSignIn != null) OpenSignIn(url); else Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

        string? code = null, error = null;
        var deadline = DateTime.UtcNow.AddMinutes(3);
        while (code == null && error == null)
        {
            var next = listener.GetContextAsync();
            var left = deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero || !next.Wait(left)) throw new OnlineException("Sign-in timed out");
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
        if (code == null) throw new OnlineException("Sign-in failed: " + error);
        Token(Form(("client_id", clientId), ("scope", Scopes), ("code", code), ("redirect_uri", redirect), ("grant_type", "authorization_code"), ("code_verifier", verifier)));
        Notify?.Invoke("Signed in to OneDrive");
    }

    private static bool Refresh(string clientId)
    {
        try { Token(Form(("client_id", clientId), ("scope", Scopes), ("refresh_token", _refresh!), ("grant_type", "refresh_token"))); return true; }
        catch (OnlineException ex) when (ex.Data.Contains("grant")) { return false; }     // refresh token expired / revoked: sign in again
    }

    private static void Token(string body)
    {
        HttpResponseMessage r;
        try { r = Http.PostAsync(Authority + "token", new StringContent(body, Encoding.ASCII, "application/x-www-form-urlencoded")).GetAwaiter().GetResult(); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { throw new OnlineException("No connection to the Microsoft sign-in service"); }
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
            _access = root.GetProperty("access_token").GetString();
            _expires = DateTime.UtcNow.AddSeconds(root.GetProperty("expires_in").GetInt32());
            if (root.TryGetProperty("refresh_token", out var rt) && rt.GetString() is { Length: > 0 } nr) { _refresh = nr; Save(); }
        }
    }

    // ---- storage ----
    private static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (File.Exists(StorePath))
                _refresh = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(StorePath), null, DataProtectionScope.CurrentUser));
        }
        catch { _refresh = null; }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            File.WriteAllBytes(StorePath, ProtectedData.Protect(Encoding.UTF8.GetBytes(_refresh!), null, DataProtectionScope.CurrentUser));
        }
        catch { }
    }

    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string Form(params (string K, string V)[] p) => string.Join("&", p.Select(x => Uri.EscapeDataString(x.K) + "=" + Uri.EscapeDataString(x.V)));
}
