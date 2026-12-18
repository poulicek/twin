using System.Collections.Concurrent;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Twin;

// Google Drive (My Drive) through the Drive API v3, shown as paths of the form  gdrive:\folder\file  (nothing is mirrored on disk). Everything here is
// synchronous and meant for pool threads; the waiting, the stop button and the transport are those of OnlineDrive (OnlineDrive.Http, Await, Pause).
// The sign-in token goes only to https://www.googleapis.com/; the address of a resumable upload carries its own authorisation and is used without it.
//
// A Drive folder opened from a link (saved in settings.json; it lives at "gdrive:\Opened by link\Name").
internal sealed class GoogleLink
{
    public string Name { get; set; } = "";
    public string Id { get; set; } = "";
}

// Drive is not a file system: items are known by id, a folder may hold several items of one name, and "Docs" are no files. So:
//  - a path is resolved name by name (a folder is listed once, the answer is remembered for a minute and forgotten at every change); of several
//    items of one name the first one is meant,
//  - a Google Doc / Sheet / Slides file is shown as "name.docx / .xlsx / .pptx" (a drawing as .pdf) and downloaded in that Office format,
//  - "/" and "\" in a name are shown as look-alike characters,
//  - deleting moves the item to the Drive trash, and a shortcut is shown as what it points to but renamed or deleted as the shortcut it is.
internal static class GoogleDrive
{
    private const string Api = "https://www.googleapis.com/drive/v3/", UploadApi = "https://www.googleapis.com/upload/drive/v3/";
    private const string FolderMime = "application/vnd.google-apps.folder", ShortcutMime = "application/vnd.google-apps.shortcut", AppsMime = "application/vnd.google-apps.";
    private const string Fields = "id,name,mimeType,size,modifiedTime,shortcutDetails";
    private const int Chunk = 262144 * 32;                 // resumable uploads want multiples of 256 KiB
    private const int Small = 5 << 20;                     // up to this a file goes in one request

    internal static Func<bool, string> Token = force => GoogleAuth.GetToken(force);      // (replaced by the tests)
    internal static Func<string> Account = () => GoogleAuth.Id();
    internal static TimeSpan KeepFor = TimeSpan.FromMinutes(1);      // how long what a folder held is believed

    // Id = the item itself (renamed, moved, deleted), Target = what it shows (listed, downloaded: differs for a shortcut).
    private sealed record Node(string Id, string Target, string Name, string Mime, bool IsDir, long Size, DateTime Time, string? ExportMime, string? Ext);
    private static readonly Node RootNode = new("root", "root", "", FolderMime, true, -1, default, null, null);
    // "Shared with me" is no folder of Drive but a query; it is shown as a folder of the root, and nothing can be put into it or changed about it
    private const string SharedName = "Shared with me";
    private static readonly Node SharedNode = new("sharedWithMe", "sharedWithMe", SharedName, FolderMime, true, -1, default, null, null);

