using System.Collections.Concurrent;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Twin;

// Google Drive (My Drive) through the Drive API v3, shown as paths of the form  gdrive:\folder\file  (nothing is mirrored on disk). Everything here is
// synchronous and meant for pool threads; the waiting, the stop button and the transport are those of OnlineDrive (OnlineTransport.Http, Await, Pause).
// The sign-in token goes only to https://www.googleapis.com/; the address of a resumable upload carries its own authorisation and is used without it.
//
// A Drive folder opened from a link (saved in settings.json; it lives at "gdrive:\Opened by link\Name").
internal sealed class GoogleLink
{
    public string Name { get; set; } = "";
    public string Id { get; set; } = "";
    public string? Account { get; set; }      // the account that opened it (null = the first one)
}

// Drive is not a file system: items are known by id, a folder may hold several items of one name, and "Docs" are no files. So:
//  - a path is resolved name by name (a folder is listed once, the answer is remembered for a minute and forgotten at every change); of several
//    items of one name the first one is meant,
//  - a Google Doc / Sheet / Slides file is shown as "name.docx / .xlsx / .pptx" (a drawing as .pdf) and downloaded in that Office format,
//  - "/", "\" and "*" in a name are shown as look-alike characters ("*" marks the folder of a further account in a path),
//  - deleting moves the item to the Drive trash, and a shortcut is shown as what it points to but renamed or deleted as the shortcut it is.
internal static class GoogleDrive
{
    private const string Api = "https://www.googleapis.com/drive/v3/", UploadApi = "https://www.googleapis.com/upload/drive/v3/";
    private const string FolderMime = "application/vnd.google-apps.folder", ShortcutMime = "application/vnd.google-apps.shortcut", AppsMime = "application/vnd.google-apps.";
    private const string Fields = "id,name,mimeType,size,modifiedTime,shortcutDetails,imageMediaMetadata(width,height,rotation),videoMediaMetadata(width,height)";
    private const int Chunk = 262144 * 32;                 // resumable uploads want multiples of 256 KiB
    private const int Small = 5 << 20;                     // up to this a file goes in one request

    // who = the account (null = the first one)
    internal static Func<string?, bool, string> Token = (who, force) => GoogleAuth.GetToken(who, force);      // (replaced by the tests)
    internal static Func<string?, string> Account = who => GoogleAuth.Id(who);
    internal static TimeSpan KeepFor = TimeSpan.FromMinutes(1);      // how long what a folder held is believed

    // Id = the item itself (renamed, moved, deleted), Target = what it shows (listed, downloaded: differs for a shortcut).
    private sealed record Node(string Id, string Target, string Name, string Mime, bool IsDir, long Size, DateTime Time, string? ExportMime, string? Ext, int Width = 0, int Height = 0);
    private static readonly Node RootNode = new("root", "root", "", FolderMime, true, -1, default, null, null);
    // "Shared with me" is no folder of Drive but a query; it is shown as a folder of the root, and nothing can be put into it or changed about it
    private const string SharedName = "Shared with me";
    private static readonly Node SharedNode = new("sharedWithMe", "sharedWithMe", SharedName, FolderMime, true, -1, default, null, null);

    // the folder of the folders opened from links: its entries are the links ("link:<id>"); deleting one forgets the link
    private const string LinksName = "Opened by link";
    private static readonly Node LinksNode = new("links", "links", LinksName, FolderMime, true, -1, default, null, null);
    private static bool Of(GoogleLink l, string? who) => string.Equals(l.Account, who, StringComparison.OrdinalIgnoreCase);
    private static List<Node> LinkNodes(string? who) => (OnlineTransport.Config?.GoogleLinks ?? new()).Where(l => Of(l, who)).Select(l => new Node("link:" + l.Id, l.Id, l.Name, FolderMime, true, -1, default, null, null)).ToList();

    private static bool IsList(Node n) => n.Id == SharedNode.Id || n.Id == LinksNode.Id;
    private static Node Writable(Node n) => IsList(n) || n.Id.StartsWith("link:", StringComparison.Ordinal) ? throw new OnlineException("Open a folder inside this list first: the list itself cannot be changed") : n;

