using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Twin;

// Sign-in for Google Drive: OAuth 2.0 for installed apps, authorization code + PKCE, loopback redirect (127.0.0.1). Several accounts: the first one (`null`) is google.dat, every further one has a file google-<id>.dat and is known by its name (the e-mail address).
// Google gives no public client ID that Twin could ship: the user makes an OAuth client of type "Desktop app" in a Google Cloud project of their
// own (see README) and Twin keeps its ID and secret in settings.json (for an installed app the secret is not secret, Google asks for it all the same).
// Only accounts.google.com and oauth2.googleapis.com are contacted here. The listener lives only while the browser page is open (2 min at most,
// Esc cancels) and accepts one request carrying the random `state` that was sent. The refresh token is kept in %LOCALAPPDATA%\Twin\google.dat,
// encrypted for the current Windows user (DPAPI); the access token only in memory.
internal static class GoogleAuth
{
    private const string AuthUrl = "https://accounts.google.com/o/oauth2/v2/auth", TokenUrl = "https://oauth2.googleapis.com/token";
    private const string Scopes = "https://www.googleapis.com/auth/drive openid email";
    internal static HttpClient Http = new(OnlineTransport.Handler()) { Timeout = TimeSpan.FromSeconds(30) };

    public static Action<string> OpenBrowser = url => OnlineAuth.OpenBrowser(url);
    public static Func<(string Id, string Secret)?>? AskClient;      // set by MainForm: asks for the client ID and secret (runs on the UI thread)
    public static Action<string>? Notify;

    // One account. `Gate` only protects its fields and is never held while waiting (browser, network, dialogs): the UI thread asks `SignedIn` while a
    // sign-in is pending. `Flow` serialises its refreshes and sign-ins, so concurrent requests wait for one sign-in instead of opening several.
    private sealed class Slot(string? file)      // null = google.dat
    {
        public readonly object Gate = new(), Flow = new();
        public bool First => file == null;
        public string? Access, Refresh; public DateTime Expires;
        public string Id = "";                            // made anew at every sign-in and kept next to the token: tells another account (also one another window signed in to)
        public string Name = "", User = "";               // how it is called (the e-mail address), and Google's id of the user
        public volatile string? PendingUrl, LastFailure;      // the page a pending sign-in waits for; why the last one ended
        public bool Trial;                                // signed in, but not (yet) an account of Twin
        private DateTime _stamp;                          // the token file as this window knows it
        private bool _read;
        private string StorePath => file ?? Path.Combine(OnlineAuth.StoreFolder, "google.dat");

        public bool Fresh(bool force) => !force && Access != null && DateTime.UtcNow < Expires - TimeSpan.FromMinutes(2);

        public void Forget()
        {
            Access = Refresh = null; Expires = default; Id = Name = User = ""; _read = true;
            try { File.Delete(StorePath); } catch { }
            _stamp = Stamp();
        }

        public void Load()
        {
            if (Trial) return;
            var now = Stamp();
            if (_read && now == _stamp) return;
            _read = true; _stamp = now;      // first time, or another window has signed in, signed out or renewed the token
            string? refresh = null; string id = "", name = "", user = "";
            try
            {
                if (File.Exists(StorePath))
                {
                    var kept = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(StorePath), null, DataProtectionScope.CurrentUser)).Split('\n');
                    refresh = kept[0]; id = kept.ElementAtOrDefault(1) ?? ""; name = kept.ElementAtOrDefault(2) ?? ""; user = kept.ElementAtOrDefault(3) ?? "";
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _read = false; return; }      // another window is writing it: look again next time
            catch { }      // not readable for this Windows user: signed out
            if (refresh == null || id != Id) Access = null;
            Refresh = refresh; Id = id; Name = name; User = user;
        }

        private DateTime Stamp() { try { return File.GetLastWriteTimeUtc(StorePath); } catch { return default; } }

