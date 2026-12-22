using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Twin.OnlineTransport;

namespace Twin;

// The requests of one cloud client (OnlineDrive, GoogleDrive), the same for both: HTTPS only, the sign-in token only to the service's own API host,
// one renewal of a refused token, waiting and asking again while the server is busy, the service's errors as OnlineException (with Data["status"]),
// downloads into a part file and uploads in pieces. Each client keeps only how a path becomes a request.
internal sealed class OnlineHttp(string service, string tokenHost, Func<string?, bool, string> tokenOf)
{
    public string Service => service;

    // Read when the server says 403 (Google Drive says "too many requests" with it, too): true = busy, ask again later; may throw. null = a 403 is a refusal.
    public Func<string, string?, bool>? Forbidden { get; init; }

    // who = the account (null = the first one); auth = false: a pre-authorised address (upload, download, monitor), asked without the token;
    // token: one that belongs to no account of Twin yet. stoppable: for contents only; a change on the server that is under way is waited for.
    public HttpResponseMessage Send(HttpMethod method, string url, string? who, Func<HttpContent?>? body = null, bool stoppable = false, bool auth = true, string? token = null)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new OnlineException("Refusing a non-HTTPS address");
        if (auth && !url.StartsWith(tokenHost, StringComparison.OrdinalIgnoreCase)) throw new OnlineException("Refusing to send the sign-in token to " + new Uri(url).Host);
        bool force = false, refreshed = false;
        for (int attempt = 0; ; attempt++)
        {
            if (stoppable) CheckStop();
            using var req = new HttpRequestMessage(method, url) { Content = body?.Invoke() };
            if (auth) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? Token(who, force));
            HttpResponseMessage r;
            try { r = Await(ct => Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct), stoppable, req.Content == null ? Reply : null); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { throw new OnlineException("No connection to " + service, offline: true); }
            if (r.StatusCode == System.Net.HttpStatusCode.Unauthorized && auth && token == null && !refreshed) { refreshed = force = true; r.Dispose(); continue; }
            bool busy = (int)r.StatusCode is 429 or 500 or 502 or 503 or 504;
            if (r.StatusCode == System.Net.HttpStatusCode.Forbidden && Forbidden != null)
            {
                var text = Text(r);
                try { busy = Forbidden(text, who); } catch { r.Dispose(); throw; }
                r.Content = new StringContent(text, Encoding.UTF8, "application/json");      // (read once: Check reads it again)
            }
            if (busy && attempt < 4)
            {
                var wait = r.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2 << attempt);
                r.Dispose(); Pause(wait > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : wait, stoppable); continue;
            }
            return r;
        }
    }

    private string Token(string? who, bool force) => tokenOf(who, force);      // who = the account; force = its last token was refused

    public void Check(HttpResponseMessage r)
    {
        if (r.IsSuccessStatusCode) return;
        string msg = "";
        try
        {
            using var d = JsonDocument.Parse(Text(r));
            if (d.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object && e.TryGetProperty("message", out var m)) msg = m.GetString() ?? "";
        }
        catch { }
        var ex = new OnlineException(r.StatusCode switch
        {
            System.Net.HttpStatusCode.NotFound => $"Not found on {service}" + (msg.Length > 0 ? ": " + msg : ""),
            System.Net.HttpStatusCode.Conflict => $"Already exists on {service}",
            System.Net.HttpStatusCode.Forbidden => $"{service} denied access" + (msg.Length > 0 ? ": " + msg : ""),
            _ => msg.Length > 0 ? msg : $"{service} error {(int)r.StatusCode} {r.ReasonPhrase}".TrimEnd(),
        });
        ex.Data["status"] = (int)r.StatusCode;
        throw ex;
    }

    public JsonElement Json(HttpMethod method, string url, string? who, object? body = null, string? token = null)
    {
        using var r = Send(method, url, who, body == null ? null : () => new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"), token: token);
        Check(r);
        var s = Text(r);
        if (s.Length == 0) return default;
        using var d = JsonDocument.Parse(s);
        return d.RootElement.Clone();
    }

    // The contents at `url` as they arrive. A redirect leads to a pre-authorised address (asked without the token). A connection that goes silent
    // (`Silence`) or ends early is an error, never a shorter file. Length is known where the server says it.
    public Stream Open(string url, string? who)
    {
        var r = Send(HttpMethod.Get, url, who, stoppable: true);
        try
        {
            if ((int)r.StatusCode is 301 or 302 or 303 or 307 or 308 && r.Headers.Location?.ToString() is { } loc) { r.Dispose(); r = Send(HttpMethod.Get, loc, null, stoppable: true, auth: false); }
            Check(r);
            return new Contents(r, service);
        }
        catch { r.Dispose(); throw; }
    }

    private sealed class Contents(HttpResponseMessage response, string service) : Stream
    {
        private readonly Stream _from = response.Content.ReadAsStream();
        private readonly long? _total = response.Content.Headers.ContentLength;
        private long _done;
        public long Total => _total ?? 0;      // 0 = the server does not say

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (count == 0) return 0;
            int n = Await(ct => _from.ReadAsync(buffer.AsMemory(offset, count), ct).AsTask(), true, Silence);
            _done += n;
            if (n == 0 && _total is > 0 && _done != _total) throw new OnlineException($"The connection to {service} was lost", offline: true);
            return n;
        }

        public override long Length => _total ?? throw new NotSupportedException();
        public override long Position { get => _done; set => throw new NotSupportedException(); }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) response.Dispose(); base.Dispose(disposing); }
    }

    // Contents (`Open`, or what a client made of them) into the file `target`. Nothing is left behind by a download that was stopped, went silent or ended early.
    public static void Save(Stream from, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var part = Transfer.Part(target);
        try
        {
            using (var fs = File.Create(part))
            {
                long total = from is Contents c ? c.Total : from.Length;
                var buf = new byte[1 << 17]; long done = 0;
                for (int n; (n = from.Read(buf, 0, buf.Length)) > 0;) { fs.Write(buf, 0, n); done += n; Work?.Report(done, total); CheckStop(); }
            }
            File.Move(part, target, true);
        }
        catch { try { File.Delete(part); } catch { } throw; }
    }

    // A downloaded file gets the time of the original, and the "from the internet" mark when it comes from somebody else, like a browser download.
    public static void Finish(string target, DateTime time, bool mark)
    {
        if (time != default) try { File.SetLastWriteTime(target, time); } catch { }
        if (mark) try { File.WriteAllText(target + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"); } catch { }
    }

    // A local file of `len` bytes to the pre-authorised address of an upload session (no token), in pieces of `chunk` bytes.
    public void UploadPieces(string up, string local, long len, int chunk)
    {
        using var fs = File.OpenRead(local);
        var buf = new byte[chunk];
        long pos = 0;
        while (pos < len)
        {
            Work?.Report(pos, len);
            int n = 0;
            while (n < buf.Length && pos + n < len) { int k = fs.Read(buf, n, (int)Math.Min(buf.Length - n, len - pos - n)); if (k <= 0) break; n += k; }
            if (n == 0) throw new OnlineException("The file became shorter while it was sent: " + Path.GetFileName(local));
            long from = pos;
            using var r = Send(HttpMethod.Put, up, null, () =>
            {
                var c = new ByteArrayContent(buf, 0, n);
                c.Headers.ContentRange = new ContentRangeHeaderValue(from, from + n - 1, len);
                return c;
            }, stoppable: true, auth: false);
            if ((int)r.StatusCode is not (200 or 201 or 202 or 308)) Check(r);      // 202 (OneDrive) and 308 (Google): more is wanted
            pos += n;
        }
    }
}

// What is the same for both cloud clients above single requests: trees going up and down, folders made on the way, copies next to the original,
// temporary copies to open, a link tried with every account. Each client gives the few things only it knows (`IClient`).
internal static class OnlineTree
{
    internal interface IClient
    {
        List<Entry> Read(string dir, Regex? filter);
        void CreateFolder(string parent, string name);                          // refused with status 409 when the name is taken
        Stream OpenRead(string path);                                           // the contents of a file: the one way to them (download, open, drag)
        DateTime TimeOf(string path);                                           // its last change, asked where the caller has none; default = unknown
        bool Marked(string path);                                               // somebody else's: a copy on disk carries the "from the internet" mark
        void UploadFile(string local, string dest);                             // creates the file or replaces the contents of the one that is there
        void Copy(OnlineItem item, string destDir, string name, bool move);     // on the server (or through a temporary copy where it cannot)
        void Delete(string path);
    }

    public static Transfer.ICloud Steps(IClient c) => new Cloud(c);

    private sealed class Cloud(IClient c) : Transfer.ICloud
    {
        public List<Entry> List(string dir) => c.Read(dir, null);
        public void Download(OnlineItem item, string localDir, string name) => DownloadTree(c, item.Path, item.IsDir, item.Time, localDir, name);
        public void Upload(string local, string dir, string name) => UploadTree(c, local, dir, name);
        public void Copy(OnlineItem item, string dir, string name, bool move) => c.Copy(item, dir, name, move);
        public void Delete(string path) => c.Delete(path);
    }

    // The folders below `parent` (made when missing, an existing one is used); returns the path of the last one.
    public static string EnsureFolders(IClient c, string parent, IEnumerable<string> names)
    {
        foreach (var n in names) { EnsureFolder(c, parent, n); parent = OnlinePath.Join(parent, n); }
        return parent;
    }

    private static void EnsureFolder(IClient c, string parent, string name)
    {
        try { c.CreateFolder(parent, name); }
        catch (OnlineException ex) when (ex.Data["status"] is 409) { }      // already there: merge into it
    }

    public static void DownloadTree(IClient c, string src, bool isDir, DateTime time, string destDir, string name)
    {
        var target = Path.Combine(destDir, SafeName(name));
        if (isDir)
        {
            Directory.CreateDirectory(target);
            Transfer.Each(c.Read(src, null), e => e.Name, e => DownloadTree(c, OnlinePath.Join(src, e.Name), e.IsDir, e.Time, target, e.Name));
        }
        else DownloadFile(c, src, target, time);
    }

    // a file of the service into a file on disk; default time = the item's own
    private static void DownloadFile(IClient c, string path, string target, DateTime time)
    {
        using (var from = c.OpenRead(path)) OnlineHttp.Save(from, target);
        OnlineHttp.Finish(target, time != default ? time : c.TimeOf(path), c.Marked(path));
    }

    // a local file or folder (with everything below) into a folder of the service; links are not followed
    public static void UploadTree(IClient c, string local, string destDir, string name)
    {
        if (Directory.Exists(local))
        {
            if (new DirectoryInfo(local).LinkTarget != null) return;
            EnsureFolder(c, destDir, name);
            var sub = OnlinePath.Join(destDir, name);
            Transfer.Each(Directory.EnumerateFileSystemEntries(local), f => Path.GetFileName(f), f => UploadTree(c, f, sub, Path.GetFileName(f)));
        }
        else c.UploadFile(local, OnlinePath.Join(destDir, name));
    }

    // A copy next to the original, like the file system: "name - Copy.ext", then "name - Copy (2).ext" (on the server). Returns the new name.
    public static string Duplicate(IClient c, OnlineItem it)
    {
        var dir = OnlinePath.Parent(it.Path); var leaf = OnlinePath.Leaf(it.Path);
        var have = c.Read(dir, null).Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int dot = it.IsDir ? -1 : leaf.LastIndexOf('.');
        string stem = dot > 0 ? leaf[..dot] : leaf, ext = dot > 0 ? leaf[dot..] : "";
        var name = FileCommands.CopyName(stem, ext, have.Contains);
        c.Copy(it, dir, name, false);
        return name;
    }

    // a file opened with its program (Enter): a temporary local copy; time = its last change, a changed file is another copy
    public static string CopyToOpen(IClient c, string path, DateTime time) =>
        TempCopies.Default.ToOpen($"{path}|{time.Ticks}", SafeName(OnlinePath.Leaf(path)), target => DownloadFile(c, path, target, default));

    // What a link leads to, opened by the first account it is shared with: `first` is asked first, then the others (or `first` alone when nobody is signed in).
    public static T FirstThatOpens<T>(List<string?> signedIn, string? first, Func<string?, T> open)
    {
        OnlineException? refused = null;
        var all = signedIn.ToList(); if (all.Remove(first) || all.Count == 0) all.Insert(0, first);
        foreach (var who in all)
            try { return open(who); }
            catch (OnlineException ex) when (ex.Data["status"] is 401 or 403 or 404) { refused ??= ex; }
        throw refused!;
    }
}