    private static readonly Dictionary<string, (string Mime, string Ext)> Office = new()
    {
        [AppsMime + "document"] = ("application/vnd.openxmlformats-officedocument.wordprocessingml.document", ".docx"),
        [AppsMime + "spreadsheet"] = ("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", ".xlsx"),
        [AppsMime + "presentation"] = ("application/vnd.openxmlformats-officedocument.presentationml.presentation", ".pptx"),
        [AppsMime + "drawing"] = ("application/pdf", ".pdf"),
    };

    // ---- names and answers ------------------------------------------------------------------------------------------
    private static string Str(JsonElement v, string key) => v.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";

    private static Node ToNode(JsonElement v)
    {
        string id = Str(v, "id"), target = id, name = Str(v, "name"), mime = Str(v, "mimeType");
        if (mime == ShortcutMime && v.TryGetProperty("shortcutDetails", out var sd) && Str(sd, "targetId") is { Length: > 0 } t) { target = t; mime = Str(sd, "targetMimeType"); }
        string? export = null, ext = null;
        if (Office.TryGetValue(mime, out var o)) { export = o.Mime; ext = o.Ext; if (!name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) name += ext; }
        name = name.Replace('/', '\u2215').Replace('\\', '\uFF3C').Replace('*', '\uFF0A');
        bool dir = mime == FolderMime;
        long size = !dir && long.TryParse(Str(v, "size"), out var n) ? n : 0;
        var time = v.TryGetProperty("modifiedTime", out var mt) && mt.TryGetDateTime(out var dt) ? dt.ToLocalTime() : default;
        int mw = 0, mh = 0;      // the size of a picture or video, said by the listing itself (a picture turned a quarter has them the other way round)
        foreach (var kind in new[] { "imageMediaMetadata", "videoMediaMetadata" })
            if (v.TryGetProperty(kind, out var m) && m.ValueKind == JsonValueKind.Object && m.TryGetProperty("width", out var w) && m.TryGetProperty("height", out var h) && w.TryGetInt32(out mw) && h.TryGetInt32(out mh))
            {
                if (m.TryGetProperty("rotation", out var rot) && rot.TryGetInt32(out var q) && q % 2 != 0) (mw, mh) = (mh, mw);
                break;
            }
        return new(id, target, name, mime, dir, dir ? -1 : size, time, export, ext, mw, mh);
    }

    private static Entry Make(Node n)
    {
        var e = new Entry { IsDir = n.IsDir };
        e.Rename(n.Name);
        e.Time = n.Time;
        if (!n.IsDir) e.Size = n.Size;
        (e.Width, e.Height) = (n.Width, n.Height);
        return e;
    }

    // the name Drive knows: without the Office ending that was added for display
    private static string DriveName(string shown, Node n) => n.Ext != null && shown.EndsWith(n.Ext, StringComparison.OrdinalIgnoreCase) ? shown[..^n.Ext.Length] : shown;

    private static string Esc(string s) => Uri.EscapeDataString(s);
    private static string Q(string s) => s.Replace("\\", "\\\\").Replace("'", "\\'");      // inside a query string literal

    private static OnlineException NotFound(string what)
    {
        var ex = new OnlineException("Not found on Google Drive: " + what); ex.Data["status"] = 404; return ex;
    }

    private static OnlineException Exists()
    {
        var ex = new OnlineException("Already exists on Google Drive"); ex.Data["status"] = 409; return ex;
    }

