using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Twin;

internal sealed class OnlineException : Exception { public OnlineException(string message) : base(message) { } }

// A place in a OneDrive: the own drive (`Home`, the root of "onedrive:\") or a folder opened from a sharing link (saved in settings.json;
// it lives at "onedrive:\?Name", a first segment no real folder can have because OneDrive names cannot contain "?").
internal sealed class OnlineMount
{
    public string Name { get; set; } = "";
    public string DriveId { get; set; } = "";
    public string ItemId { get; set; } = "";
    public string? Link { get; set; }
}

// OneDrive through the Microsoft Graph API, shown as paths of the form  onedrive:\<mount>\folder\file  (nothing is mirrored on
// disk). Everything here is synchronous and meant for pool threads. The sign-in token is only ever sent to graph.microsoft.com;
// upload / download addresses that Graph hands out are pre-authorised and are fetched without it, over HTTPS only.
internal static class OnlineDrive
{
    public const string Scheme = "onedrive:";
    public const string Root = "onedrive:\\";
    public const string HomeName = "OneDrive";
    public const char SharedMark = '?';      // "onedrive:\?Name\..." = a folder opened from a sharing link
    private const string Graph = "https://graph.microsoft.com/v1.0/";

    public static Settings? Config;                                     // set by MainForm
    private static readonly OnlineMount Home = new() { Name = HomeName };
    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(10) };

    public readonly record struct Item(string Path, bool IsDir, DateTime Time);

    // ---- paths -------------------------------------------------------------------------------------------------------
    public static bool Is(string path) => path.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase);

    public static string[] Segments(string path) => path[Scheme.Length..].Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);

    // "onedrive:\a\b" -> (null, "a/b") (the own drive); "onedrive:\?Shared\a" -> ("Shared", "a")
    public static (string? Mount, string Rel) Split(string path)
    {
        var s = Segments(path);
        return s.Length > 0 && s[0].Length > 1 && s[0][0] == SharedMark ? (s[0][1..], string.Join("/", s.Skip(1))) : (null, string.Join("/", s));
    }

    // The top of the own drive or of a folder opened from a sharing link: each is a root of its own, nothing above it (not even This PC).
    public static bool IsOnlineRoot(string path) => Is(path) && (Segments(path).Length == 0 || Segments(path).Length == 1 && Split(path).Mount != null);

    public static string Join(string dir, string name) => dir.TrimEnd('\\') + "\\" + name;

    // "" (This PC) above the root
    public static string Parent(string path)
    {
        var s = Segments(path);
        return s.Length == 0 ? "" : s.Length == 1 ? Root : Scheme + "\\" + string.Join("\\", s.Take(s.Length - 1));
    }

    public static string Leaf(string path) => Is(path) ? (Segments(path).LastOrDefault() ?? "").TrimStart(SharedMark) : System.IO.Path.GetFileName(path.TrimEnd('\\'));

    // typed text ("onedrive:", "od:/Docs/x", ".." allowed) -> canonical path, or null when it is not an online path
    public static string? Parse(string text)
    {
        var s = text.Trim().Trim('"');
        int skip = s.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase) ? Scheme.Length : s.StartsWith("od:", StringComparison.OrdinalIgnoreCase) ? 3 : -1;
        if (skip < 0) return null;
        var stack = new List<string>();
        foreach (var seg in s[skip..].Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (seg == ".") continue;
            if (seg == "..") { if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); continue; }
            stack.Add(seg);
        }
        return stack.Count == 0 ? Root : Scheme + "\\" + string.Join("\\", stack);
    }

    // sharing links of the personal OneDrive (the only ones the consumer sign-in can open)
    public static bool IsLink(string text) =>
        Uri.TryCreate(text.Trim().Trim('"'), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && (u.Host.Equals("1drv.ms", StringComparison.OrdinalIgnoreCase) || u.Host.Equals("onedrive.live.com", StringComparison.OrdinalIgnoreCase));

    // Paths saved while the own drive was the first-level folder "OneDrive" and links were plain first-level names (`onedrive:\OneDrive\x`, `onedrive:\Photos\x`).
    public static string MigrateOld(string path)
    {
        if (!Is(path)) return path;
        var s = Segments(path);
        if (s.Length == 0) return path;
        if (s[0].Equals(HomeName, StringComparison.OrdinalIgnoreCase)) s = s.Skip(1).ToArray();
        else if (Config?.OnlineMounts.Any(m => m.Name.Equals(s[0], StringComparison.OrdinalIgnoreCase)) == true) s[0] = SharedMark + s[0];
        return s.Length == 0 ? Root : Scheme + "\\" + string.Join("\\", s);
    }

    // ---- mounts ------------------------------------------------------------------------------------------------------
    public static List<OnlineMount> Mounts()
    {
        var l = new List<OnlineMount> { Home };
        if (Config != null) l.AddRange(Config.OnlineMounts);
        return l;
    }

    private static OnlineMount? Find(string? name) => name == null ? Home : Mounts().FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

    public static bool KnownMount(string path) => Find(Split(path).Mount) != null;

    // Name shown for a path in menus (favourites, the Ctrl card): the friendly name when one was given
    public static string DisplayName(string path)
    {
        if (Config != null && Config.FavoriteNames.TryGetValue(path, out var n) && n.Length > 0) return n;
        var (m, rel) = Split(path);
        return rel.Length == 0 ? m ?? "OneDrive Online" : (m ?? "OneDrive") + " › " + rel.Split('/').Last();
    }

    // The folder a sharing link points to (a new mount; its name comes from OneDrive).
    public static OnlineMount MountFromLink(string link)
    {
        var enc = "u!" + Convert.ToBase64String(Encoding.UTF8.GetBytes(link.Trim().Trim('"'))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var j = Get(Graph + "shares/" + enc + "/driveItem?$select=id,name,folder,parentReference");
        if (!j.TryGetProperty("folder", out _)) throw new OnlineException("That link points to a file; open a link to a folder");
        var drive = j.GetProperty("parentReference").GetProperty("driveId").GetString() ?? "";
        return new OnlineMount { Name = CleanName(j.GetProperty("name").GetString() ?? "Shared"), DriveId = drive, ItemId = j.GetProperty("id").GetString() ?? "", Link = link.Trim().Trim('"') };
    }

    public static string CleanName(string n)
    {
        var c = string.Concat(n.Split(System.IO.Path.GetInvalidFileNameChars())).Trim();
        return c.Length == 0 ? "Shared" : c;
    }

    public static string UniqueMountName(string wanted)
    {
        var n = wanted; int i = 2;
        while (Find(n) != null) n = $"{wanted} ({i++})";
        return n;
    }

    public static void AddMount(OnlineMount m) { if (Config == null) return; Config.OnlineMounts.Add(m); }      // for this session; saved only while a favorite points into it (Settings.Save)

    private static (string Drive, string Item) Ids(OnlineMount m)
    {
        if (m.DriveId.Length == 0)
        {
            m.DriveId = Get(Graph + "me/drive?$select=id").GetProperty("id").GetString() ?? "";
            m.ItemId = Get(Graph + "me/drive/root?$select=id").GetProperty("id").GetString() ?? "";
        }
        return (m.DriveId, m.ItemId);
    }

    private static string EscapePath(string rel) => string.Join("/", rel.Split('/').Select(Uri.EscapeDataString));

    // Graph address of the item at `path` (+ a suffix such as "/children"): .../drives/{d}/items/{id}:/rel:/children
    private static string Url(string path, string suffix = "")
    {
        var (mn, rel) = Split(path);
        var m = Find(mn) ?? throw new OnlineException("Unknown OneDrive location: " + mn);
        var (d, i) = Ids(m);
        var b = Graph + "drives/" + Uri.EscapeDataString(d) + "/items/" + Uri.EscapeDataString(i);
        return rel.Length == 0 ? b + suffix : b + ":/" + EscapePath(rel) + ":" + suffix;
    }

    private static (string Drive, string Id) ItemIds(string path)
    {
        var (mn, rel) = Split(path);
        if (rel.Length == 0 && Find(mn) is { } m) return Ids(m);
        var j = Get(Url(path) + "?$select=id,parentReference");
        return (j.GetProperty("parentReference").GetProperty("driveId").GetString() ?? "", j.GetProperty("id").GetString() ?? "");
    }

    // ---- HTTP --------------------------------------------------------------------------------------------------------
    private static HttpResponseMessage Send(HttpMethod method, string url, Func<HttpContent?>? body = null, bool auth = true)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new OnlineException("Refusing a non-HTTPS address");
        if (auth && !url.StartsWith(Graph, StringComparison.OrdinalIgnoreCase)) throw new OnlineException("Refusing to send the sign-in token to " + new Uri(url).Host);
        bool force = false, refreshed = false;
        for (int attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(method, url) { Content = body?.Invoke() };
            if (auth) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", OnlineAuth.GetToken(force));
            HttpResponseMessage r;
            try { r = Http.Send(req, HttpCompletionOption.ResponseHeadersRead); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { throw new OnlineException("No connection to OneDrive"); }
            if (r.StatusCode == System.Net.HttpStatusCode.Unauthorized && auth && !refreshed) { refreshed = force = true; r.Dispose(); continue; }
            if ((int)r.StatusCode is 429 or 503 or 504 && attempt < 4)
            {
                var wait = r.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2 << attempt);
                r.Dispose(); Thread.Sleep(wait > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : wait); continue;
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
            using var d = JsonDocument.Parse(r.Content.ReadAsStringAsync().GetAwaiter().GetResult());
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

    private static JsonElement Json(HttpMethod method, string url, object? body = null)
    {
        using var r = Send(method, url, body == null ? null : () => new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"));
        Check(r);
        var s = r.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        if (s.Length == 0) return default;
        using var d = JsonDocument.Parse(s);
        return d.RootElement.Clone();
    }

    private static JsonElement Get(string url) => Json(HttpMethod.Get, url);

    // ---- browsing and simple operations ------------------------------------------------------------------------------
    public static List<Entry> Read(string path, Regex? filter)
    {
        var list = new List<Entry>();
        string? url = Url(path, "/children") + "?$top=500&$select=id,name,size,lastModifiedDateTime,folder,file,package,remoteItem";
        while (url != null)
        {
            var j = Get(url);
            foreach (var v in j.GetProperty("value").EnumerateArray())
            {
                var e = Parse(v);
                if (filter == null || e.IsDir || filter.IsMatch(e.Name)) list.Add(e);
            }
            url = j.TryGetProperty("@odata.nextLink", out var nl) ? nl.GetString() : null;
        }
        return list;
    }

    // ---- search -------------------------------------------------------------------------------------------------------
    // OneDrive's own search (Graph `search(q=...)`: the whole folder tree on the server, a few requests): it matches whole words / word
    // starts in names and, with `content`, in the files' texts. No regular expressions or wildcards. In name mode the hits are narrowed to
    // names that satisfy `match` (so a hit that only matched by its content is dropped); `sub` = false keeps only the folder itself.
    // `query` is what Graph is asked for (wildcard characters removed). Hits go to `hit` as they arrive.
    public static void Search(string root, bool sub, bool content, string query, Func<string, bool> match, Action<Entry> hit, int max, CancellationToken ct)
    {
        if (query.Trim().Length == 0) return;
        int n = 0;
        string rootRel = Split(root).Rel;
        string? url = Url(root, "/search(q='" + Uri.EscapeDataString(query.Trim().Replace("'", "''")) + "')") + "?$top=200";
        while (url != null && n < max)
        {
            ct.ThrowIfCancellationRequested();
            var j = Get(url);
            foreach (var v in j.GetProperty("value").EnumerateArray())
            {
                var e = Parse(v);
                if (content ? e.IsDir : !match(e.Name)) continue;
                string folder = "";
                if (v.TryGetProperty("parentReference", out var pr) && pr.TryGetProperty("path", out var pp) && pp.GetString() is { } ps)
                {
                    int k = ps.IndexOf("root:", StringComparison.Ordinal); var rel = k >= 0 ? ps[(k + 5)..].Trim('/') : "";
                    folder = rel.StartsWith(rootRel, StringComparison.OrdinalIgnoreCase) ? rel[rootRel.Length..].Trim('/') : "";
                }
                if (!sub && folder.Length > 0) continue;
                e.Folder = folder.Replace('/', '\\');
                hit(e); if (++n >= max) break;
            }
            url = j.TryGetProperty("@odata.nextLink", out var nl) ? nl.GetString() : null;
        }
    }

    // The address of an item on the OneDrive website (opens in the browser).
    public static string WebUrl(string path)
    {
        var s = Get(Url(path) + "?$select=webUrl").GetProperty("webUrl").GetString() ?? "";
        if (!s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new OnlineException("OneDrive gave no web address for this item");
        return s;
    }

    private static Entry Parse(JsonElement v)
    {
        var name = v.GetProperty("name").GetString() ?? "";
        bool dir = v.TryGetProperty("folder", out _) || (v.TryGetProperty("remoteItem", out var ri) && ri.TryGetProperty("folder", out _));
        var e = new Entry { Name = name, IsDir = dir };
        if (v.TryGetProperty("lastModifiedDateTime", out var t) && t.TryGetDateTime(out var dt)) e.Time = dt.ToLocalTime();
        if (dir) e.Stem = name;
        else
        {
            e.Size = v.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var n) ? n : 0;
            int i = name.LastIndexOf('.');
            if (i > 0 && i < name.Length - 1) { e.Stem = name[..i]; e.Ext = name[(i + 1)..]; } else e.Stem = name;
        }
        return e;
    }

    public static void CreateFolder(string parent, string name) =>
        Json(HttpMethod.Post, Url(parent, "/children"), new Dictionary<string, object> { ["name"] = name, ["folder"] = new Dictionary<string, object>(), ["@microsoft.graph.conflictBehavior"] = "fail" });

    private static void EnsureFolder(string parent, string name)
    {
        try { CreateFolder(parent, name); }
        catch (OnlineException ex) when (ex.Data["status"] is 409) { }      // already there: merge into it
    }

    public static void Rename(string path, string newName) => Json(HttpMethod.Patch, Url(path), new Dictionary<string, object> { ["name"] = newName });

    public static void Delete(string path)
    {
        using var r = Send(HttpMethod.Delete, Url(path));
        Check(r);
    }

    private static HashSet<string> Names(string dir) => Read(dir, null).Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    // which of `names` already exist in `dest` (a local folder or an online one)
    public static List<string> Existing(string dest, IEnumerable<string> names)
    {
        if (Is(dest)) { var have = Names(dest); return names.Where(have.Contains).ToList(); }
        return names.Where(n => File.Exists(System.IO.Path.Combine(dest, n)) || Directory.Exists(System.IO.Path.Combine(dest, n))).ToList();
    }

    // ---- copy / move between local folders and OneDrive --------------------------------------------------------------
    // Returns the sources that were transferred (the caller recycles local ones after a move).
    public static List<string> Transfer(IReadOnlyList<Item> items, string dest, bool move, Action<string>? say)
    {
        var done = new List<string>(); int n = 0;
        foreach (var it in items)
        {
            var name = Leaf(it.Path);
            say?.Invoke($"{(move ? "Moving" : "Copying")} {name}  ({++n}/{items.Count})");
            bool sc = Is(it.Path), dc = Is(dest);
            if (sc && dc)
            {
                if (string.Equals(Parent(it.Path).TrimEnd('\\'), dest.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;      // same folder
                CloudToCloud(it, dest, name, move);
            }
            else if (sc) { DownloadTree(it.Path, it.IsDir, it.Time, dest, name, Marked(it.Path)); if (move) Delete(it.Path); }
            else UploadTree(it.Path, dest, name);
            done.Add(it.Path);
        }
        return done;
    }

    // A copy next to the original, like the file system: "name - Copy.ext", then "name - Copy (2).ext" (server-side copy). Returns the new name.
    public static string Duplicate(Item it)
    {
        var dir = Parent(it.Path); var leaf = Leaf(it.Path);
        var have = Names(dir);
        int dot = it.IsDir ? -1 : leaf.LastIndexOf('.');
        string stem = dot > 0 ? leaf[..dot] : leaf, ext = dot > 0 ? leaf[dot..] : "";
        string name; for (int n = 1; ; n++) { name = $"{stem} - Copy{(n > 1 ? $" ({n})" : "")}{ext}"; if (!have.Contains(name)) break; }
        CloudToCloud(it, dir, name, false);
        return name;
    }

    private static void CloudToCloud(Item it, string destDir, string name, bool move)
    {
        var (sd, _) = ItemIds(it.Path); var (dd, did) = ItemIds(destDir);
        if (!string.Equals(sd, dd, StringComparison.OrdinalIgnoreCase))
        {
            // different drives: through a temporary copy
            var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Twin", "online", Guid.NewGuid().ToString("N"));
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
            using var r = Send(HttpMethod.Get, monitor, null, auth: false);
            if ((int)r.StatusCode is 303 or 302) return;
            Check(r);
            using var d = JsonDocument.Parse(r.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            var st = d.RootElement.TryGetProperty("status", out var s) ? s.GetString() : "";
            if (st == "completed") return;
            if (st == "failed") throw new OnlineException("OneDrive could not finish the copy");
            Thread.Sleep(1000);
        }
        throw new OnlineException("The copy is taking too long on OneDrive's side");
    }

    // files that come from somebody else's link carry the "from the internet" mark, like a browser download
    private static bool Marked(string path) => Split(path).Mount != null;

    private static string SafeName(string name)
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
            foreach (var e in Read(src, null)) DownloadTree(Join(src, e.Name), e.IsDir, e.Time, target, e.Name, mark);
        }
        else DownloadFile(src, target, time, mark);
    }

    private static void DownloadFile(string path, string target, DateTime time, bool mark)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        using var r0 = Send(HttpMethod.Get, Url(path, "/content"));
        HttpResponseMessage r1 = r0;
        string? loc = (int)r0.StatusCode is 301 or 302 or 303 or 307 or 308 ? r0.Headers.Location?.ToString() : null;
        try
        {
            if (loc != null) r1 = Send(HttpMethod.Get, loc, null, auth: false); else Check(r0);
            Check(r1);
            var part = target + ".part";
            using (var fs = File.Create(part)) r1.Content.ReadAsStream().CopyTo(fs);
            File.Move(part, target, true);
        }
        finally { if (!ReferenceEquals(r1, r0)) r1.Dispose(); }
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
            var sub = Join(destDir, name);
            foreach (var f in Directory.EnumerateFileSystemEntries(local)) UploadTree(f, sub, System.IO.Path.GetFileName(f));
        }
        else UploadFile(local, Join(destDir, name));
    }

    private const int Chunk = 327680 * 32;              // upload sessions want multiples of 320 KiB

    private static void UploadFile(string local, string dest)
    {
        var len = new FileInfo(local).Length;
        if (len <= 4 << 20)
        {
            var bytes = File.ReadAllBytes(local);
            using var r = Send(HttpMethod.Put, Url(dest, "/content"), () => new ByteArrayContent(bytes));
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
            int n = 0;
            while (n < buf.Length && pos + n < len) { int k = fs.Read(buf, n, (int)Math.Min(buf.Length - n, len - pos - n)); if (k <= 0) break; n += k; }
            long from = pos;
            using var r = Send(HttpMethod.Put, up, () =>
            {
                var c = new ByteArrayContent(buf, 0, n);
                c.Headers.ContentRange = new ContentRangeHeaderValue(from, from + n - 1, len);
                return c;
            }, auth: false);
            if ((int)r.StatusCode is not (200 or 201 or 202)) Check(r);
            pos += n;
        }
    }

    // a file opened with its program (Enter): a temporary local copy
    public static string DownloadToTemp(string path)
    {
        var name = SafeName(Leaf(path));
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Twin", "online", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant())))[..16]);
        var target = System.IO.Path.Combine(dir, name);
        DownloadFile(path, target, default, Marked(path));
        return target;
    }
}
