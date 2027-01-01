using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Twin.OnlineTransport;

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

    // who = the account (null = the first one); true = its last token was refused
    internal static Func<string?, bool, string> Token = (who, refused) => OnlineAuth.GetToken(who, refused);
    internal static Func<string?, string> Account = who => OnlineAuth.Id(who);
    // Paths saved while the own drive was the first-level folder "OneDrive" and links were plain first-level names (`onedrive:\OneDrive\x`, `onedrive:\Photos\x`).
    public static string MigrateOld(string path)
    {
        if (!OnlinePath.Is(path)) return path;
        var s = OnlinePath.Segments(path);
        if (s.Length == 0) return path;
        if (s[0].Equals(HomeName, StringComparison.OrdinalIgnoreCase)) s = s.Skip(1).ToArray();
        else if (Config?.OnlineMounts.Any(m => m.Name.Equals(s[0], StringComparison.OrdinalIgnoreCase)) == true) return OnlinePath.Join(OnlinePath.RootOf(s[0]), string.Join("\\", s.Skip(1))).TrimEnd('\\');
        return OnlinePath.Build(s);
    }

    // ---- mounts ------------------------------------------------------------------------------------------------------
    private static OnlineMount? Link(string name) => Config?.OnlineMounts.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

    public static bool KnownMount(string path) => OnlinePath.Split(path).Mount is not { } m || (OnlinePath.IsAccount(m) ? OnlineAuth.SignedIn(OnlinePath.AccountName(m)) : Link(m) != null);

    // The account whose sign-in opens this path. A link is opened by the account it was opened with, by any other when that one has been signed out.
    // (OneDrive paths only; which service and account any path belongs to is `OnlineServices.AccountOf`)
    public static string? AccountOf(string path)
    {
        var mount = OnlinePath.Split(path).Mount;
        if (OnlinePath.IsAccount(mount)) return OnlinePath.AccountName(mount);
        var who = Link(mount!)?.Account;
        return OnlineAuth.SignedIn(who) ? who : SignedIn().FirstOrDefault();
    }

    public static List<string?> SignedIn() => OnlineAuth.All();

    // Can it be opened without asking the user to sign in?
    public static bool Ready(string path) => KnownMount(path) && OnlineAuth.SignedIn(AccountOf(path));

    // What an account's drive is called: just "OneDrive" while there is only one.
    public static string RootName(string? who) => OnlineAuth.RootName(who);

    // Name shown for a path in menus (favourites, the Ctrl card): the friendly name when one was given
    public static string DisplayName(string path)
    {
        if (Config != null && Config.FavoriteNames.TryGetValue(path, out var n) && n.Length > 0) return n;
        var (m, rel) = OnlinePath.Split(path);
        if (OnlinePath.IsAccount(m)) m = RootName(OnlinePath.AccountName(m));
        return rel.Length == 0 ? m! : m + " › " + rel.Split('/').Last();
    }

    // The folder a sharing link points to (a new mount; its name comes from OneDrive). It may be shared with one of the accounts only: `first` is asked first.
    // The place a sharing link leads to: its folder is a mount, a second link to the same folder reuses it; the mount is remembered in the settings while a saved place is in it.
    public static string OpenLinkAsPlace(string link, string? first)
    {
        var m = MountFromLink(link, first);
        Config?.Refresh();      // a link another window has kept holds its name
        var known = Config?.OnlineMounts.FirstOrDefault(x => x.DriveId == m.DriveId && x.ItemId == m.ItemId);
        if (known == null) { m.Name = Transfer.FreeName(OnlineTransport.CleanName(m.Name), true, n => Link(n) != null, first: true); AddMount(m); known = m; }
        return OnlinePath.RootOf(known.Name);
    }

    public static OnlineMount MountFromLink(string link, string? first = null) => OnlineTree.FirstThatOpens(SignedIn(), first, who => OpenLink(link, who));

    private static OnlineMount OpenLink(string link, string? who)
    {
        var enc = "u!" + Convert.ToBase64String(Encoding.UTF8.GetBytes(link.Trim().Trim('"'))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var j = Get(new(Graph + "shares/" + enc + "/driveItem?$select=id,name,folder,parentReference", who));
        if (!j.TryGetProperty("folder", out _)) throw new OnlineException("That link points to a file; open a link to a folder");
        var drive = j.GetProperty("parentReference").GetProperty("driveId").GetString() ?? "";
        return new OnlineMount { Name = CleanName(j.GetProperty("name").GetString() ?? "Shared"), DriveId = drive, ItemId = j.GetProperty("id").GetString() ?? "", Link = link.Trim().Trim('"'), Account = who };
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

    // ---- HTTP --------------------------------------------------------------------------------------------------------
    // The transport is the shared one (OnlineHttp: HTTPS only, the token only to Graph, renewal, retries, errors); here only addresses.
    private static readonly OnlineHttp Web = new("OneDrive", Graph, (who, refused) => Token(who, refused));

    // stoppable: for contents only; a change on the server that is under way is waited for
    private static HttpResponseMessage Send(HttpMethod method, Address to, Func<HttpContent?>? body = null, bool stoppable = false) => Web.Send(method, to.Url, to.Who, body, stoppable, token: to.Token);
    private static void Check(HttpResponseMessage r) => Web.Check(r);
    private static JsonElement Json(HttpMethod method, Address url, object? body = null) => Web.Json(method, url.Url, url.Who, body, url.Token);
    private static JsonElement Get(Address url) => Json(HttpMethod.Get, url);

    // ---- browsing and simple operations ------------------------------------------------------------------------------
    public static List<Entry> Read(string path, Regex? filter)
    {
        var list = new List<Entry>();
        foreach (var j in Pages(Url(path, "/children") + "?$top=500&$select=id,name,size,lastModifiedDateTime,createdDateTime,fileSystemInfo,folder,file,package,remoteItem,image,video,photo"))
            foreach (var v in j.GetProperty("value").EnumerateArray())
            {
                var e = Parse(v);
                if (filter == null || e.IsDir || filter.IsMatch(e.Name)) list.Add(e);
            }
        return list;
    }

    // The small picture OneDrive keeps of a file (images, video, PDF, Office files; null = none). Graph names the address of a pre-authorised
    // picture, which is fetched without the token. Also for online-only files: nothing is downloaded.
    public static byte[]? Thumbnail(string path, int size = 192)
    {
        JsonElement j;
        try { j = Get(Url(path, size <= 192 ? "/thumbnails/0/medium" : "/thumbnails/0/large")); }      // (176 and 800 pixels)
        catch (OnlineException ex) when (ex.Data["status"] is 404) { return null; }
        if (j.ValueKind != JsonValueKind.Object || !j.TryGetProperty("url", out var u) || u.GetString() is not { Length: > 0 } url) return null;
        using var r = Web.Send(HttpMethod.Get, url, null, auth: false);      // (a pre-authorised address: without the token)
        Check(r);
        return OnlineTransport.Bytes(r);
    }

    // ---- search -------------------------------------------------------------------------------------------------------
    // OneDrive's own search (Graph `search(q=...)`: the whole tree below `root` on the server, a few requests, read as they are needed). It matches
    // whole words / word starts in names and in the files' texts; which of its hits count is Twin's decision (Search.cs).
    public static IEnumerable<Entry> Search(string root, string text) =>
        Hits(Pages(Url(root, "/search(q='" + Uri.EscapeDataString(text.Replace("'", "''")) + "')") + "?$top=200"), DrivePath(root));

    // An answer page by page, each asked for when it is needed.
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
        var s = Get(Url(path) + "?$select=webUrl").GetProperty("webUrl").GetString() ?? "";
        if (!s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new OnlineException("OneDrive gave no web address for this item");
        return s;
    }

    // The address Office opens a file at, where it is. A personal OneDrive: d.docs.live.net with the drive's id and the path in the drive (its website addresses are
    // viewer pages Office rejects). OneDrive for work: the website's own address when it is the plain path of the file, else the folder's address and the name.
    public static string FileUrl(string path)
    {
        var j = Get(Url(path) + "?$select=name,webUrl,parentReference");
        var name = j.GetProperty("name").GetString() ?? OnlinePath.Leaf(path);
        if (j.TryGetProperty("parentReference", out var pr) && pr.TryGetProperty("driveType", out var dt) && dt.GetString() == "personal"
            && pr.TryGetProperty("driveId", out var di) && pr.TryGetProperty("path", out var pp) && OfficeUri.Personal(di.GetString() ?? "", pp.GetString() ?? "", name) is { } personal)
            return personal;
        var web = j.TryGetProperty("webUrl", out var w) ? w.GetString() ?? "" : "";
        return OfficeUri.IsDirect(web, name) ? web : OfficeUri.InFolder(WebUrl(OnlinePath.Parent(path)), name);
    }

    private static Entry Parse(JsonElement v)
    {
        bool dir = v.TryGetProperty("folder", out _) || (v.TryGetProperty("remoteItem", out var ri) && ri.TryGetProperty("folder", out _));
        var e = new Entry { IsDir = dir };
        e.Rename(v.GetProperty("name").GetString() ?? "");
        if (v.TryGetProperty("lastModifiedDateTime", out var t) && t.TryGetDateTime(out var dt)) e.Time = dt.ToLocalTime();
        // the file's own date (the one that can be set), else when it came to OneDrive
        if ((v.TryGetProperty("fileSystemInfo", out var own) && own.TryGetProperty("createdDateTime", out var c) || v.TryGetProperty("createdDateTime", out c)) && c.TryGetDateTime(out var made)) e.Created = made.ToLocalTime();
        // (the clock of the camera, which knows no zone: taken as it stands)
        if (v.TryGetProperty("photo", out var ph) && ph.ValueKind == JsonValueKind.Object && ph.TryGetProperty("takenDateTime", out var tk) && tk.ValueKind == JsonValueKind.String && tk.TryGetDateTimeOffset(out var taken)) e.Taken = taken.DateTime;
        e.TakenKnown = true;
        if (!dir) e.Size = v.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var n) ? n : 0;
        foreach (var kind in new[] { "image", "video" })      // (the size of a picture or video, said by the listing itself)
            if (v.TryGetProperty(kind, out var m) && m.ValueKind == JsonValueKind.Object && m.TryGetProperty("width", out var mw) && m.TryGetProperty("height", out var mh) && mw.TryGetInt32(out var w) && mh.TryGetInt32(out var h) && w > 0 && h > 0) { e.Width = w; e.Height = h; break; }
        return e;
    }

    public static void CreateFolder(string parent, string name) =>
        Json(HttpMethod.Post, Url(parent, "/children"), new Dictionary<string, object> { ["name"] = name, ["folder"] = new Dictionary<string, object>(), ["@microsoft.graph.conflictBehavior"] = "fail" });

    // A new small file; refused when the name is taken (Upload would replace the contents of the file that is there).
    public static void CreateFile(string parent, string name, byte[] contents)
    {
        using var r = Send(HttpMethod.Put, Url(OnlinePath.Join(parent, name), "/content") + "?@microsoft.graph.conflictBehavior=fail", () => new ByteArrayContent(contents));
        Check(r);
    }

    public static void Rename(string path, string newName) => Json(HttpMethod.Patch, Url(path), new Dictionary<string, object> { ["name"] = newName });

    private static string Utc(DateTime t) => t.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
    public static void SetCreated(string path, DateTime made, DateTime now) => Json(HttpMethod.Patch, Url(path), new Dictionary<string, object>
        { ["fileSystemInfo"] = new Dictionary<string, object> { ["createdDateTime"] = Utc(made), ["lastModifiedDateTime"] = Utc(now) } });

    public static void Delete(string path)
    {
        using var r = Send(HttpMethod.Delete, Url(path));
        Check(r);
    }

    // ---- copy / move between local folders and OneDrive (one step of a Transfer) ---------------------------------------
    // What only OneDrive knows; the trees, the folders on the way, copies next to the original and temporary copies are OnlineTree's.
    private sealed class Client : OnlineTree.IClient
    {
        public List<Entry> Read(string dir, Regex? filter) => OnlineDrive.Read(dir, filter);
        public void CreateFolder(string parent, string name) => OnlineDrive.CreateFolder(parent, name);
        public Stream OpenRead(string path) => OnlineDrive.OpenRead(path);
        public DateTime TimeOf(string path) => OnlineDrive.TimeOf(path);
        public bool Marked(string path) => OnlineDrive.Marked(path);
        public void UploadFile(string local, string dest) => OnlineDrive.UploadFile(local, dest);
        public void Copy(OnlineItem item, string destDir, string name, bool move) => CloudToCloud(item, destDir, name, move);
        public void Delete(string path) => OnlineDrive.Delete(path);
    }

    private static readonly Client Files = new();
    public static readonly Transfer.ICloud Cloud = OnlineTree.Steps(Files);

    // The folders below `parent` (made when missing, an existing one is used); returns the path of the last one.
    public static string EnsureFolders(string parent, IEnumerable<string> names) => OnlineTree.EnsureFolders(Files, parent, names);

    // A copy next to the original, like the file system: "name - Copy.ext", then "name - Copy (2).ext" (server-side copy). Returns the new name.
    public static string Duplicate(OnlineItem it) => OnlineTree.Duplicate(Files, it);

    // a file opened with its program (Enter): a temporary local copy
    public static string CopyToOpen(string path, DateTime time) => OnlineTree.CopyToOpen(Files, path, time);
    // Graph answers with a redirect to a pre-authorised address of the contents
    public static Stream OpenRead(string path)
    {
        var from = Url(path, "/content");
        return Web.Open(from.Url, from.Who);
    }

    private static DateTime TimeOf(string path)
    {
        try { return Get(Url(path) + "?$select=lastModifiedDateTime").TryGetProperty("lastModifiedDateTime", out var t) && t.TryGetDateTime(out var dt) ? dt.ToLocalTime() : default; } catch { return default; }
    }

    private static void CloudToCloud(OnlineItem it, string destDir, string name, bool move)
    {
        var (sd, _) = ItemIds(it.Path); var (dd, did) = ItemIds(destDir);
        if (!string.Equals(sd, dd, StringComparison.OrdinalIgnoreCase))
        {
            // different drives: through a temporary copy
            var tmp = TempCopies.Default.NewFolder("transfer");
            try { OnlineTree.DownloadTree(Files, it.Path, it.IsDir, it.Time, tmp, name); OnlineTree.UploadTree(Files, System.IO.Path.Combine(tmp, name), destDir, name); }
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
            using var r = Web.Send(HttpMethod.Get, monitor, null, auth: false);
            if ((int)r.StatusCode is 303 or 302) return;
            Check(r);
            if (Work?.Cancelled == true) throw new OnlineException("no longer waited for, OneDrive may still finish this copy");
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
        Web.UploadPieces(up, local, len, Chunk);
    }
}