    // ---- HTTP -------------------------------------------------------------------------------------------------------
    // auth = false: an address that carries its own authorisation (a resumable upload)
    private static HttpResponseMessage Send(HttpMethod method, string url, string? who, Func<HttpContent?>? body = null, bool stoppable = false, bool auth = true)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new OnlineException("Refusing a non-HTTPS address");
        if (auth && !url.StartsWith("https://www.googleapis.com/", StringComparison.OrdinalIgnoreCase)) throw new OnlineException("Refusing to send the sign-in token to " + new Uri(url).Host);
        bool force = false, refreshed = false;
        for (int attempt = 0; ; attempt++)
        {
            if (stoppable) OnlineTransport.CheckStop();
            using var req = new HttpRequestMessage(method, url) { Content = body?.Invoke() };
            if (auth) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(who, force));
            HttpResponseMessage r;
            try { r = OnlineTransport.Await(ct => OnlineTransport.Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct), stoppable, req.Content == null ? OnlineTransport.Reply : null); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { throw new OnlineException("No connection to Google Drive", offline: true); }
            if (r.StatusCode == System.Net.HttpStatusCode.Unauthorized && auth && !refreshed) { refreshed = force = true; r.Dispose(); continue; }
            bool busy = (int)r.StatusCode is 429 or 500 or 502 or 503 or 504;
            if (!busy && r.StatusCode == System.Net.HttpStatusCode.Forbidden)      // Drive says "too many requests" with 403, too
            {
                var text = OnlineTransport.Text(r);
                busy = text.Contains("ateLimitExceeded", StringComparison.Ordinal);
                if (text.Contains("insufficient authentication scopes", StringComparison.OrdinalIgnoreCase))      // the sign-in was kept without the permission for Drive: it is no use, start anew
                {
                    r.Dispose(); GoogleAuth.SignOut(who);
                    throw new OnlineException("Twin was not allowed to use your Drive files. Open Google Drive again, sign in and tick the permission to see and manage your Drive files");
                }
                r.Content = new StringContent(text, Encoding.UTF8, "application/json");
            }
            if (busy && attempt < 4)
            {
                var wait = r.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2 << attempt);
                r.Dispose(); OnlineTransport.Pause(wait > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : wait, stoppable); continue;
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
            using var d = JsonDocument.Parse(OnlineTransport.Text(r));
            if (d.RootElement.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m)) msg = m.GetString() ?? "";
        }
        catch { }
        var ex = new OnlineException(r.StatusCode switch
        {
            System.Net.HttpStatusCode.NotFound => "Not found on Google Drive" + (msg.Length > 0 ? ": " + msg : ""),
            System.Net.HttpStatusCode.Conflict => "Already exists on Google Drive",
            System.Net.HttpStatusCode.Forbidden => "Google Drive denied access" + (msg.Length > 0 ? ": " + msg : ""),
            _ => msg.Length > 0 ? msg : $"Google Drive error {(int)r.StatusCode} {r.ReasonPhrase}".TrimEnd(),
        });
        ex.Data["status"] = (int)r.StatusCode;
        throw ex;
    }

    private static JsonElement Json(HttpMethod method, string url, string? who, object? body = null)
    {
        using var r = Send(method, url, who, body == null ? null : () => new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"));
        Check(r);
        var s = OnlineTransport.Text(r);
        if (s.Length == 0) return default;
        using var d = JsonDocument.Parse(s);
        return d.RootElement.Clone();
    }

    private static JsonElement Get(string url, string? who) => Json(HttpMethod.Get, url, who);

    // the account a path belongs to (null = the first one)
    internal static string? Who(string path) => OnlinePath.AccountName(OnlinePath.Split(path).Mount);
    private static string Rel(string path) => OnlinePath.Split(path).Rel;

    // ---- paths -> items ---------------------------------------------------------------------------------------------
    private static readonly ConcurrentDictionary<string, (Node Node, DateTime At)> _known = new();      // "a/b" (lower case) -> item
    private static readonly Dictionary<string, string> _knownFor = new();      // account -> the id its entries were learned under

    private static void Forget() => _known.Clear();

    private static List<Node> Children(Node folder, string? who)
    {
        if (!folder.IsDir) throw NotFound(folder.Name);
        if (folder.Id == LinksNode.Id) return LinkNodes(who);
        var list = new List<Node>(); string? page = null;
        do
        {
            var j = Get(Api + "files?q=" + Esc(folder.Id == SharedNode.Id ? "sharedWithMe=true and trashed=false" : $"'{Q(folder.Target)}' in parents and trashed=false") + "&fields=" + Esc($"nextPageToken,files({Fields})")
                + "&pageSize=1000&supportsAllDrives=true&includeItemsFromAllDrives=true" + (page != null ? "&pageToken=" + Esc(page) : ""), who);
            if (j.TryGetProperty("files", out var files)) foreach (var v in files.EnumerateArray()) list.Add(ToNode(v));
            page = j.TryGetProperty("nextPageToken", out var t) ? t.GetString() : null;
        } while (page != null);
        if (folder.Id == RootNode.Id) { list.Insert(0, SharedNode); if (OnlineTransport.Config?.GoogleLinks.Any(l => Of(l, who)) == true) list.Insert(1, LinksNode); }
        return list;
    }

    private static string Key(string? who, string rel) => (who ?? "").ToLowerInvariant() + "|" + rel.ToLowerInvariant();

    // remembers what a folder holds (of several items of one name the first one counts)
    private static void Remember_(string? who, string rel, List<Node> kids)
    {
        var seen = new HashSet<string>(); var now = DateTime.UtcNow;
        foreach (var k in kids) if (seen.Add(k.Name.ToLowerInvariant())) _known[Key(who, rel.Length == 0 ? k.Name : rel + "/" + k.Name)] = (k, now);
    }

    private static Node Resolve(string path)
    {
        var who = Who(path);
        Token(who, false);      // signs in when needed
        var account = Account(who);
        lock (_known)
            if (!_knownFor.TryGetValue(who ?? "", out var was) || was != account)
            {
                foreach (var k in _known.Keys.Where(k => k.StartsWith((who ?? "").ToLowerInvariant() + "|", StringComparison.Ordinal)).ToList()) _known.TryRemove(k, out _);
                _knownFor[who ?? ""] = account;
            }
        var node = RootNode; var rel = ""; (Node Node, DateTime At) c;
        foreach (var s in Rel(path).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var parent = rel; rel = rel.Length == 0 ? s : rel + "/" + s;
            if (_known.TryGetValue(Key(who, rel), out c) && DateTime.UtcNow - c.At < KeepFor) { node = c.Node; continue; }
            Remember_(who, parent, Children(node, who));
            node = _known.TryGetValue(Key(who, rel), out c) ? c.Node : throw NotFound(s);
        }
        return node;
    }

    private static Node? TryResolve(string path)
    {
        try { return Resolve(path); }
        catch (OnlineException ex) when (ex.Data["status"] is 404) { return null; }
    }

    // ---- browsing and simple operations -----------------------------------------------------------------------------
    public static List<Entry> Read(string path, Regex? filter)
    {
        var folder = Resolve(path);
        var kids = Children(folder, Who(path));
        Remember_(Who(path), Rel(path), kids);
        var list = new List<Entry>(kids.Count);
        foreach (var k in kids) if (filter == null || k.IsDir || filter.IsMatch(k.Name)) list.Add(Make(k));
        return list;
    }

    // The small picture Drive keeps of a file (null = none): files.get names a short-lived address (`...=s220`, the number is the size in pixels),
    // which is asked without the token (it is no address of the API).
    public static byte[]? Thumbnail(string path, int size = 400)
    {
        var who = Who(path); var n = Resolve(path);
        if (n.IsDir || IsList(n)) return null;
        var j = Get(Api + "files/" + Esc(n.Target) + "?fields=thumbnailLink&supportsAllDrives=true", who);
        if (j.ValueKind != JsonValueKind.Object || Str(j, "thumbnailLink") is not { Length: > 0 } link) return null;
        using var r = Send(HttpMethod.Get, System.Text.RegularExpressions.Regex.Replace(link, "=s\\d+$", "=s" + Math.Max(size, 400)), who, auth: false);
        return r.IsSuccessStatusCode ? OnlineTransport.Bytes(r) : null;
    }

    public static string DisplayName(string path)
    {
        if (OnlineTransport.Config != null && OnlineTransport.Config.FavoriteNames.TryGetValue(path, out var n) && n.Length > 0) return n;
        var rel = Rel(path);
        return rel.Length == 0 ? RootName(Who(path)) : RootName(Who(path)) + " › " + rel.Split('/').Last();
    }

    // The accounts Twin is signed in to (null = the first one).
    public static List<string?> SignedIn() => (GoogleAuth.SignedIn() ? new string?[] { null } : Array.Empty<string?>()).Concat(GoogleAuth.More()).ToList();

    // What an account's drive is called: just "Google Drive" while there is only one.
    public static string RootName(string? who) => who ?? (GoogleAuth.More().Count > 0 && GoogleAuth.Name() is { Length: > 0 } n ? n : OnlinePath.GoogleTitle);

    // The folder a link points to: it is remembered (settings) as an entry of "Opened by link" of the account that opened it; returns its path. A second link to it reuses the entry.
    // The folder may be shared with one of the accounts only: `first` is asked first, then the others.
    public static string MountFromLink(string link, string? first = null)
    {
        var id = OnlinePath.GoogleLinkId(link) ?? throw new OnlineException("That is not a link to a Google Drive folder");
        var cfg = OnlineTransport.Config ?? throw new OnlineException("Google Drive is not available");
        OnlineException? refused = null;
        var all = SignedIn(); if (all.Remove(first) || all.Count == 0) all.Insert(0, first);
        foreach (var who in all)
            try { return OpenLink(cfg, id, who); }
            catch (OnlineException ex) when (ex.Data["status"] is 401 or 403 or 404) { refused ??= ex; }
        throw refused!;
    }

    private static string OpenLink(Settings cfg, string id, string? who)
    {
        var j = Get(Api + $"files/{Esc(id)}?fields={Esc("id,name,mimeType")}&supportsAllDrives=true", who);
        if (Str(j, "mimeType") != FolderMime) throw new OnlineException("That link points to a file; open a link to a folder");
        if (!cfg.GoogleLinks.Any(l => l.Id == id && Of(l, who)))
        {
            var wanted = OnlineTransport.CleanName(Str(j, "name")); var name = wanted; int i = 2;
            while (cfg.GoogleLinks.Any(l => Of(l, who) && l.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) name = $"{wanted} ({i++})";
            cfg.Change(s => { if (!s.GoogleLinks.Any(l => l.Id == id && Of(l, who))) s.GoogleLinks.Add(new GoogleLink { Name = name, Id = id, Account = who }); });
            Forget();
        }
        return OnlinePath.Join(OnlinePath.Join(OnlinePath.GoogleAccountRoot(who), LinksName), cfg.GoogleLinks.First(l => l.Id == id && Of(l, who)).Name);
    }

    // Signs in to one more account and returns the root of its drive; one that Twin has already is only renewed and opened (Added = false).
    public static (string Root, bool Added) AddAccount()
    {
        var (who, added) = GoogleAuth.Add();
        return (OnlinePath.GoogleAccountRoot(who), added);
    }

    public static void CreateFolder(string parent, string name)
    {
        var p = Writable(Resolve(parent));
        if (TryResolve(OnlinePath.Join(parent, name)) != null) throw Exists();
        Json(HttpMethod.Post, Api + "files?fields=id&supportsAllDrives=true", Who(parent), new { name, mimeType = FolderMime, parents = new[] { p.Target } });
        Forget();
    }

    // A new small file; refused when the name is taken (Upload would replace the contents of the file that is there).
    public static void CreateFile(string parent, string name, byte[] contents)
    {
        var p = Writable(Resolve(parent));
        if (TryResolve(OnlinePath.Join(parent, name)) != null) throw Exists();
        Create(p, Who(parent), name, contents);
    }

    private static void Create(Node parent, string? who, string name, byte[] contents)
    {
        using var r = Send(HttpMethod.Post, UploadApi + "files?uploadType=multipart&fields=id&supportsAllDrives=true", who, () =>
        {
            var m = new MultipartContent("related");
            m.Add(new StringContent(JsonSerializer.Serialize(new { name, parents = new[] { parent.Target } }), Encoding.UTF8, "application/json"));
            m.Add(new ByteArrayContent(contents) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } });
            return m;
        });
        Check(r);
        Forget();
    }

    // The folders below `parent` (made when missing, an existing one is used); returns the path of the last one.
    public static string EnsureFolders(string parent, IEnumerable<string> names)
    {
        foreach (var n in names) { EnsureFolder(parent, n); parent = OnlinePath.Join(parent, n); }
        return parent;
    }

    private static void EnsureFolder(string parent, string name)
    {
        try { CreateFolder(parent, name); }
        catch (OnlineException ex) when (ex.Data["status"] is 409) { }      // already there: merge into it
    }

    public static void Rename(string path, string newName)
    {
        var n = Writable(Resolve(path));
        var old = OnlinePath.Leaf(path);
        if (!old.Equals(newName, StringComparison.OrdinalIgnoreCase) && TryResolve(OnlinePath.Join(OnlinePath.Parent(path), newName)) != null) throw Exists();
        Json(HttpMethod.Patch, Api + $"files/{Esc(n.Id)}?supportsAllDrives=true", Who(path), new { name = DriveName(newName, n) });
        Forget();
    }

    // to the trash of Drive: it can be taken out again there
    public static void Delete(string path) => Trash(Resolve(path), Who(path));

    private static void Trash(Node n, string? who)
    {
        if (n.Id.StartsWith("link:", StringComparison.Ordinal)) { var id = n.Id[5..]; OnlineTransport.Config?.Change(s => s.GoogleLinks.RemoveAll(l => l.Id == id && Of(l, who))); Forget(); return; }      // only the link goes
        Writable(n);
        Json(HttpMethod.Patch, Api + $"files/{Esc(n.Id)}?supportsAllDrives=true", who, new { trashed = true });
        Forget();
    }

    private static HashSet<string> Names(string dir) => Read(dir, null).Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    // The address of an item on the Google Drive website (opens in the browser).
    public static string WebUrl(string path)
    {
        var s = Str(Get(Api + $"files/{Esc(Resolve(path).Id)}?fields=webViewLink&supportsAllDrives=true", Who(path)), "webViewLink");
        if (!s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new OnlineException("Google Drive gave no web address for this item");
        return s;
    }

    // ---- search -----------------------------------------------------------------------------------------------------
    // Drive's own search: names and contents, everything of the account; the hits below `root` are kept, with the folder relative to it.
    // Which of its hits count is Twin's decision (Search.cs).
    public static IEnumerable<Entry> Search(string root, string text)
    {
        var top = Resolve(root); var who = Who(root);
        string? topId = top.Id == "root" ? Str(Get(Api + "files/root?fields=id", who), "id") : top.Target;
        var up = new Dictionary<string, (string? Parent, string Name)>();      // what is known of the folders above the hits
        string? page = null;
        var q = $"(name contains '{Q(text)}' or fullText contains '{Q(text)}') and trashed=false";
        do
        {
            var j = Get(Api + "files?q=" + Esc(q) + "&fields=" + Esc($"nextPageToken,files({Fields},parents)") + "&pageSize=200&supportsAllDrives=true&includeItemsFromAllDrives=true" + (page != null ? "&pageToken=" + Esc(page) : ""), who);
            if (j.TryGetProperty("files", out var files))
                foreach (var v in files.EnumerateArray())
                {
                    var n = ToNode(v); var e = Make(n);
                    string? parent = v.TryGetProperty("parents", out var ps) && ps.GetArrayLength() > 0 ? ps[0].GetString() : null;
                    var names = new List<string>(); bool below = false;
                    for (int guard = 0; parent != null && guard < 64; guard++)
                    {
                        if (parent == topId) { below = true; break; }
                        if (!up.TryGetValue(parent, out var f))
                        {
                            try { var g = Get(Api + $"files/{Esc(parent)}?fields=id,name,parents&supportsAllDrives=true", who); f = (g.TryGetProperty("parents", out var gp) && gp.GetArrayLength() > 0 ? gp[0].GetString() : null, ToNode(g).Name); }
                            catch (OnlineException ex) when (ex.Data["status"] is 403 or 404) { f = (null, ""); }      // not ours to see
                            up[parent] = f;
                        }
                        names.Insert(0, f.Name); parent = f.Parent;
                    }
                    e.Folder = below ? string.Join("\\", names) : "";
                    if (below) yield return e;
                }
            page = j.TryGetProperty("nextPageToken", out var t) ? t.GetString() : null;
        } while (page != null);
    }

    // ---- copy / move ------------------------------------------------------------------------------------------------
    public static readonly Transfer.ICloud Cloud = new Steps();

    private sealed class Steps : Transfer.ICloud
    {
        public List<Entry> List(string dir) => Read(dir, null);
        public void Download(OnlineItem item, string localDir, string name) => DownloadTree(item.Path, item.IsDir, item.Time, localDir, name);
        public void Upload(string local, string dir, string name) => UploadTree(local, dir, name);
        public void Copy(OnlineItem item, string dir, string name, bool move) => CopyWithin(item, dir, name, move);
        public void Delete(string path) => GoogleDrive.Delete(path);
    }

    // A copy next to the original, like the file system: "name - Copy.ext", then "name - Copy (2).ext". Returns the new name.
    public static string Duplicate(OnlineItem it)
    {
        var dir = OnlinePath.Parent(it.Path); var leaf = OnlinePath.Leaf(it.Path);
        var have = Names(dir);
        int dot = it.IsDir ? -1 : leaf.LastIndexOf('.');
        string stem = dot > 0 ? leaf[..dot] : leaf, ext = dot > 0 ? leaf[dot..] : "";
        var name = FileCommands.CopyName(stem, ext, have.Contains);
        CopyWithin(it, dir, name, false);
        return name;
    }

    // within Drive, on the server: a copy, or a move (Drive keeps the item and changes its parent)
    public static void CopyWithin(OnlineItem it, string destDir, string name, bool move)
    {
        var src = Resolve(it.Path); if (move || IsList(src)) Writable(src);
        var dest = Writable(Resolve(destDir)); var who = Who(destDir);
        if (TryResolve(OnlinePath.Join(destDir, name)) is { IsDir: false } old) Trash(old, who);      // the user was asked about it
        var drive = DriveName(name, src);
        if (move)
        {
            var from = Resolve(OnlinePath.Parent(it.Path));
            if (from.Id == SharedNode.Id) throw new OnlineException("Items cannot be moved out of the shared list: copy them instead");
            Json(HttpMethod.Patch, Api + $"files/{Esc(src.Id)}?addParents={Esc(dest.Target)}&removeParents={Esc(from.Target)}&supportsAllDrives=true", who, new { name = drive });
        }
        else CopyNode(src, dest.Target, drive, who);
        Forget();
    }

    private static void CopyNode(Node src, string parent, string name, string? who)
    {
        if (!src.IsDir) { Json(HttpMethod.Post, Api + $"files/{Esc(src.Target)}/copy?supportsAllDrives=true", who, new { name, parents = new[] { parent } }); return; }
        var made = Str(Json(HttpMethod.Post, Api + "files?fields=id&supportsAllDrives=true", who, new { name, mimeType = FolderMime, parents = new[] { parent } }), "id");
        Transfer.Each(Children(src, who), k => k.Name, k => CopyNode(k, made, DriveName(k.Name, k), who));
    }

    // ---- downloads and uploads --------------------------------------------------------------------------------------
    private static void DownloadTree(string src, bool isDir, DateTime time, string destDir, string name)
    {
        var target = System.IO.Path.Combine(destDir, OnlineTransport.SafeName(name));
        if (isDir)
        {
            Directory.CreateDirectory(target);
            Transfer.Each(Read(src, null), e => e.Name, e => DownloadTree(OnlinePath.Join(src, e.Name), e.IsDir, e.Time, target, e.Name));
        }
        else DownloadFile(src, target, time);
    }

    private static void DownloadFile(string path, string target, DateTime time)
    {
        var n = Resolve(path);
        if (n.IsDir) throw new OnlineException("This is a folder");
        string url;
        if (n.ExportMime != null) url = Api + $"files/{Esc(n.Target)}/export?mimeType={Esc(n.ExportMime)}";
        else if (n.Mime.StartsWith(AppsMime, StringComparison.Ordinal)) throw new OnlineException("This kind of Google Drive item cannot be downloaded");
        else url = Api + $"files/{Esc(n.Target)}?alt=media&supportsAllDrives=true";
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        using var r = Send(HttpMethod.Get, url, Who(path), stoppable: true);
        Check(r);
        var part = Transfer.Part(target);
        try
        {
            using (var fs = File.Create(part))
            {
                var from = r.Content.ReadAsStream(); var buf = new byte[1 << 17]; long done = 0, total = r.Content.Headers.ContentLength ?? 0;
                for (int k; (k = OnlineTransport.Await(ct => from.ReadAsync(buf, ct).AsTask(), true, OnlineTransport.Silence)) > 0;) { fs.Write(buf, 0, k); done += k; OnlineTransport.Work?.Report(done, total); OnlineTransport.CheckStop(); }
                if (total > 0 && done != total) throw new OnlineException("The connection to Google Drive was lost", offline: true);
            }
            File.Move(part, target, true);
        }
        catch { try { File.Delete(part); } catch { } throw; }      // an interrupted download leaves nothing behind
        var when = time != default ? time : n.Time;
        if (when != default) try { File.SetLastWriteTime(target, when); } catch { }
        if (Marked(path)) try { File.WriteAllText(target + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"); } catch { }
    }

    // files that come from somebody else (shared with the user, or from a link) carry the "from the internet" mark, like a browser download (as on OneDrive)
    private static bool Marked(string path) => Rel(path).Split('/')[0] is SharedName or LinksName;

    // a local file or folder (with everything below) into a Drive folder; links are not followed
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

    // creates the file, or replaces the contents of the one that is there
    private static void UploadFile(string local, string dest)
    {
        var parent = Writable(Resolve(OnlinePath.Parent(dest))); var name = OnlinePath.Leaf(dest); var who = Who(dest);
        var old = TryResolve(dest);
        if (old is { IsDir: true }) throw new OnlineException("A folder of this name exists there");
        var len = new FileInfo(local).Length;
        if (len <= Small)
        {
            var bytes = File.ReadAllBytes(local);
            if (old == null) { Create(parent, who, name, bytes); return; }
            using var r = Send(HttpMethod.Patch, UploadApi + $"files/{Esc(old.Id)}?uploadType=media&supportsAllDrives=true", who, () => new ByteArrayContent(bytes), stoppable: true);
            Check(r);
            Forget();
            return;
        }
        string start = old == null ? UploadApi + "files?uploadType=resumable&supportsAllDrives=true" : UploadApi + $"files/{Esc(old.Id)}?uploadType=resumable&supportsAllDrives=true";
        object meta = old == null ? new { name, parents = new[] { parent.Target } } : new { };
        using var init = Send(old == null ? HttpMethod.Post : HttpMethod.Patch, start, who, () => new StringContent(JsonSerializer.Serialize(meta), Encoding.UTF8, "application/json"));
        Check(init);
        var up = init.Headers.Location?.ToString() ?? throw new OnlineException("Google Drive gave no upload address");
        using var fs = File.OpenRead(local);
        var buf = new byte[Chunk];
        long pos = 0;
        while (pos < len)
        {
            OnlineTransport.Work?.Report(pos, len);
            int n = 0;
            while (n < buf.Length && pos + n < len) { int k = fs.Read(buf, n, (int)Math.Min(buf.Length - n, len - pos - n)); if (k <= 0) break; n += k; }
            long from = pos;
            using var r = Send(HttpMethod.Put, up, who, () =>
            {
                var c = new ByteArrayContent(buf, 0, n);
                c.Headers.ContentRange = new ContentRangeHeaderValue(from, from + n - 1, len);
                return c;
            }, stoppable: true, auth: false);
            if ((int)r.StatusCode is not (200 or 201 or 308)) Check(r);
            pos += n;
        }
        Forget();
    }

    // a file opened with its program (Enter): a temporary local copy; time = its last change, a changed file is another copy
    public static string CopyToOpen(string path, DateTime time) =>
        TempCopies.Default.ToOpen($"{path}|{time.Ticks}", OnlineTransport.SafeName(OnlinePath.Leaf(path)), target => DownloadFile(path, target, default));

    // a file dragged out of Twin: a temporary copy for its contents (the reader deletes it)
    public static string CopyToDrag(string path)
    {
        var target = System.IO.Path.Combine(TempCopies.Default.NewFolder("drag"), OnlineTransport.SafeName(OnlinePath.Leaf(path)));
        DownloadFile(path, target, default);
        return target;
    }

    // Is the account of this path known, and can it be opened without asking the user to sign in?
    public static bool KnownMount(string path) => OnlinePath.Split(path).Mount is not { } m || GoogleAuth.SignedIn(OnlinePath.AccountName(m));
    public static bool Ready(string path) => KnownMount(path) && GoogleAuth.SignedIn(Who(path));
}