    // the folder of the folders opened from links: its entries are the links ("link:<id>"); deleting one forgets the link
    private const string LinksName = "Opened by link";
    private static readonly Node LinksNode = new("links", "links", LinksName, FolderMime, true, -1, default, null, null);
    private static List<Node> LinkNodes() => (OnlineDrive.Config?.GoogleLinks ?? new()).Select(l => new Node("link:" + l.Id, l.Id, l.Name, FolderMime, true, -1, default, null, null)).ToList();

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
        name = name.Replace('/', '\u2215').Replace('\\', '\uFF3C');
        bool dir = mime == FolderMime;
        long size = !dir && long.TryParse(Str(v, "size"), out var n) ? n : 0;
        var time = v.TryGetProperty("modifiedTime", out var mt) && mt.TryGetDateTime(out var dt) ? dt.ToLocalTime() : default;
        return new(id, target, name, mime, dir, dir ? -1 : size, time, export, ext);
    }

    private static Entry Make(Node n)
    {
        var e = new Entry { IsDir = n.IsDir };
        e.Rename(n.Name);
        e.Time = n.Time;
        if (!n.IsDir) e.Size = n.Size;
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
    private static HttpResponseMessage Send(HttpMethod method, string url, Func<HttpContent?>? body = null, bool stoppable = false, bool auth = true)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new OnlineException("Refusing a non-HTTPS address");
        if (auth && !url.StartsWith("https://www.googleapis.com/", StringComparison.OrdinalIgnoreCase)) throw new OnlineException("Refusing to send the sign-in token to " + new Uri(url).Host);
        bool force = false, refreshed = false;
        for (int attempt = 0; ; attempt++)
        {
            if (stoppable) OnlineDrive.CheckStop();
            using var req = new HttpRequestMessage(method, url) { Content = body?.Invoke() };
            if (auth) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(force));
            HttpResponseMessage r;
            try { r = OnlineDrive.Await(ct => OnlineDrive.Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct), stoppable); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { throw new OnlineException("No connection to Google Drive", offline: true); }
            if (r.StatusCode == System.Net.HttpStatusCode.Unauthorized && auth && !refreshed) { refreshed = force = true; r.Dispose(); continue; }
            bool busy = (int)r.StatusCode is 429 or 500 or 502 or 503 or 504;
            if (!busy && r.StatusCode == System.Net.HttpStatusCode.Forbidden)      // Drive says "too many requests" with 403, too
            {
                var text = OnlineDrive.Text(r);
                busy = text.Contains("ateLimitExceeded", StringComparison.Ordinal);
                if (text.Contains("insufficient authentication scopes", StringComparison.OrdinalIgnoreCase))      // the sign-in was kept without the permission for Drive: it is no use, start anew
                {
                    r.Dispose(); GoogleAuth.SignOut();
                    throw new OnlineException("Twin was not allowed to use your Drive files. Open Google Drive again, sign in and tick the permission to see and manage your Drive files");
                }
                r.Content = new StringContent(text, Encoding.UTF8, "application/json");
            }
            if (busy && attempt < 4)
            {
                var wait = r.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2 << attempt);
                r.Dispose(); OnlineDrive.Pause(wait > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : wait, stoppable); continue;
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
            using var d = JsonDocument.Parse(OnlineDrive.Text(r));
            if (d.RootElement.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m)) msg = m.GetString() ?? "";
        }
        catch { }
        var ex = new OnlineException(r.StatusCode switch
        {
            System.Net.HttpStatusCode.NotFound => "Not found on Google Drive" + (msg.Length > 0 ? ": " + msg : ""),
            System.Net.HttpStatusCode.Conflict => "Already exists on Google Drive",
            System.Net.HttpStatusCode.Forbidden => "Google Drive denied access" + (msg.Length > 0 ? ": " + msg : ""),
            _ => msg.Length > 0 ? msg : $"Google Drive error {(int)r.StatusCode}",
        });
        ex.Data["status"] = (int)r.StatusCode;
        throw ex;
    }

    private static JsonElement Json(HttpMethod method, string url, object? body = null)
    {
        using var r = Send(method, url, body == null ? null : () => new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"));
        Check(r);
        var s = OnlineDrive.Text(r);
        if (s.Length == 0) return default;
        using var d = JsonDocument.Parse(s);
        return d.RootElement.Clone();
    }

    private static JsonElement Get(string url) => Json(HttpMethod.Get, url);

    // ---- paths -> items ---------------------------------------------------------------------------------------------
    private static readonly ConcurrentDictionary<string, (Node Node, DateTime At)> _known = new();      // "a/b" (lower case) -> item
    private static string _knownFor = "";

    private static void Forget() => _known.Clear();

    private static List<Node> Children(Node folder)
    {
        if (!folder.IsDir) throw NotFound(folder.Name);
        if (folder.Id == LinksNode.Id) return LinkNodes();
        var list = new List<Node>(); string? page = null;
        do
        {
            var j = Get(Api + "files?q=" + Esc(folder.Id == SharedNode.Id ? "sharedWithMe=true and trashed=false" : $"'{Q(folder.Target)}' in parents and trashed=false") + "&fields=" + Esc($"nextPageToken,files({Fields})")
                + "&pageSize=1000&supportsAllDrives=true&includeItemsFromAllDrives=true" + (page != null ? "&pageToken=" + Esc(page) : ""));
            if (j.TryGetProperty("files", out var files)) foreach (var v in files.EnumerateArray()) list.Add(ToNode(v));
            page = j.TryGetProperty("nextPageToken", out var t) ? t.GetString() : null;
        } while (page != null);
        if (folder.Id == RootNode.Id) { list.Insert(0, SharedNode); if (OnlineDrive.Config?.GoogleLinks.Count > 0) list.Insert(1, LinksNode); }
        return list;
    }

    private static string Key(string rel) => rel.ToLowerInvariant();

    // remembers what a folder holds (of several items of one name the first one counts)
    private static void Remember_(string rel, List<Node> kids)
    {
        var seen = new HashSet<string>(); var now = DateTime.UtcNow;
        foreach (var k in kids) if (seen.Add(Key(k.Name))) _known[Key(rel.Length == 0 ? k.Name : rel + "/" + k.Name)] = (k, now);
    }

    private static Node Resolve(string path)
    {
        Token(false);      // signs in when needed
        var account = Account();
        lock (_known) if (_knownFor != account) { _known.Clear(); _knownFor = account; }
        var node = RootNode; var rel = ""; (Node Node, DateTime At) c;
        foreach (var s in OnlinePath.Segments(path))
        {
            var parent = rel; rel = rel.Length == 0 ? s : rel + "/" + s;
            if (_known.TryGetValue(Key(rel), out c) && DateTime.UtcNow - c.At < KeepFor) { node = c.Node; continue; }
            Remember_(parent, Children(node));
            node = _known.TryGetValue(Key(rel), out c) ? c.Node : throw NotFound(s);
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
        var kids = Children(folder);
        Remember_(string.Join("/", OnlinePath.Segments(path)), kids);
        var list = new List<Entry>(kids.Count);
        foreach (var k in kids) if (filter == null || k.IsDir || filter.IsMatch(k.Name)) list.Add(Make(k));
        return list;
    }

    public static string DisplayName(string path)
    {
        if (OnlineDrive.Config != null && OnlineDrive.Config.FavoriteNames.TryGetValue(path, out var n) && n.Length > 0) return n;
        var rel = OnlinePath.Split(path).Rel;
        return rel.Length == 0 ? OnlinePath.GoogleTitle : OnlinePath.GoogleTitle + " › " + rel.Split('/').Last();
    }

    // The folder a link points to: it is remembered (settings) as an entry of "Opened by link"; returns its path. A second link to it reuses the entry.
    public static string MountFromLink(string link)
    {
        var id = OnlinePath.GoogleLinkId(link) ?? throw new OnlineException("That is not a link to a Google Drive folder");
        var cfg = OnlineDrive.Config ?? throw new OnlineException("Google Drive is not available");
        var j = Get(Api + $"files/{Esc(id)}?fields={Esc("id,name,mimeType")}&supportsAllDrives=true");
        if (Str(j, "mimeType") != FolderMime) throw new OnlineException("That link points to a file; open a link to a folder");
        if (!cfg.GoogleLinks.Any(l => l.Id == id))
        {
            var wanted = OnlineDrive.CleanName(Str(j, "name")); var name = wanted; int i = 2;
            while (cfg.GoogleLinks.Any(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) name = $"{wanted} ({i++})";
            cfg.Change(s => { if (!s.GoogleLinks.Any(l => l.Id == id)) s.GoogleLinks.Add(new GoogleLink { Name = name, Id = id }); });
            Forget();
        }
        return OnlinePath.Join(OnlinePath.Join(OnlinePath.GoogleRoot, LinksName), cfg.GoogleLinks.First(l => l.Id == id).Name);
    }

    // Signs in when there is no sign-in yet; Added = false when Twin was signed in already.
    public static (string Root, bool Added) AddAccount() => (OnlinePath.GoogleRoot, GoogleAuth.SignInNow());

    public static void CreateFolder(string parent, string name)
    {
        var p = Writable(Resolve(parent));
        if (TryResolve(OnlinePath.Join(parent, name)) != null) throw Exists();
        Json(HttpMethod.Post, Api + "files?fields=id&supportsAllDrives=true", new { name, mimeType = FolderMime, parents = new[] { p.Target } });
        Forget();
    }

    // A new small file; refused when the name is taken (Upload would replace the contents of the file that is there).
    public static void CreateFile(string parent, string name, byte[] contents)
    {
        var p = Writable(Resolve(parent));
        if (TryResolve(OnlinePath.Join(parent, name)) != null) throw Exists();
        Create(p, name, contents);
    }

    private static void Create(Node parent, string name, byte[] contents)
    {
        using var r = Send(HttpMethod.Post, UploadApi + "files?uploadType=multipart&fields=id&supportsAllDrives=true", () =>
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
        Json(HttpMethod.Patch, Api + $"files/{Esc(n.Id)}?supportsAllDrives=true", new { name = DriveName(newName, n) });
        Forget();
    }

    // to the trash of Drive: it can be taken out again there
    public static void Delete(string path) => Trash(Resolve(path));

    private static void Trash(Node n)
    {
        if (n.Id.StartsWith("link:", StringComparison.Ordinal)) { var id = n.Id[5..]; OnlineDrive.Config?.Change(s => s.GoogleLinks.RemoveAll(l => l.Id == id)); Forget(); return; }      // only the link goes
        Writable(n);
        Json(HttpMethod.Patch, Api + $"files/{Esc(n.Id)}?supportsAllDrives=true", new { trashed = true });
        Forget();
    }

    private static HashSet<string> Names(string dir) => Read(dir, null).Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    // The address of an item on the Google Drive website (opens in the browser).
    public static string WebUrl(string path)
    {
        var s = Str(Get(Api + $"files/{Esc(Resolve(path).Id)}?fields=webViewLink&supportsAllDrives=true"), "webViewLink");
        if (!s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new OnlineException("Google Drive gave no web address for this item");
        return s;
    }

    // ---- search -----------------------------------------------------------------------------------------------------
    // Drive's own search: names and contents, everything of the account; the hits below `root` are kept, with the folder relative to it.
    // Which of its hits count is Twin's decision (Search.cs).
    public static IEnumerable<Entry> Search(string root, string text)
    {
        var top = Resolve(root);
        string? topId = top.Id == "root" ? Str(Get(Api + "files/root?fields=id"), "id") : top.Target;
        var up = new Dictionary<string, (string? Parent, string Name)>();      // what is known of the folders above the hits
        string? page = null;
        var q = $"(name contains '{Q(text)}' or fullText contains '{Q(text)}') and trashed=false";
        do
        {
            var j = Get(Api + "files?q=" + Esc(q) + "&fields=" + Esc($"nextPageToken,files({Fields},parents)") + "&pageSize=200&supportsAllDrives=true&includeItemsFromAllDrives=true" + (page != null ? "&pageToken=" + Esc(page) : ""));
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
                            try { var g = Get(Api + $"files/{Esc(parent)}?fields=id,name,parents&supportsAllDrives=true"); f = (g.TryGetProperty("parents", out var gp) && gp.GetArrayLength() > 0 ? gp[0].GetString() : null, ToNode(g).Name); }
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
        public void Download(OnlineDrive.Item item, string localDir, string name) => DownloadTree(item.Path, item.IsDir, item.Time, localDir, name);
        public void Upload(string local, string dir, string name) => UploadTree(local, dir, name);
        public void Copy(OnlineDrive.Item item, string dir, string name, bool move) => CopyWithin(item, dir, name, move);
        public void Delete(string path) => GoogleDrive.Delete(path);
    }

    // A copy next to the original, like the file system: "name - Copy.ext", then "name - Copy (2).ext". Returns the new name.
    public static string Duplicate(OnlineDrive.Item it)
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
    public static void CopyWithin(OnlineDrive.Item it, string destDir, string name, bool move)
    {
        var src = Resolve(it.Path); if (move || IsList(src)) Writable(src);
        var dest = Writable(Resolve(destDir));
        if (TryResolve(OnlinePath.Join(destDir, name)) is { IsDir: false } old) Trash(old);      // the user was asked about it
        var drive = DriveName(name, src);
        if (move)
        {
            var from = Resolve(OnlinePath.Parent(it.Path));
            if (from.Id == SharedNode.Id) throw new OnlineException("Items cannot be moved out of the shared list: copy them instead");
            Json(HttpMethod.Patch, Api + $"files/{Esc(src.Id)}?addParents={Esc(dest.Target)}&removeParents={Esc(from.Target)}&supportsAllDrives=true", new { name = drive });
        }
        else CopyNode(src, dest.Target, drive);
        Forget();
    }

    private static void CopyNode(Node src, string parent, string name)
    {
        if (!src.IsDir) { Json(HttpMethod.Post, Api + $"files/{Esc(src.Target)}/copy?supportsAllDrives=true", new { name, parents = new[] { parent } }); return; }
        var made = Str(Json(HttpMethod.Post, Api + "files?fields=id&supportsAllDrives=true", new { name, mimeType = FolderMime, parents = new[] { parent } }), "id");
        Transfer.Each(Children(src), k => k.Name, k => CopyNode(k, made, DriveName(k.Name, k)));
    }

    // ---- downloads and uploads --------------------------------------------------------------------------------------
    private static void DownloadTree(string src, bool isDir, DateTime time, string destDir, string name)
    {
        var target = System.IO.Path.Combine(destDir, OnlineDrive.SafeName(name));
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
        using var r = Send(HttpMethod.Get, url, stoppable: true);
        Check(r);
        var part = Transfer.Part(target);
        try
        {
            using (var fs = File.Create(part))
            {
                var from = r.Content.ReadAsStream(); var buf = new byte[1 << 17]; long done = 0, total = r.Content.Headers.ContentLength ?? 0;
                for (int k; (k = OnlineDrive.Await(ct => from.ReadAsync(buf, ct).AsTask(), true, OnlineDrive.Silence)) > 0;) { fs.Write(buf, 0, k); done += k; OnlineDrive.Work?.Report(done, total); OnlineDrive.CheckStop(); }
                if (total > 0 && done != total) throw new OnlineException("The connection to Google Drive was lost", offline: true);
            }
            File.Move(part, target, true);
        }
        catch { try { File.Delete(part); } catch { } throw; }      // an interrupted download leaves nothing behind
        var when = time != default ? time : n.Time;
        if (when != default) try { File.SetLastWriteTime(target, when); } catch { }
    }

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
        var parent = Writable(Resolve(OnlinePath.Parent(dest))); var name = OnlinePath.Leaf(dest);
        var old = TryResolve(dest);
        if (old is { IsDir: true }) throw new OnlineException("A folder of this name exists there");
        var len = new FileInfo(local).Length;
        if (len <= Small)
        {
            var bytes = File.ReadAllBytes(local);
            if (old == null) { Create(parent, name, bytes); return; }
            using var r = Send(HttpMethod.Patch, UploadApi + $"files/{Esc(old.Id)}?uploadType=media&supportsAllDrives=true", () => new ByteArrayContent(bytes), stoppable: true);
            Check(r);
            Forget();
            return;
        }
        string start = old == null ? UploadApi + "files?uploadType=resumable&supportsAllDrives=true" : UploadApi + $"files/{Esc(old.Id)}?uploadType=resumable&supportsAllDrives=true";
        object meta = old == null ? new { name, parents = new[] { parent.Target } } : new { };
        using var init = Send(old == null ? HttpMethod.Post : HttpMethod.Patch, start, () => new StringContent(JsonSerializer.Serialize(meta), Encoding.UTF8, "application/json"));
        Check(init);
        var up = init.Headers.Location?.ToString() ?? throw new OnlineException("Google Drive gave no upload address");
        using var fs = File.OpenRead(local);
        var buf = new byte[Chunk];
        long pos = 0;
        while (pos < len)
        {
            OnlineDrive.Work?.Report(pos, len);
            int n = 0;
            while (n < buf.Length && pos + n < len) { int k = fs.Read(buf, n, (int)Math.Min(buf.Length - n, len - pos - n)); if (k <= 0) break; n += k; }
            long from = pos;
            using var r = Send(HttpMethod.Put, up, () =>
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
        TempCopies.Default.ToOpen($"{path}|{time.Ticks}", OnlineDrive.SafeName(OnlinePath.Leaf(path)), target => DownloadFile(path, target, default));

    // a file dragged out of Twin: a temporary copy for its contents (the reader deletes it)
    public static string CopyToDrag(string path)
    {
        var target = System.IO.Path.Combine(TempCopies.Default.NewFolder("drag"), OnlineDrive.SafeName(OnlinePath.Leaf(path)));
        DownloadFile(path, target, default);
        return target;
    }

    // Between OneDrive and Drive nothing is shared: through a temporary copy.
    public static void Across(OnlineDrive.Item it, string destDir, string name, bool move)
    {
        var tmp = TempCopies.Default.NewFolder("transfer");
        try
        {
            OnlineDrive.Cloud.Download(it, tmp, name);
            OnlineDrive.Cloud.Upload(System.IO.Path.Combine(tmp, name), destDir, name);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
        if (move) OnlineDrive.Delete(it.Path);
    }
}
