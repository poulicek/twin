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
// Several accounts: the first one (`null`) is online.dat, every further one has a file online-<id>.dat and is known by its name (the e-mail address).
internal static class OnlineAuth
{
    private const string Authority = "https://login.microsoftonline.com/consumers/oauth2/v2.0/";
    private const string Scopes = "Files.ReadWrite.All offline_access", SignInScopes = Scopes + " openid profile email";      // (who has signed in: the name of the account)
    internal static HttpClient Http = new(OnlineTransport.Handler()) { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly object Browser = new();      // one sign-in page at a time

    // One account. `Gate` only protects its fields and is never held while waiting (browser, network, dialogs): the UI thread asks `SignedIn` while a
    // sign-in is pending. `Flow` serialises its refreshes and sign-ins, so concurrent requests wait for one sign-in instead of opening several.
    private sealed class Slot(string? file)      // null = online.dat
    {
        public readonly object Gate = new(), Flow = new();
        public bool First => file == null;
        public string? Access, Refresh; public DateTime Expires;
        public string Id = "";                            // made anew at every sign-in and kept next to the token: tells another account (also one another window signed in to)
        public string Name = "", User = "";               // how it is called, and Microsoft's id of the user
        public volatile string? PendingUrl, LastFailure;      // the page a pending sign-in waits for; why the last one ended
        public bool Trial;                                // signed in, but not (yet) an account of Twin
        private DateTime _stamp;                          // the token file as this window knows it
        private bool _read;
        private string StorePath => file ?? Path.Combine(StoreFolder, "online.dat");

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
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _read = false; return; }      // another window is writing it: what is known stays, look again next time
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
                if (Directory.Exists(StoreFolder)) foreach (var f in new DirectoryInfo(StoreFolder).GetFiles("online-*.dat"))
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

    // Changes with the account: what was learned about the old one (its drive) does not count any more.
    public static string Id(string? who = null) => Ask(who, s => s.Id) ?? "";
    public static bool SignedIn(string? who = null) => Ask(who, s => s.Refresh != null);
    public static string Name(string? who = null) => Ask(who, s => s.Name) ?? "";      // "" = not known (yet)
    private static T? Ask<T>(string? who, Func<Slot, T> get) { if (Find(who) is not { } s) return default; lock (s.Gate) { s.Load(); return get(s); } }

    // The first account was signed in before its name was kept.
    public static void Learn(string? who, string name) { if (Find(who) is { } s) lock (s.Gate) { s.Load(); if (s.Refresh != null && s.Name.Length == 0) { s.Name = name; s.Save(); } } }

    public static Action<string> OpenBrowser = url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });      // the system default browser (replaced by the diagnostic)
    public static Func<string?>? AskClientId;            // set by MainForm: asks for the application (client) ID (runs on the UI thread)
    public static Action<string>? Notify;                // progress text for the user ("Sign in in the browser...")

    internal static string? StoreDir;      // diagnostics only: keeps the test away from the real sign-in
    internal static string StoreFolder => StoreDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Twin");

    public static void SignOut(string? who = null) { if (Find(who) is { } s) lock (s.Gate) s.Forget(); }

    // A valid access token (refreshed or, when there is no usable refresh token, signed in interactively). Blocks: call it from a pool thread.
    // quiet = never opens a sign-in page.
    public static string GetToken(string? who = null, bool forceRefresh = false, bool quiet = false)
    {
        var s = Find(who) ?? throw new OnlineException("Not signed in to OneDrive as " + who, offline: true);
        lock (s.Gate) { s.Load(); if (s.Fresh(forceRefresh)) return s.Access!; }
        var clientId = ClientId();
        // A sign-in is already waiting for the browser (the page was closed, or hides behind other windows): ask again by opening the same page.
        bool queued = false;
        if (s.PendingUrl is { } again)
        {
            if (quiet) throw new OnlineException("Not signed in to OneDrive", offline: true);
            queued = true; Notify?.Invoke("Sign in to OneDrive in your browser… (Esc cancels)"); try { OpenBrowser(again); } catch { }
        }
        lock (s.Flow)
        {
            string? rt;
            lock (s.Gate) { if (s.Fresh(forceRefresh)) return s.Access!; rt = s.Refresh; }
            // the sign-in this request queued behind has ended without a token (cancelled / timed out): do not start another one on its own
            if (queued) throw new OnlineException(s.LastFailure ?? "Sign-in cancelled", offline: true);
            for (int i = 0; i < 3 && rt != null && Refresh(s, clientId, rt); i++) lock (s.Gate) { if (s.Access != null) return s.Access; rt = s.Refresh; }      // none: another window has signed in with another account meanwhile
            if (quiet) throw new OnlineException("Not signed in to OneDrive", offline: true);
            Interactive(s, clientId);
            lock (s.Gate) return s.Access!;
        }
    }

    private static void Interactive(Slot s, string clientId)
    {
        lock (Browser)
            try { SignIn(s, clientId); }
            catch (OnlineException ex) { s.LastFailure = ex.Message; throw; }
            catch (Exception ex) { s.LastFailure = "Sign-in failed: " + ex.Message; throw new OnlineException(s.LastFailure, offline: true); }      // no browser could be opened
            finally { _cancel = null; s.PendingUrl = null; }
    }

    // Signs in to a further account and returns its name. `known` gets its token and says whether Twin has that account already, under which name
    // (null = the first one); then nothing is kept. Otherwise it gives a name in case the sign-in service told none.
    public static string? Add(Func<string, (bool Known, string? Who)> known)
    {
        var s = new Slot(Path.Combine(StoreFolder, $"online-{Guid.NewGuid():N}.dat")) { Trial = true };
        Interactive(s, ClientId());
        var (have, who) = known(s.Access!);
        if (have) return who;
        if (!SignedIn())
            lock (Main.Gate)      // nobody is the first one (any more)
            {
                if (s.Name.Length == 0) s.Name = who ?? "";
                (Main.Access, Main.Refresh, Main.Expires, Main.Id, Main.Name, Main.User) = (s.Access, s.Refresh, s.Expires, s.Id, s.Name, s.User);
                Main.Save(); return null;
            }
        var name = OnlineTransport.CleanName(s.Name.Length > 0 ? s.Name : who ?? "OneDrive"); var free = name; var taken = More();
        for (int i = 2; taken.Contains(free, StringComparer.OrdinalIgnoreCase); i++) free = $"{name} ({i})";
        lock (s.Gate)
        {
            if (s.Refresh == null) throw new OnlineException("Sign-in failed: OneDrive did not allow Twin to stay signed in");
            s.Name = free; s.Trial = false; s.Save();
        }
        return free;
    }

    // Escape while Twin waits for the browser: gives up the sign-in.
    private static CancellationTokenSource? _cancel;
    public static bool Waiting => _cancel != null;
    public static bool CancelSignIn() { var c = _cancel; if (c == null) return false; c.Cancel(); return true; }

    // Application (client) ID of the app registration shipped with Twin. It is public by design (a public client: PKCE, no secret).
    // `Settings.OnlineClientId` overrides it, for a registration of one's own; with neither, Twin asks for one.
    private const string BuiltInClientId = "f8e63399-9e90-42d6-8e03-4c38a7b34b65";

    private static string ClientId()
    {
        var s = OnlineTransport.Config ?? throw new OnlineException("OneDrive is not available");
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
    private static void SignIn(Slot s, string clientId)
    {
        var verifier = B64(RandomNumberGenerator.GetBytes(32));
        var challenge = B64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = B64(RandomNumberGenerator.GetBytes(16));
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        var redirect = $"http://localhost:{port}/";
        using var listener = new HttpListener();
        listener.Prefixes.Add(redirect);
        listener.Start();
        string hint; lock (s.Gate) hint = s.First ? "" : s.Name;      // signing in again: the page can offer the right account
        var url = Authority + "authorize?" + Form(("client_id", clientId), ("response_type", "code"), ("redirect_uri", redirect), ("response_mode", "query"),
            ("scope", SignInScopes), ("state", state), ("code_challenge", challenge), ("code_challenge_method", "S256"), ("prompt", "select_account")) + (hint.Length > 0 ? "&" + Form(("login_hint", hint)) : "");
        Notify?.Invoke("Sign in to OneDrive in your browser… (Esc cancels)");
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
        Token(s, Form(("client_id", clientId), ("scope", SignInScopes), ("code", code), ("redirect_uri", redirect), ("grant_type", "authorization_code"), ("code_verifier", verifier)), Guid.NewGuid().ToString("N"));
        Notify?.Invoke("Signed in to OneDrive");
    }

    private static bool Refresh(Slot s, string clientId, string refresh)
    {
        try { Token(s, Form(("client_id", clientId), ("scope", Scopes), ("refresh_token", refresh), ("grant_type", "refresh_token"))); return true; }
        catch (OnlineException ex) when (ex.Data.Contains("grant")) { return false; }     // refresh token expired / revoked: sign in again
    }

    private static void Token(Slot s, string body, string? account = null)      // account: a new sign-in
    {
        string before; lock (s.Gate) before = s.Id;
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
            var (name, user) = account != null && root.TryGetProperty("id_token", out var it) ? Who(it.GetString() ?? "") : ("", "");
            lock (s.Gate)
            {
                if (account != null)
                {
                    // its paths and favorites belong to one account: another one is added, not put in its place
                    if (!s.First && s.User.Length > 0 && user != s.User) throw new OnlineException($"That is another account. Sign in as {s.Name}", offline: true);
                    if (s.First || s.Name.Length == 0) s.Name = name;
                    s.User = user; s.Id = account;
                }
                else { s.Load(); if (s.Refresh == null) throw new OnlineException("Signed out of OneDrive", offline: true); if (s.Id != before) return; }      // signed out while the token was renewed: do not bring it back; another account: this answer is not for it
                s.Access = access; s.Expires = DateTime.UtcNow.AddSeconds(secs);
                if (root.TryGetProperty("refresh_token", out var rt) && rt.GetString() is { Length: > 0 } nr) { s.Refresh = nr; s.Save(); }
            }
        }
    }

    // The name and the id in the ID token (it comes straight from the sign-in service, so its signature adds nothing).
    private static (string Name, string User) Who(string idToken)
    {
        try
        {
            var part = idToken.Split('.')[1].Replace('-', '+').Replace('_', '/');
            using var d = JsonDocument.Parse(Convert.FromBase64String(part.PadRight((part.Length + 3) / 4 * 4, '=')));
            string Get(params string[] keys) => keys.Select(k => d.RootElement.TryGetProperty(k, out var v) ? v.GetString() : null).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
            return (Get("email", "preferred_username", "name").Replace('\n', ' '), Get("oid", "sub"));
        }
        catch { return ("", ""); }
    }

    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string Form(params (string K, string V)[] p) => string.Join("&", p.Select(x => Uri.EscapeDataString(x.K) + "=" + Uri.EscapeDataString(x.V)));
}
