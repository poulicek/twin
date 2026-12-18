using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Twin;

// Offline = no connection or no sign-in: whatever comes next would fail the same way.
internal sealed class OnlineException(string message, bool offline = false) : Exception(message) { public bool Offline => offline; }

// A folder opened from a sharing link (saved in settings.json; it lives at "onedrive:\?Name", a first segment no real folder can have because OneDrive names cannot contain "?").
internal sealed class OnlineMount
{
    public string Name { get; set; } = "";
    public string DriveId { get; set; } = "";
    public string ItemId { get; set; } = "";
    public string? Link { get; set; }
    public string? Account { get; set; }      // the account that opened it (null = the first one)
}

// OneDrive through the Microsoft Graph API, shown as paths of the form  onedrive:\<mount>\folder\file  (nothing is mirrored on
// disk). Everything here is synchronous and meant for pool threads. The sign-in token is only ever sent to graph.microsoft.com;
// upload / download addresses that Graph hands out are pre-authorised and are fetched without it, over HTTPS only.
internal static class OnlineDrive
{
    private const string HomeName = "OneDrive";
    private const string Graph = "https://graph.microsoft.com/v1.0/";

    public static Settings? Config;                                     // set by MainForm
    // The way to OneDrive. Everything above it (addresses, paging, retries, uploads in pieces) is the same for the tests, which answer themselves.
    internal static HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(10) };
    // who = the account (null = the first one); true = its last token was refused
    internal static Func<string?, bool, string> Token = (who, refused) => OnlineAuth.GetToken(who, refused);
    internal static Func<string?, string> Account = who => OnlineAuth.Id(who);
    internal static Action<TimeSpan> Wait = Thread.Sleep;

    public readonly record struct Item(string Path, bool IsDir, DateTime Time)
    {
        public static Item Local(string path) { bool dir = Directory.Exists(path); return new(path, dir, dir ? Directory.GetLastWriteTime(path) : File.GetLastWriteTime(path)); }
    }

    // Paths saved while the own drive was the first-level folder "OneDrive" and links were plain first-level names (`onedrive:\OneDrive\x`, `onedrive:\Photos\x`).
    public static string MigrateOld(string path)
    {
        if (!OnlinePath.Is(path) || OnlinePath.IsGoogle(path)) return path;
        var s = OnlinePath.Segments(path);
        if (s.Length == 0) return path;
        if (s[0].Equals(HomeName, StringComparison.OrdinalIgnoreCase)) s = s.Skip(1).ToArray();
        else if (Config?.OnlineMounts.Any(m => m.Name.Equals(s[0], StringComparison.OrdinalIgnoreCase)) == true) return OnlinePath.Join(OnlinePath.RootOf(s[0]), string.Join("\\", s.Skip(1))).TrimEnd('\\');
        return OnlinePath.Build(s);
    }

    // ---- mounts ------------------------------------------------------------------------------------------------------
    private static OnlineMount? Link(string name) => Config?.OnlineMounts.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

    public static bool KnownMount(string path) => OnlinePath.IsGoogle(path) ? OnlinePath.Split(path).Mount is not { } g || GoogleAuth.SignedIn(OnlinePath.AccountName(g)) : OnlinePath.Split(path).Mount is not { } m || (OnlinePath.IsAccount(m) ? OnlineAuth.SignedIn(OnlinePath.AccountName(m)) : Link(m) != null);

    // The account whose sign-in opens this path. A link is opened by the account it was opened with, by any other when that one has been signed out.
    // (an account of Google Drive is no account of OneDrive: its name starts with a mark that no OneDrive account name can have)
    public const string GoogleAccount = "\u0001google";

    public static string? AccountOf(string path)
    {
        if (OnlinePath.IsGoogle(path)) return GoogleAccount + OnlinePath.AccountName(OnlinePath.Split(path).Mount);
        var mount = OnlinePath.Split(path).Mount;
        if (OnlinePath.IsAccount(mount)) return OnlinePath.AccountName(mount);
        var who = Link(mount!)?.Account;
        return OnlineAuth.SignedIn(who) ? who : SignedIn().FirstOrDefault();
    }

    public static List<string?> SignedIn() => (OnlineAuth.SignedIn() ? new string?[] { null } : Array.Empty<string?>()).Concat(OnlineAuth.More()).ToList();

    // Can it be opened without asking the user to sign in?
    public static bool Ready(string path) => OnlinePath.IsGoogle(path) ? KnownMount(path) && GoogleAuth.SignedIn(OnlinePath.AccountName(OnlinePath.Split(path).Mount)) : KnownMount(path) && OnlineAuth.SignedIn(AccountOf(path));

    // What an account's drive is called: just "OneDrive" while there is only one.
    public static string RootName(string? who) => who ?? (OnlineAuth.More().Count > 0 && OnlineAuth.Name() is { Length: > 0 } n ? n : OnlinePath.Title);

    // Name shown for a path in menus (favourites, the Ctrl card): the friendly name when one was given
    public static string DisplayName(string path)
    {
        if (OnlinePath.IsGoogle(path)) return GoogleDrive.DisplayName(path);
        if (Config != null && Config.FavoriteNames.TryGetValue(path, out var n) && n.Length > 0) return n;
        var (m, rel) = OnlinePath.Split(path);
        if (OnlinePath.IsAccount(m)) m = RootName(OnlinePath.AccountName(m));
        return rel.Length == 0 ? m! : m + " › " + rel.Split('/').Last();
    }

    // The folder a sharing link points to (a new mount; its name comes from OneDrive). It may be shared with one of the accounts only: `first` is asked first.
    public static OnlineMount MountFromLink(string link, string? first = null)
    {
        OnlineException? refused = null;
        var all = SignedIn(); if (all.Remove(first) || all.Count == 0) all.Insert(0, first);
        foreach (var who in all)
            try { return OpenLink(link, who); }
            catch (OnlineException ex) when (ex.Data["status"] is 401 or 403 or 404) { refused ??= ex; }
        throw refused!;
    }

    private static OnlineMount OpenLink(string link, string? who)
    {
        var enc = "u!" + Convert.ToBase64String(Encoding.UTF8.GetBytes(link.Trim().Trim('"'))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var j = Get(new(Graph + "shares/" + enc + "/driveItem?$select=id,name,folder,parentReference", who));
        if (!j.TryGetProperty("folder", out _)) throw new OnlineException("That link points to a file; open a link to a folder");
        var drive = j.GetProperty("parentReference").GetProperty("driveId").GetString() ?? "";
        return new OnlineMount { Name = CleanName(j.GetProperty("name").GetString() ?? "Shared"), DriveId = drive, ItemId = j.GetProperty("id").GetString() ?? "", Link = link.Trim().Trim('"'), Account = who };
    }

    public static string CleanName(string n)
    {
        var c = string.Concat(n.Split(System.IO.Path.GetInvalidFileNameChars())).Trim();
        return c.Length == 0 ? "Shared" : c;
    }

    public static string UniqueMountName(string wanted)
    {
        var n = wanted; int i = 2;
        while (Link(n) != null) n = $"{wanted} ({i++})";
        return n;
    }

    public static void AddMount(OnlineMount m) { if (Config == null) return; Config.OnlineMounts.Add(m); }      // for this session; saved only while a saved place is in it (Settings.Change)

    // An address and the account it is asked as (Token: one that is not an account of Twin yet).
    private readonly record struct Address(string Url, string? Who, string? Token = null)
    {
        public static Address operator +(Address a, string more) => a with { Url = a.Url + more };
    }

    private sealed record OwnDrive(string Account, string Drive, string Root);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, OwnDrive> _own = new(StringComparer.OrdinalIgnoreCase);      // account -> its drive ("" = the first account)

    private static OwnDrive Own(string? who)
    {
        Token(who, false);      // signs in when needed: only then it is known whose drive it is
        var id = Account(who);
        if (_own.TryGetValue(who ?? "", out var h) && h.Account == id) return h;
        var (drive, owner) = DriveOf(new(Graph, who));
        if (owner.Length > 0) OnlineAuth.Learn(who, owner);
        return _own[who ?? ""] = new(id, drive, Get(new(Graph + "me/drive/root?$select=id", who)).GetProperty("id").GetString() ?? "");
    }

    private static (string Drive, string Owner) DriveOf(Address graph)
    {
        var j = Get(graph + "me/drive?$select=id,owner");
        string owner = "";
        if (j.TryGetProperty("owner", out var o) && o.TryGetProperty("user", out var u))
            owner = u.TryGetProperty("email", out var e) && e.GetString() is { Length: > 0 } mail ? mail : u.TryGetProperty("displayName", out var n) ? n.GetString() ?? "" : "";
        return (j.GetProperty("id").GetString() ?? "", owner);
    }

    // Signs in to one more account and returns the root of its drive; one that Twin has already is only opened (Added = false).
    public static (string Root, bool Added) AddAccount()
    {
        bool added = true;
        var who = OnlineAuth.Add(token =>
        {
            var (drive, owner) = DriveOf(new(Graph, null, token));
            foreach (var have in SignedIn())
                try
                {
                    OnlineAuth.GetToken(have, quiet: true);
                    if (!Own(have).Drive.Equals(drive, StringComparison.OrdinalIgnoreCase)) continue;
                    added = false; return (true, have);
                }
                catch (OnlineException ex) when (ex.Data["status"] is null) { }      // its sign-in has run out: cannot be compared
            return (false, owner.Length > 0 ? owner : null);
        });
        return (OnlinePath.AccountRoot(who), added);
    }

    private static (string Drive, string Item) Ids(string? mount)
    {
        if (OnlinePath.IsAccount(mount)) { var h = Own(OnlinePath.AccountName(mount)); return (h.Drive, h.Root); }
        var m = Link(mount!) ?? throw new OnlineException("Unknown OneDrive location: " + mount);
        return (m.DriveId, m.ItemId);
    }

    private static string EscapePath(string rel) => string.Join("/", rel.Split('/').Select(Uri.EscapeDataString));

    // Graph address of the item at `path` (+ a suffix such as "/children"): .../drives/{d}/items/{id}:/rel:/children
    private static Address Url(string path, string suffix = "")
    {
        var (mn, rel) = OnlinePath.Split(path);
        var (d, i) = Ids(mn);
        var b = Graph + "drives/" + Uri.EscapeDataString(d) + "/items/" + Uri.EscapeDataString(i);
        return new(rel.Length == 0 ? b + suffix : b + ":/" + EscapePath(rel) + ":" + suffix, AccountOf(path));
    }

    private static (string Drive, string Id) ItemIds(string path)
    {
        var (mn, rel) = OnlinePath.Split(path);
        if (rel.Length == 0) return Ids(mn);
        var j = Get(Url(path) + "?$select=id,parentReference");
        return (j.GetProperty("parentReference").GetProperty("driveId").GetString() ?? "", j.GetProperty("id").GetString() ?? "");
    }

    // ---- waiting -----------------------------------------------------------------------------------------------------
    // The transfer this thread works on: told how far the file is, asked whether to stop.
    [ThreadStatic] private static IWorkProgress? _work;
    internal static IWorkProgress? Work => _work;
    public static IDisposable Watch(IWorkProgress? work) { _work = work; return new Unwatch(); }
    private sealed class Unwatch : IDisposable { public void Dispose() => _work = null; }
    internal static void CheckStop() { if (_work?.Cancelled == true) throw new OperationCanceledException("Cancelled"); }

    internal static TimeSpan Silence = TimeSpan.FromSeconds(90);      // a download that brings nothing for so long is over (the time limit of HttpClient ends with the headers)

    internal static T Await<T>(Func<CancellationToken, Task<T>> start, bool stoppable, TimeSpan? limit = null)
    {
        var stop = new CancellationTokenSource(); var clock = System.Diagnostics.Stopwatch.StartNew();
        var t = Task.Run(() => start(stop.Token));
        while (Task.WaitAny(new Task[] { t }, 100) < 0)
        {
            bool cancelled = stoppable && _work?.Cancelled == true;
            if (!cancelled && !(clock.Elapsed > limit)) continue;
            stop.Cancel(); _ = t.ContinueWith(x => _ = x.Exception, TaskContinuationOptions.OnlyOnFaulted);
            if (cancelled) throw new OperationCanceledException("Cancelled");
            throw new OnlineException("The connection to the online drive was lost", offline: true);
        }
        return t.GetAwaiter().GetResult();
    }

    internal static void Pause(TimeSpan time, bool stoppable)
    {
        if (!stoppable || _work == null) { Wait(time); return; }
        for (var t = System.Diagnostics.Stopwatch.StartNew(); t.Elapsed < time;) { CheckStop(); Thread.Sleep(200); }
    }

    internal static string Text(HttpResponseMessage r) => Await(ct => r.Content.ReadAsStringAsync(ct), false, Silence);

    // ---- HTTP --------------------------------------------------------------------------------------------------------
    // stoppable: for contents only; a change on the server that is under way is waited for
    // (string: a pre-authorised address, asked without the token)
    private static HttpResponseMessage Send(HttpMethod method, string url, Func<HttpContent?>? body = null, bool stoppable = false) => Send(method, new Address(url, null), body, stoppable, auth: false);
    private static HttpResponseMessage Send(HttpMethod method, Address to, Func<HttpContent?>? body = null, bool stoppable = false, bool auth = true)
    {
        var url = to.Url;
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new OnlineException("Refusing a non-HTTPS address");
        if (auth && !url.StartsWith(Graph, StringComparison.OrdinalIgnoreCase)) throw new OnlineException("Refusing to send the sign-in token to " + new Uri(url).Host);
        bool force = false, refreshed = false;
        for (int attempt = 0; ; attempt++)
        {
            if (stoppable) CheckStop();
            using var req = new HttpRequestMessage(method, url) { Content = body?.Invoke() };
            if (auth) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", to.Token ?? Token(to.Who, force));
            HttpResponseMessage r;
            try { r = Await(ct => Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct), stoppable); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { throw new OnlineException("No connection to OneDrive", offline: true); }
            if (r.StatusCode == System.Net.HttpStatusCode.Unauthorized && auth && !refreshed) { refreshed = force = true; r.Dispose(); continue; }
            if ((int)r.StatusCode is 429 or 503 or 504 && attempt < 4)
            {
                var wait = r.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2 << attempt);
                r.Dispose(); Pause(wait > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : wait, stoppable); continue;
            }
            return r;
        }
    }

    private static void Check(HttpResponseMessage r)
    {
        if (r.IsSuccessStatusCode) return;
        string msg = "";
        try
        {
            using var d = JsonDocument.Parse(Text(r));
            if (d.RootElement.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m)) msg = m.GetString() ?? "";
        }
        catch { }
        var ex = new OnlineException(r.StatusCode switch
        {
            System.Net.HttpStatusCode.NotFound => "Not found on OneDrive" + (msg.Length > 0 ? ": " + msg : ""),
            System.Net.HttpStatusCode.Conflict => "Already exists on OneDrive",
            System.Net.HttpStatusCode.Forbidden => "OneDrive denied access" + (msg.Length > 0 ? ": " + msg : ""),
            _ => msg.Length > 0 ? msg : $"OneDrive error {(int)r.StatusCode}",
        });
        ex.Data["status"] = (int)r.StatusCode;
        throw ex;
    }

    private static JsonElement Json(HttpMethod method, Address url, object? body = null)
    {
        using var r = Send(method, url, body == null ? null : () => new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"));
        Check(r);
        var s = Text(r);
        if (s.Length == 0) return default;
        using var d = JsonDocument.Parse(s);
        return d.RootElement.Clone();
    }

    private static JsonElement Get(Address url) => Json(HttpMethod.Get, url);

    // ---- browsing and simple operations ------------------------------------------------------------------------------
    public static List<Entry> Read(string path, Regex? filter)
    {
        if (OnlinePath.IsGoogle(path)) return GoogleDrive.Read(path, filter);
        var list = new List<Entry>();
        Address? url = Url(path, "/children") + "?$top=500&$select=id,name,size,lastModifiedDateTime,folder,file,package,remoteItem";
        while (url != null)
        {
            var j = Get(url.Value);
            foreach (var v in j.GetProperty("value").EnumerateArray())
            {
                var e = Parse(v);
                if (filter == null || e.IsDir || filter.IsMatch(e.Name)) list.Add(e);
            }
            url = j.TryGetProperty("@odata.nextLink", out var nl) && nl.GetString() is { } next ? url.Value with { Url = next } : null;
        }
        return list;
    }

    // ---- search -------------------------------------------------------------------------------------------------------
    // OneDrive's own search (Graph `search(q=...)`: the whole tree below `root` on the server, a few requests, read as they are needed). It matches
    // whole words / word starts in names and in the files' texts; which of its hits count is Twin's decision (Search.cs).
    public static IEnumerable<Entry> Search(string root, string text) =>
        OnlinePath.IsGoogle(root) ? GoogleDrive.Search(root, text) :
        Hits(Pages(Url(root, "/search(q='" + Uri.EscapeDataString(text.Replace("'", "''")) + "')") + "?$top=200"), DrivePath(root));

    private static IEnumerable<JsonElement> Pages(Address? url)
    {
        while (url != null)
        {
            var j = Get(url.Value);
            yield return j;
            url = j.TryGetProperty("@odata.nextLink", out var nl) && nl.GetString() is { } next ? url.Value with { Url = next } : null;
        }
    }

    // Graph's answer as entries with the folder relative to the searched one, whose path inside its drive is `rootInDrive`.
    public static IEnumerable<Entry> Hits(IEnumerable<JsonElement> pages, string rootInDrive)
    {
        foreach (var v in pages.SelectMany(p => p.GetProperty("value").EnumerateArray()))
        {
            var e = Parse(v);
            var folder = ParentInDrive(v);
            bool below = rootInDrive.Length == 0 || folder.Equals(rootInDrive, StringComparison.OrdinalIgnoreCase) || folder.StartsWith(rootInDrive + "/", StringComparison.OrdinalIgnoreCase);
            e.Folder = below ? folder[rootInDrive.Length..].Trim('/').Replace('/', '\\') : "";
            yield return e;
        }
    }

    // "/drives/x/root:/My%20Files/Sub" -> "My Files/Sub"
    private static string ParentInDrive(JsonElement v)
    {
        if (!v.TryGetProperty("parentReference", out var pr) || !pr.TryGetProperty("path", out var pp) || pp.GetString() is not { } s) return "";
        int k = s.IndexOf("root:", StringComparison.Ordinal);
        return k < 0 ? "" : Uri.UnescapeDataString(s[(k + 5)..]).Trim('/');
    }

    // Where a folder is inside its drive. A folder opened from a sharing link is the root of its own paths, but somewhere inside the owner's drive.
    private static string DrivePath(string path)
    {
        var (mount, rel) = OnlinePath.Split(path);
        if (OnlinePath.IsAccount(mount)) return rel;
        var j = Get(Url(OnlinePath.RootOf(mount)) + "?$select=name,root,parentReference");
        if (j.TryGetProperty("root", out _)) return rel;
        return (ParentInDrive(j) + "/" + j.GetProperty("name").GetString() + "/" + rel).Trim('/');
    }

    // The address of an item on the OneDrive website (opens in the browser).
    public static string WebUrl(string path)
    {
        if (OnlinePath.IsGoogle(path)) return GoogleDrive.WebUrl(path);
        var s = Get(Url(path) + "?$select=webUrl").GetProperty("webUrl").GetString() ?? "";
        if (!s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new OnlineException("OneDrive gave no web address for this item");
        return s;
    }

    private static Entry Parse(JsonElement v)
    {
        bool dir = v.TryGetProperty("folder", out _) || (v.TryGetProperty("remoteItem", out var ri) && ri.TryGetProperty("folder", out _));
        var e = new Entry { IsDir = dir };
        e.Rename(v.GetProperty("name").GetString() ?? "");
        if (v.TryGetProperty("lastModifiedDateTime", out var t) && t.TryGetDateTime(out var dt)) e.Time = dt.ToLocalTime();
        if (!dir) e.Size = v.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var n) ? n : 0;
        return e;
    }

    public static void CreateFolder(string parent, string name) { if (OnlinePath.IsGoogle(parent)) GoogleDrive.CreateFolder(parent, name); else CreateFolderOd(parent, name); }

    private static void CreateFolderOd(string parent, string name) =>
        Json(HttpMethod.Post, Url(parent, "/children"), new Dictionary<string, object> { ["name"] = name, ["folder"] = new Dictionary<string, object>(), ["@microsoft.graph.conflictBehavior"] = "fail" });

    // A new small file; refused when the name is taken (Upload would replace the contents of the file that is there).
    public static void CreateFile(string parent, string name, byte[] contents)
    {
        if (OnlinePath.IsGoogle(parent)) { GoogleDrive.CreateFile(parent, name, contents); return; }
        using var r = Send(HttpMethod.Put, Url(OnlinePath.Join(parent, name), "/content") + "?@microsoft.graph.conflictBehavior=fail", () => new ByteArrayContent(contents));
        Check(r);
    }

    // The folders below `parent` (made when missing, an existing one is used); returns the path of the last one.
    public static string EnsureFolders(string parent, IEnumerable<string> names)
    {
        if (OnlinePath.IsGoogle(parent)) return GoogleDrive.EnsureFolders(parent, names);
        foreach (var n in names) { EnsureFolder(parent, n); parent = OnlinePath.Join(parent, n); }
        return parent;
    }

    private static void EnsureFolder(string parent, string name)
    {
        try { CreateFolder(parent, name); }
        catch (OnlineException ex) when (ex.Data["status"] is 409) { }      // already there: merge into it
    }

    public static void Rename(string path, string newName) { if (OnlinePath.IsGoogle(path)) GoogleDrive.Rename(path, newName); else RenameOd(path, newName); }

    private static void RenameOd(string path, string newName) => Json(HttpMethod.Patch, Url(path), new Dictionary<string, object> { ["name"] = newName });

    public static void Delete(string path)
    {
        if (OnlinePath.IsGoogle(path)) { GoogleDrive.Delete(path); return; }
        using var r = Send(HttpMethod.Delete, Url(path));
        Check(r);
    }

    private static HashSet<string> Names(string dir) => Read(dir, null).Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    // ---- copy / move between local folders and OneDrive (one step of a Transfer) ---------------------------------------
    public static readonly Transfer.ICloud Cloud = new Steps();

    private sealed class Steps : Transfer.ICloud
    {
        public List<Entry> List(string dir) => Read(dir, null);
        public void Download(Item item, string localDir, string name) { if (OnlinePath.IsGoogle(item.Path)) GoogleDrive.Cloud.Download(item, localDir, name); else DownloadTree(item.Path, item.IsDir, item.Time, localDir, name, Marked(item.Path)); }
        public void Upload(string local, string dir, string name) { if (OnlinePath.IsGoogle(dir)) GoogleDrive.Cloud.Upload(local, dir, name); else UploadTree(local, dir, name); }
        public void Copy(Item item, string dir, string name, bool move)
        {
            bool from = OnlinePath.IsGoogle(item.Path), to = OnlinePath.IsGoogle(dir);
            if (from && to && AccountOf(item.Path) == AccountOf(dir)) GoogleDrive.CopyWithin(item, dir, name, move);      // (another account of Drive: through a temporary copy, too)
            else if (from && to) GoogleDrive.Across(item, dir, name, move);
            else if (from || to) GoogleDrive.Across(item, dir, name, move);
            else CloudToCloud(item, dir, name, move);
        }
        public void Delete(string path) => OnlineDrive.Delete(path);
    }

    // A copy next to the original, like the file system: "name - Copy.ext", then "name - Copy (2).ext" (server-side copy). Returns the new name.
    public static string Duplicate(Item it)
    {
        if (OnlinePath.IsGoogle(it.Path)) return GoogleDrive.Duplicate(it);
        var dir = OnlinePath.Parent(it.Path); var leaf = OnlinePath.Leaf(it.Path);
        var have = Names(dir);
        int dot = it.IsDir ? -1 : leaf.LastIndexOf('.');
        string stem = dot > 0 ? leaf[..dot] : leaf, ext = dot > 0 ? leaf[dot..] : "";
        var name = FileCommands.CopyName(stem, ext, have.Contains);
        CloudToCloud(it, dir, name, false);
        return name;
    }

    private static void CloudToCloud(Item it, string destDir, string name, bool move)
    {
        var (sd, _) = ItemIds(it.Path); var (dd, did) = ItemIds(destDir);
        if (!string.Equals(sd, dd, StringComparison.OrdinalIgnoreCase))
        {
            // different drives: through a temporary copy
            var tmp = TempCopies.Default.NewFolder("transfer");
            try { DownloadTree(it.Path, it.IsDir, it.Time, tmp, name, false); UploadTree(System.IO.Path.Combine(tmp, name), destDir, name); }
            finally { try { Directory.Delete(tmp, true); } catch { } }
            if (move) Delete(it.Path);
            return;
        }
        if (move)
        {
            Json(HttpMethod.Patch, Url(it.Path) + "?@microsoft.graph.conflictBehavior=replace", new Dictionary<string, object> { ["parentReference"] = new { id = did }, ["name"] = name });
            return;
        }
        using var r = Send(HttpMethod.Post, Url(it.Path, "/copy") + "?@microsoft.graph.conflictBehavior=replace",
            () => new StringContent(JsonSerializer.Serialize(new { parentReference = new { driveId = dd, id = did }, name }), Encoding.UTF8, "application/json"));
        Check(r);
        if (r.Headers.Location is { } monitor) WaitFor(monitor.ToString());
    }

    // the asynchronous copy reports through a pre-authorised monitor address (no token is sent to it)
    private static void WaitFor(string monitor)
    {
        for (int i = 0; i < 600; i++)
        {
            using var r = Send(HttpMethod.Get, monitor);
            if ((int)r.StatusCode is 303 or 302) return;
            Check(r);
            if (_work?.Cancelled == true) throw new OnlineException("no longer waited for, OneDrive may still finish this copy");
            using var d = JsonDocument.Parse(Text(r));
            var st = d.RootElement.TryGetProperty("status", out var s) ? s.GetString() : "";
            if (st == "completed") return;
            if (st == "failed") throw new OnlineException("OneDrive could not finish the copy");
            Thread.Sleep(1000);
        }
        throw new OnlineException("The copy is taking too long on OneDrive's side");
    }

    // files that come from somebody else's link carry the "from the internet" mark, like a browser download
    private static bool Marked(string path) => !OnlinePath.IsAccount(OnlinePath.Split(path).Mount);

    internal static string SafeName(string name)
    {
        if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0) throw new OnlineException("Cannot use this name on disk: " + name);
        return name;
    }

    private static void DownloadTree(string src, bool isDir, DateTime time, string destDir, string name, bool mark)
    {
        var target = System.IO.Path.Combine(destDir, SafeName(name));
        if (isDir)
        {
            Directory.CreateDirectory(target);
            Transfer.Each(Read(src, null), e => e.Name, e => DownloadTree(OnlinePath.Join(src, e.Name), e.IsDir, e.Time, target, e.Name, mark));
        }
        else DownloadFile(src, target, time, mark);
    }

    private static void DownloadFile(string path, string target, DateTime time, bool mark)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        using var r0 = Send(HttpMethod.Get, Url(path, "/content"), stoppable: true);
        HttpResponseMessage r1 = r0;
        string? loc = (int)r0.StatusCode is 301 or 302 or 303 or 307 or 308 ? r0.Headers.Location?.ToString() : null;
        try
        {
            if (loc != null) r1 = Send(HttpMethod.Get, loc, null, stoppable: true); else Check(r0);
            Check(r1);
            var part = Transfer.Part(target);
            try
            {
                using (var fs = File.Create(part))
                {
                    var from = r1.Content.ReadAsStream(); var buf = new byte[1 << 17]; long done = 0, total = r1.Content.Headers.ContentLength ?? 0;
                    for (int n; (n = Await(ct => from.ReadAsync(buf, ct).AsTask(), true, Silence)) > 0;) { fs.Write(buf, 0, n); done += n; _work?.Report(done, total); CheckStop(); }
                    if (total > 0 && done != total) throw new OnlineException("The connection to OneDrive was lost", offline: true);
                }
                File.Move(part, target, true);
            }
            catch { try { File.Delete(part); } catch { } throw; }      // an interrupted download leaves nothing behind
        }
        finally { if (!ReferenceEquals(r1, r0)) r1.Dispose(); }
        if (time == default) try { if (Get(Url(path) + "?$select=lastModifiedDateTime").TryGetProperty("lastModifiedDateTime", out var t) && t.TryGetDateTime(out var dt)) time = dt.ToLocalTime(); } catch { }      // dragged from another window
        if (time != default) try { File.SetLastWriteTime(target, time); } catch { }
        if (mark) try { File.WriteAllText(target + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"); } catch { }
    }

    // a local file or folder (with everything below) into a OneDrive folder; links are not followed
    private static void UploadTree(string local, string destDir, string name)
    {
        if (Directory.Exists(local))
        {
            if (new DirectoryInfo(local).LinkTarget != null) return;
            EnsureFolder(destDir, name);
            var sub = OnlinePath.Join(destDir, name);
            Transfer.Each(Directory.EnumerateFileSystemEntries(local), f => System.IO.Path.GetFileName(f), f => UploadTree(f, sub, System.IO.Path.GetFileName(f)));
        }
        else UploadFile(local, OnlinePath.Join(destDir, name));
    }

    private const int Chunk = 327680 * 32;              // upload sessions want multiples of 320 KiB

    private static void UploadFile(string local, string dest)
    {
        var len = new FileInfo(local).Length;
        if (len <= 4 << 20)
        {
            var bytes = File.ReadAllBytes(local);
            using var r = Send(HttpMethod.Put, Url(dest, "/content"), () => new ByteArrayContent(bytes), stoppable: true);
            Check(r);
            return;
        }
        var s = Json(HttpMethod.Post, Url(dest, "/createUploadSession"), new { item = new Dictionary<string, object> { ["@microsoft.graph.conflictBehavior"] = "replace" } });
        var up = s.GetProperty("uploadUrl").GetString() ?? throw new OnlineException("OneDrive gave no upload address");
        using var fs = File.OpenRead(local);
        var buf = new byte[Chunk];
        long pos = 0;
        while (pos < len)
        {
            _work?.Report(pos, len);
            int n = 0;
            while (n < buf.Length && pos + n < len) { int k = fs.Read(buf, n, (int)Math.Min(buf.Length - n, len - pos - n)); if (k <= 0) break; n += k; }
            long from = pos;
            using var r = Send(HttpMethod.Put, up, () =>
            {
                var c = new ByteArrayContent(buf, 0, n);
                c.Headers.ContentRange = new ContentRangeHeaderValue(from, from + n - 1, len);
                return c;
            }, stoppable: true);
            if ((int)r.StatusCode is not (200 or 201 or 202)) Check(r);
            pos += n;
        }
    }

    // a file opened with its program (Enter): a temporary local copy; time = its last change, a changed file is another copy
    public static string CopyToOpen(string path, DateTime time) =>
        OnlinePath.IsGoogle(path) ? GoogleDrive.CopyToOpen(path, time) :
        TempCopies.Default.ToOpen($"{path}|{time.Ticks}", SafeName(OnlinePath.Leaf(path)), target => DownloadFile(path, target, default, Marked(path)));

    // a file dragged out of Twin: a temporary copy for its contents (the reader deletes it)
    public static string CopyToDrag(string path)
    {
        if (OnlinePath.IsGoogle(path)) return GoogleDrive.CopyToDrag(path);
        var target = System.IO.Path.Combine(TempCopies.Default.NewFolder("drag"), SafeName(OnlinePath.Leaf(path)));
        DownloadFile(path, target, default, false);
        return target;
    }
}