        public void Save()
        {
            if (Trial) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
                var fresh = StorePath + ".new";      // other windows never see half of it
                File.WriteAllBytes(fresh, ProtectedData.Protect(Encoding.UTF8.GetBytes(string.Join("\n", Refresh, Id, Name, User)), null, DataProtectionScope.CurrentUser));
                File.Move(fresh, StorePath, overwrite: true);
            }
            catch { }
            _stamp = Stamp();
        }
    }

    private static readonly object Browser = new();      // one sign-in page at a time
    private static readonly Slot Main = new(null);
    private static readonly Dictionary<string, Slot> Files = new(StringComparer.OrdinalIgnoreCase);

    // The further accounts, in the order they were added (another window may have added or removed one).
    private static List<Slot> Others()
    {
        lock (Files)
        {
            var found = new List<(Slot Slot, string Name, DateTime Added)>();
            try
            {
                if (Directory.Exists(OnlineAuth.StoreFolder)) foreach (var f in new DirectoryInfo(OnlineAuth.StoreFolder).GetFiles("google-*.dat"))
                {
                    if (!Files.TryGetValue(f.FullName, out var s)) Files[f.FullName] = s = new(f.FullName);
                    lock (s.Gate) { s.Load(); if (s.Refresh != null && s.Name.Length > 0) found.Add((s, s.Name, f.CreationTimeUtc)); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return found.OrderBy(x => x.Added).ThenBy(x => x.Name, StringComparer.Ordinal).Select(x => x.Slot).ToList();
        }
    }

    private static Slot? Find(string? who) => who == null ? Main : Others().Find(s => s.Name.Equals(who, StringComparison.OrdinalIgnoreCase));

    // The accounts beside the first one, by name.
    public static List<string> More() => Others().Select(s => s.Name).ToList();

    // Changes with the account: what was learned about the old one (its folders) does not count any more.
    public static string Id(string? who = null) => Ask(who, s => s.Id) ?? "";
    public static bool SignedIn(string? who = null) => Ask(who, s => s.Refresh != null);
    public static string Name(string? who = null) => Ask(who, s => s.Name) ?? "";      // the e-mail address; "" = not signed in
    private static T? Ask<T>(string? who, Func<Slot, T> get) { if (Find(who) is not { } s) return default; lock (s.Gate) { s.Load(); return get(s); } }

    public static void SignOut(string? who = null) { if (Find(who) is { } s) lock (s.Gate) s.Forget(); }

    // ---- waiting for the browser ------------------------------------------------------------------------------------
    private static CancellationTokenSource? _cancel;
    public static bool Waiting => _cancel != null;
    public static bool CancelSignIn() { var c = _cancel; if (c == null) return false; c.Cancel(); return true; }

    // A valid access token (refreshed or, when there is no usable refresh token, signed in interactively). Blocks: call it from a pool thread.
    // quiet = never opens a sign-in page.
    public static string GetToken(string? who = null, bool forceRefresh = false, bool quiet = false)
    {
        var s = Find(who) ?? throw new OnlineException("Not signed in to Google Drive as " + who, offline: true);
        lock (s.Gate) { s.Load(); if (s.Fresh(forceRefresh)) return s.Access!; }
        var (id, secret) = Client();
        bool queued = false;
        if (s.PendingUrl is { } again)      // a sign-in is waiting for the browser (the page was closed or hides behind other windows): open the same page again
        {
            if (quiet) throw new OnlineException("Not signed in to Google Drive", offline: true);
            queued = true; Notify?.Invoke("Sign in to Google Drive in your browser… (Esc cancels)"); try { OpenBrowser(again); } catch { }
        }
        lock (s.Flow)
        {
            string? rt;
            lock (s.Gate) { if (s.Fresh(forceRefresh)) return s.Access!; rt = s.Refresh; }
            if (queued) throw new OnlineException(s.LastFailure ?? "Sign-in cancelled", offline: true);      // the sign-in this request queued behind ended without a token
            for (int i = 0; i < 3 && rt != null && Refresh(s, id, secret, rt); i++) lock (s.Gate) { if (s.Access != null) return s.Access; rt = s.Refresh; }      // none: another window has signed in meanwhile
            if (quiet) throw new OnlineException("Not signed in to Google Drive", offline: true);
            Interactive(s, id, secret);
            lock (s.Gate) return s.Access!;
        }
    }

    private static void Interactive(Slot s, string id, string secret)
    {
        lock (Browser)
            try { SignIn(s, id, secret); }
            catch (OnlineException ex) { s.LastFailure = ex.Message; throw; }
            catch (Exception ex) { s.LastFailure = "Sign-in failed: " + ex.Message; throw new OnlineException(s.LastFailure, offline: true); }      // no browser could be opened
            finally { _cancel = null; s.PendingUrl = null; }
    }

    private static bool Same(Slot a, Slot b) => a.User.Length > 0 && b.User.Length > 0 ? a.User == b.User : a.Name.Length > 0 && a.Name.Equals(b.Name, StringComparison.OrdinalIgnoreCase);

    // Signs in to one more account and returns its name (null = the first one). An account Twin has already is only renewed (Added = false).
    public static (string? Who, bool Added) Add()
    {
        var s = new Slot(Path.Combine(OnlineAuth.StoreFolder, $"google-{Guid.NewGuid():N}.dat")) { Trial = true };
        var (id, secret) = Client();
        Interactive(s, id, secret);
        foreach (var have in new[] { Main }.Concat(Others()))
            lock (have.Gate)
            {
                have.Load();
                if (have.Refresh == null || !Same(have, s)) continue;
                (have.Access, have.Expires, have.Refresh) = (s.Access, s.Expires, s.Refresh); if (have.User.Length == 0) have.User = s.User; have.Save();
                return (have.First ? null : have.Name, false);
            }
        if (!SignedIn())
            lock (Main.Gate)      // nobody is the first one (any more)
            {
                (Main.Access, Main.Refresh, Main.Expires, Main.Id, Main.Name, Main.User) = (s.Access, s.Refresh, s.Expires, s.Id, s.Name, s.User);
                Main.Save(); return (null, true);
            }
        var name = OnlineTransport.CleanName(s.Name.Length > 0 ? s.Name : "Google account"); var free = name; var taken = More();
        for (int i = 2; taken.Contains(free, StringComparer.OrdinalIgnoreCase); i++) free = $"{name} ({i})";
        lock (s.Gate) { s.Name = free; s.Trial = false; s.Save(); }
        return (free, true);
    }

    private static (string Id, string Secret) Client()
    {
        var s = OnlineTransport.Config ?? throw new OnlineException("Google Drive is not available");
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
    private static void SignIn(Slot s, string clientId, string secret)
    {
        var verifier = B64(RandomNumberGenerator.GetBytes(32));
        var challenge = B64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = B64(RandomNumberGenerator.GetBytes(16));
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        var redirect = $"http://127.0.0.1:{port}/";
        using var listener = new HttpListener();
        listener.Prefixes.Add(redirect);
        listener.Start();
        string hint; lock (s.Gate) hint = s.Name;      // signing in again: the page can offer the right account
        var url = AuthUrl + "?" + Form(("client_id", clientId), ("response_type", "code"), ("redirect_uri", redirect), ("scope", Scopes), ("state", state),
            ("code_challenge", challenge), ("code_challenge_method", "S256"), ("access_type", "offline"), ("prompt", "select_account consent")) + (hint.Length > 0 ? "&" + Form(("login_hint", hint)) : "");
        Notify?.Invoke("Sign in to Google Drive in your browser… (Esc cancels)");
        s.PendingUrl = url;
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
        Token(s, Form(("client_id", clientId), ("client_secret", secret), ("code", code), ("redirect_uri", redirect), ("grant_type", "authorization_code"), ("code_verifier", verifier)), signIn: true);
        Notify?.Invoke("Signed in to Google Drive");
    }

    private static bool Refresh(Slot s, string clientId, string secret, string refresh)
    {
        try { Token(s, Form(("client_id", clientId), ("client_secret", secret), ("refresh_token", refresh), ("grant_type", "refresh_token")), signIn: false, expected: refresh); return true; }
        catch (OnlineException ex) when (ex.Data.Contains("grant")) { return false; }      // refresh token expired / revoked: sign in again
    }

    private static void Token(Slot s, string body, bool signIn, string? expected = null)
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
            var (email, user) = signIn && root.TryGetProperty("id_token", out var it) ? Who(it.GetString() ?? "") : ("", "");
            lock (s.Gate)
            {
                if (signIn)
                {
                    // its paths and favorites belong to one account: another one is added, not put in its place
                    if (!s.First && s.User.Length > 0 && user != s.User) throw new OnlineException($"That is another account. Sign in as {s.Name}", offline: true);
                    s.Id = Guid.NewGuid().ToString("N"); s.Name = email; s.User = user;
                }
                else
                {
                    s.Load();
                    if (s.Refresh == null) throw new OnlineException("Signed out of Google Drive", offline: true);      // signed out while the token was renewed: do not bring it back
                    if (s.Refresh != expected) return;                                                                   // another window signed in meanwhile: this answer is not for it
                }
                s.Access = access; s.Expires = DateTime.UtcNow.AddSeconds(secs);
                if (root.TryGetProperty("refresh_token", out var rt) && rt.GetString() is { Length: > 0 } nr) s.Refresh = nr;
                if (signIn && s.Refresh == null) throw new OnlineException("Sign-in failed: Google did not allow Twin to stay signed in");
                s.Save();
            }
        }
    }

    // The e-mail address and the id of the user in the ID token (it comes straight from the sign-in service, so its signature adds nothing).
    private static (string Email, string User) Who(string idToken)
    {
        try
        {
            var part = idToken.Split('.')[1].Replace('-', '+').Replace('_', '/');
            using var d = JsonDocument.Parse(Convert.FromBase64String(part.PadRight((part.Length + 3) / 4 * 4, '=')));
            string Get(string k) => d.RootElement.TryGetProperty(k, out var v) ? v.GetString() ?? "" : "";
            return (Get("email").Replace('\n', ' '), Get("sub"));
        }
        catch { return ("", ""); }
    }

    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string Form(params (string K, string V)[] p) => string.Join("&", p.Select(x => Uri.EscapeDataString(x.K) + "=" + Uri.EscapeDataString(x.V)));
}
