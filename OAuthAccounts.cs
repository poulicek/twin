using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Twin;

// What tells one sign-in service from the other; everything else of signing in is `OAuthAccounts`.
internal sealed class OAuthProvider
{
    public required string Service { get; init; }                        // "OneDrive": in what the user reads
    public required string SignInService { get; init; }                  // "Microsoft": "No connection to the Microsoft sign-in service"
    public required string AuthorizeUrl { get; init; }
    public required string TokenUrl { get; init; }
    public required string FilePrefix { get; init; }                     // "online": online.dat for the first account, online-<id>.dat for each further one
    public required string RedirectHost { get; init; }                   // the loopback name the service accepts in the redirect address
    public required string Scopes { get; init; }                         // what the sign-in page asks for
    public string? RefreshScopes { get; init; }                          // sent with every token request when set (the code with `Scopes`, a renewal with these)
    public (string K, string V)[] AuthorizeExtra { get; init; } = [];    // further fields of the sign-in page
    public required Func<(string K, string V)[]> Client { get; init; }   // the client's fields of a token request (client_id first); may ask the user, so never called while a lock is held
    public bool HintFirst { get; init; }                                 // the page is told the name of the first account, too (else it offers every account)
    public required string[] NameClaims { get; init; }                   // the claims of the ID token that name the account, the first one present counts
    public required string[] UserClaims { get; init; }                   // ... and that identify the user
    public Action<JsonElement>? CheckGrant { get; init; }                // throws when a new sign-in did not give what Twin needs
}

// The accounts of one sign-in service: OAuth 2.0 authorization code + PKCE in the default browser, loopback redirect. The listener lives only while the
// browser page is open (2 min at most, Esc cancels), is bound to the loopback address and accepts one request carrying the random `state` that was sent.
// The refresh token is kept in %LOCALAPPDATA%\Twin\<prefix>.dat, encrypted for the current Windows user (DPAPI); the access token only in memory.
// Accounts: `who` = null is the first one (<prefix>.dat), every further one has a file <prefix>-<id>.dat and is known by its name (the e-mail address).
// Rules: a renewal is tried 3 times (between tries another window may have signed in to another account: its token is renewed then); an answer to a
// renewal counts only while the account is the one it was asked for (the same `Id`, made anew at every sign-in); the file is written at a sign-in and
// whenever the service gives a new refresh token; a sign-in must give a refresh token; a further account cannot be replaced by signing in as somebody else.
internal sealed class OAuthAccounts(OAuthProvider p)
{
    internal HttpClient Http = new(OnlineTransport.Handler()) { Timeout = TimeSpan.FromSeconds(30) };      // (replaced by the tests)
    public Action<string> OpenBrowser = url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });      // the system default browser
    public Action<string>? Notify;                       // progress text for the user ("Sign in in the browser...")
    private readonly object _browser = new();            // one sign-in page at a time

    internal static string? StoreDir;      // tests and diagnostics: keeps them away from the real sign-in
    internal static string StoreFolder => StoreDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Twin");

    // One account. `Gate` only protects its fields and is never held while waiting (browser, network, dialogs): the UI thread asks `SignedIn` while a
    // sign-in is pending. `Flow` serialises its refreshes and sign-ins, so concurrent requests wait for one sign-in instead of opening several.
    private sealed class Slot(string? file, string firstFile)      // file null = the first account
    {
        public readonly object Gate = new(), Flow = new();
        public bool First => file == null;
        public string? Access, Refresh; public DateTime Expires;
        public string Id = "";                            // made anew at every sign-in and kept next to the token: tells another account (also one another window signed in to)
        public string Name = "", User = "";               // how it is called, and the service's id of the user
        public volatile string? PendingUrl, LastFailure;      // the page a pending sign-in waits for; why the last one ended
        public bool Trial;                                // signed in, but not (yet) an account of Twin
        private DateTime _stamp;                          // the token file as this window knows it
        private bool _read;
        private string StorePath => file ?? Path.Combine(StoreFolder, firstFile);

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

    private Slot? _main;
    private Slot Main => _main ??= new(null, p.FilePrefix + ".dat");
    private readonly Dictionary<string, Slot> _files = new(StringComparer.OrdinalIgnoreCase);

    // The further accounts, in the order they were added (another window may have added or removed one).
    private List<Slot> Others()
    {
        lock (_files)
        {
            var found = new List<(Slot Slot, string Name, DateTime Added)>();
            try
            {
                if (Directory.Exists(StoreFolder)) foreach (var f in new DirectoryInfo(StoreFolder).GetFiles(p.FilePrefix + "-*.dat"))
                {
                    if (!_files.TryGetValue(f.FullName, out var s)) _files[f.FullName] = s = new(f.FullName, "");
                    lock (s.Gate) { s.Load(); if (s.Refresh != null && s.Name.Length > 0) found.Add((s, s.Name, f.CreationTimeUtc)); }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return found.OrderBy(x => x.Added).ThenBy(x => x.Name, StringComparer.Ordinal).Select(x => x.Slot).ToList();
        }
    }

    private Slot? Find(string? who) => who == null ? Main : Others().Find(s => s.Name.Equals(who, StringComparison.OrdinalIgnoreCase));

    // The accounts beside the first one, by name.
    public List<string> More() => Others().Select(s => s.Name).ToList();

    // Changes with the account: what was learned about the old one (its drive) does not count any more.
    public string Id(string? who) => Ask(who, s => s.Id) ?? "";
    public bool SignedIn(string? who) => Ask(who, s => s.Refresh != null);
    public string Name(string? who) => Ask(who, s => s.Name) ?? "";      // "" = not known (yet)
    private T? Ask<T>(string? who, Func<Slot, T> get) { if (Find(who) is not { } s) return default; lock (s.Gate) { s.Load(); return get(s); } }

    // An account signed in before its name was kept.
    public void Learn(string? who, string name) { if (Find(who) is { } s) lock (s.Gate) { s.Load(); if (s.Refresh != null && s.Name.Length == 0) { s.Name = name; s.Save(); } } }

    public void SignOut(string? who) { if (Find(who) is { } s) lock (s.Gate) s.Forget(); }

    // A valid access token (renewed or, when there is no usable refresh token, signed in interactively). Blocks: call it from a pool thread.
    // quiet = never opens a sign-in page.
    public string GetToken(string? who, bool forceRefresh, bool quiet)
    {
        var s = Find(who) ?? throw new OnlineException($"Not signed in to {p.Service} as " + who, offline: true);
        lock (s.Gate) { s.Load(); if (s.Fresh(forceRefresh)) return s.Access!; }
        var client = p.Client();
        // A sign-in is already waiting for the browser (the page was closed, or hides behind other windows): ask again by opening the same page.
        bool queued = false;
        if (s.PendingUrl is { } again)
        {
            if (quiet) throw new OnlineException($"Not signed in to {p.Service}", offline: true);
            queued = true; Notify?.Invoke($"Sign in to {p.Service} in your browser… (Esc cancels)"); try { OpenBrowser(again); } catch { }
        }
        lock (s.Flow)
        {
            string? rt;
            lock (s.Gate) { if (s.Fresh(forceRefresh)) return s.Access!; rt = s.Refresh; }
            // the sign-in this request queued behind has ended without a token (cancelled / timed out): do not start another one on its own
            if (queued) throw new OnlineException(s.LastFailure ?? "Sign-in cancelled", offline: true);
            for (int i = 0; i < 3 && rt != null && Renew(s, client, rt); i++) lock (s.Gate) { if (s.Access != null) return s.Access; rt = s.Refresh; }      // none: another window has signed in with another account meanwhile
            if (quiet) throw new OnlineException($"Not signed in to {p.Service}", offline: true);
            Interactive(s, client);
            lock (s.Gate) return s.Access!;
        }
    }

    private void Interactive(Slot s, (string K, string V)[] client)
    {
        lock (_browser)
            try { SignIn(s, client); }
            catch (OnlineException ex) { s.LastFailure = ex.Message; throw; }
            catch (Exception ex) { s.LastFailure = "Sign-in failed: " + ex.Message; throw new OnlineException(s.LastFailure, offline: true); }      // no browser could be opened
            finally { _cancel = null; s.PendingUrl = null; }
    }

    // ---- adding an account ------------------------------------------------------------------------------------------
    // Signs in to a further account and returns its name. `known` gets its token and says whether Twin has that account already, under which name
    // (null = the first one); then nothing is kept. Otherwise it gives a name in case the sign-in service told none.
    public string? Add(Func<string, (bool Known, string? Who)> known, string fallback)
    {
        var s = Trial();
        var (have, who) = known(s.Access!);
        return have ? who : Keep(s, who, fallback);
    }

    // The same, where the service's id of the user tells an account Twin has already (from an older version: its name): that one is only renewed (Added = false).
    public (string? Who, bool Added) AddByUser(string fallback)
    {
        var s = Trial();
        foreach (var have in new[] { Main }.Concat(Others()))
            lock (have.Gate)
            {
                have.Load();
                if (have.Refresh == null || !Same(have, s)) continue;
                (have.Access, have.Expires, have.Refresh) = (s.Access, s.Expires, s.Refresh); if (have.User.Length == 0) have.User = s.User; have.Save();
                return (have.First ? null : have.Name, false);
            }
        return (Keep(s, null, fallback), true);
    }

    private static bool Same(Slot a, Slot b) => a.User.Length > 0 && b.User.Length > 0 ? a.User == b.User : a.Name.Length > 0 && a.Name.Equals(b.Name, StringComparison.OrdinalIgnoreCase);

    private Slot Trial()
    {
        var s = new Slot(Path.Combine(StoreFolder, $"{p.FilePrefix}-{Guid.NewGuid():N}.dat"), "") { Trial = true };
        Interactive(s, p.Client());
        return s;
    }

    // A new account is kept: as the first one when nobody is (any more), else under a name no other account has.
    private string? Keep(Slot s, string? who, string fallback)
    {
        if (!SignedIn(null))
            lock (Main.Gate)
            {
                if (s.Name.Length == 0) s.Name = who ?? "";
                (Main.Access, Main.Refresh, Main.Expires, Main.Id, Main.Name, Main.User) = (s.Access, s.Refresh, s.Expires, s.Id, s.Name, s.User);
                Main.Save(); return null;
            }
        var name = OnlineTransport.CleanName(s.Name.Length > 0 ? s.Name : who ?? fallback); var taken = More();
        var free = Transfer.FreeName(name, true, n => taken.Contains(n, StringComparer.OrdinalIgnoreCase), first: true);      // (as of a folder: nothing goes before ".com")
        lock (s.Gate) { s.Name = free; s.Trial = false; s.Save(); }
        return free;
    }

    // The accounts Twin is signed in to (null = the first one).
    public List<string?> All() => (SignedIn(null) ? new string?[] { null } : []).Concat(More()).ToList();

    // What an account's drive is called: just the service while there is only one.
    public string RootName(string? who) => who ?? (More().Count > 0 && Name(null) is { Length: > 0 } n ? n : p.Service);

    // ---- waiting for the browser ------------------------------------------------------------------------------------
    // Escape while Twin waits for the browser: gives up the sign-in.
    private CancellationTokenSource? _cancel;
    public bool Waiting => _cancel != null;
    public bool CancelSignIn() { var c = _cancel; if (c == null) return false; c.Cancel(); return true; }

    // ---- interactive sign-in ----------------------------------------------------------------------------------------
    private void SignIn(Slot s, (string K, string V)[] client)
    {
        var verifier = B64(RandomNumberGenerator.GetBytes(32));
        var challenge = B64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = B64(RandomNumberGenerator.GetBytes(16));
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        var redirect = $"http://{p.RedirectHost}:{port}/";
        using var listener = new HttpListener();
        listener.Prefixes.Add(redirect);
        listener.Start();
        string hint; lock (s.Gate) hint = s.First && !p.HintFirst ? "" : s.Name;      // signing in again: the page can offer the right account
        var url = p.AuthorizeUrl + "?" + Form([client[0], ("response_type", "code"), ("redirect_uri", redirect), ("scope", p.Scopes), ("state", state),
            ("code_challenge", challenge), ("code_challenge_method", "S256"), .. p.AuthorizeExtra]) + (hint.Length > 0 ? "&" + Form(("login_hint", hint)) : "");
        Notify?.Invoke($"Sign in to {p.Service} in your browser… (Esc cancels)");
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
        Token(s, Form([.. client, .. Scope(p.Scopes), ("code", code), ("redirect_uri", redirect), ("grant_type", "authorization_code"), ("code_verifier", verifier)]), Guid.NewGuid().ToString("N"));
        Notify?.Invoke($"Signed in to {p.Service}");
    }

    private (string K, string V)[] Scope(string scopes) => p.RefreshScopes == null ? [] : [("scope", scopes)];

    private bool Renew(Slot s, (string K, string V)[] client, string refresh)
    {
        try { Token(s, Form([.. client, .. Scope(p.RefreshScopes ?? ""), ("refresh_token", refresh), ("grant_type", "refresh_token")])); return true; }
        catch (OnlineException ex) when (ex.Data.Contains("grant")) { return false; }     // refresh token expired / revoked: sign in again
    }

    private void Token(Slot s, string body, string? account = null)      // account: a new sign-in
    {
        string before; lock (s.Gate) before = s.Id;
        HttpResponseMessage r;
        try { r = Http.PostAsync(p.TokenUrl, new StringContent(body, Encoding.ASCII, "application/x-www-form-urlencoded")).GetAwaiter().GetResult(); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { throw new OnlineException($"No connection to the {p.SignInService} sign-in service", offline: true); }
        using (r)
        {
            JsonDocument parsed;
            try { parsed = JsonDocument.Parse(r.Content.ReadAsStringAsync().GetAwaiter().GetResult()); }
            catch (JsonException) { throw new OnlineException($"No connection to the {p.SignInService} sign-in service", offline: true); }      // (an error page of something on the way)
            using var doc = parsed;
            var root = doc.RootElement;
            if (!r.IsSuccessStatusCode)
            {
                var err = root.TryGetProperty("error", out var e) ? e.GetString() : "error";
                var ex = new OnlineException("Sign-in failed: " + (root.TryGetProperty("error_description", out var d) ? d.GetString()?.Split('\n')[0] : err));
                if (err is "invalid_grant" or "interaction_required") ex.Data["grant"] = true;
                throw ex;
            }
            var access = root.GetProperty("access_token").GetString(); int secs = root.GetProperty("expires_in").GetInt32();
            var refresh = root.TryGetProperty("refresh_token", out var rt) && rt.GetString() is { Length: > 0 } nr ? nr : null;
            if (account != null)
            {
                p.CheckGrant?.Invoke(root);
                if (refresh == null) throw new OnlineException($"Sign-in failed: {p.Service} did not allow Twin to stay signed in");
            }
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
                else { s.Load(); if (s.Refresh == null) throw new OnlineException($"Signed out of {p.Service}", offline: true); if (s.Id != before) return; }      // signed out while the token was renewed: do not bring it back; another account: this answer is not for it
                s.Access = access; s.Expires = DateTime.UtcNow.AddSeconds(secs);
                if (refresh != null) { s.Refresh = refresh; s.Save(); }
            }
        }
    }

    // The name and the id of the user in the ID token (it comes straight from the sign-in service, so its signature adds nothing).
    private (string Name, string User) Who(string idToken)
    {
        try
        {
            var part = idToken.Split('.')[1].Replace('-', '+').Replace('_', '/');
            using var d = JsonDocument.Parse(Convert.FromBase64String(part.PadRight((part.Length + 3) / 4 * 4, '=')));
            string Get(string[] keys) => keys.Select(k => d.RootElement.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
            return (Get(p.NameClaims).Replace('\n', ' '), Get(p.UserClaims));
        }
        catch { return ("", ""); }
    }

    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string Form(params (string K, string V)[] f) => string.Join("&", f.Select(x => Uri.EscapeDataString(x.K) + "=" + Uri.EscapeDataString(x.V)));
}
