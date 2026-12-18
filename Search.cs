using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Text.RegularExpressions;

namespace Twin;

// What to look for and where. Root = a folder, an onedrive: folder, or "" (This PC = all fixed drives).
//   Plain:   words separated by spaces must all be in the name; a word with * or ? is a pattern; ";" separates alternatives ("*.cs;*.txt").
//   Exact:   the whole name must match - a regular expression when it uses regex characters (^ $ + ( ) { } | [ ] \), else a * ? pattern.
//   Content: files that contain the text (with Exact: that have a line matching the pattern).
internal sealed record SearchQuery(string Root, string Text, bool Sub = true, bool Content = false, bool Exact = false)
{
    // "" and ";" find nothing; on all drives a single letter would match nearly everything
    public bool CanRun => Alternatives.Length > 0 && Text.Trim().Length >= (Root.Length == 0 ? 2 : 1);
    public string[] Alternatives => (Content || Exact ? new[] { Text.Trim() } : Text.Split(';', StringSplitOptions.TrimEntries)).Where(a => a.Length > 0).ToArray();
    public string PathOf(Entry hit) => Path.Combine(Root, hit.Folder ?? "", hit.Name) is var p && (OnlinePath.Is(Root) || ZipPath.Split(Root) != null) ? p : Native.Exact(p);
    public string Title => $"Search \"{Text}\" in {(Root.Length == 0 ? "This PC" : Root)}";
}

// One search, running on a pool thread from Start until everything was taken or Stop. The owner takes the hits whenever it likes (Take), sorts
// them (Compare) and drops the ones that disappeared (DropGone). It needs no window: the panel only shows what is found.
internal sealed class Search
{
    public const int MaxHits = 20000;
    // Comparing typed text with names: not by the user's language, where "ch" can be one letter (Czech) and "c" would not find "Chrome". Only the order is.
    public const StringComparison Same = StringComparison.InvariantCultureIgnoreCase;

    // OneDrive's own search: the hits for `text` anywhere below `root` (Entry.Folder = relative to it)
    public delegate IEnumerable<Entry> OnlineHits(string root, string text);

    private readonly ConcurrentQueue<Entry> _queue = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<string, bool> _match;
    private readonly string[] _first;      // the words a good hit starts with
    private volatile bool _done;
    private volatile int _skipped;
    private volatile string? _error;
    private int _found;

    public SearchQuery Query { get; }
    public bool Running { get; private set; } = true;      // false once Take has handed over everything
    public string? Error => _error;                        // it ended early: folder not readable, signed out, offline
    public bool BadPattern { get; }                        // Exact: not a valid regular expression
    public int Skipped => _skipped;                        // Content: online-only files, which are never read (that would download them)

    private Search(SearchQuery q)
    {
        if (OnlinePath.Is(q.Root)) q = q with { Exact = false };      // OneDrive's search knows no patterns
        Query = q;
        _old = new(() => System.Text.Encoding.GetEncoding("utf-8", System.Text.EncoderFallback.ReplacementFallback, new Ansi(PageFor(q.Text))));
        _match = Matcher(q, out bool bad); BadPattern = bad;
        _first = q.Content || q.Exact ? new[] { "" } : q.Alternatives.Select(a => a.Split(' ')[0]).ToArray();
    }

    public static Search Start(SearchQuery query, bool showHidden, OnlineHits? online = null)
    {
        var s = new Search(query);
        Task.Run(() =>
        {
            try
            {
                if (!s.Query.CanRun || s.BadPattern) return;
                if (OnlinePath.Is(s.Query.Root)) s.AskOneDrive(online ?? ((r, q) => OnlineServices.Of(r).Search(r, q)));
                else if (ZipPath.Split(s.Query.Root) is { } zip) s.CrawlZip(zip.Zip, zip.Inner);
                else if (s.Query.Root.Length > 0) s.Crawl(s.Query.Root, showHidden);
                else foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
                {
                    try { s.Crawl(d.Name, showHidden); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }      // the other drives still count
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { s._error = ex.Message; }
            finally { s._done = true; }
        });
        return s;
    }

    public void Stop() => _stop.Cancel();

    // Moves what was found since the last call to the end of `into`, at most 2000 at once (the list must stay usable meanwhile).
    public void Take(List<Entry> into)
    {
        bool last = _done;      // read first: what was queued before it became true is taken below
        for (int n = 0; n < 2000; n++)
        {
            if (!_queue.TryDequeue(out var e)) { if (last) Running = false; return; }
            into.Add(e);
        }
    }

    // Best first: names that start with the first word, then shorter names, then alphabetical. Contents: by folder.
    public int Compare(Entry a, Entry b)
    {
        var cmp = StringComparer.CurrentCultureIgnoreCase;
        if (Query.Content) { int c = cmp.Compare(a.Folder, b.Folder); return c != 0 ? c : cmp.Compare(a.Name, b.Name); }
        int Rank(Entry x) => _first.Any(w => x.Name.StartsWith(w, Same)) ? 0 : 1;
        int r = Rank(a).CompareTo(Rank(b));
        if (r == 0) r = a.Stem.Length.CompareTo(b.Stem.Length);
        if (r == 0) r = cmp.Compare(a.Name, b.Name);
        return r != 0 ? r : cmp.Compare(a.Folder, b.Folder);
    }

    // Which of these are not on the disk any more (slow on a network: pool thread). None when the place itself does not answer: it may come back.
    public HashSet<Entry> Gone(IReadOnlyList<Entry> hits)
    {
        if (ZipPath.Split(Query.Root) is { } z)      // (an archive that is gone does not answer: nothing is dropped)
        {
            var inner = hits.ToDictionary(x => x, x => string.Join('/', new[] { z.Inner, x.Folder?.Replace('\\', '/') ?? "", x.Name }.Where(p => p.Length > 0)));
            var left = ZipOps.Still(z.Zip, hits.Select(x => (inner[x], x.IsDir)).ToList());
            return hits.Where(x => !left.Contains((inner[x], x.IsDir))).ToHashSet();
        }
        if (Query.Root.Length > 0 && !Directory.Exists(Query.Root)) return new();
        return hits.Where(x => !(x.IsDir ? Directory.Exists(Query.PathOf(x)) : File.Exists(Query.PathOf(x)))).ToHashSet();
    }

    // After file operations: hits on a local disk are looked up there; OneDrive is not asked again, so `removed` says what Twin deleted or moved away.
    public void DropGone(List<Entry> hits, IReadOnlyCollection<string>? removed = null)
    {
        if (!OnlinePath.Is(Query.Root)) { var gone = Gone(hits); hits.RemoveAll(gone.Contains); return; }
        if (removed == null || removed.Count == 0) return;
        hits.RemoveAll(x => Query.PathOf(x) is var p && removed.Any(r => p.Equals(r, StringComparison.OrdinalIgnoreCase) || p.StartsWith(r.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)));
    }

    // ---- finding -----------------------------------------------------------------------------------------------------
    // False when the limit is reached.
    private bool Found(Entry e)
    {
        _stop.Token.ThrowIfCancellationRequested();
        _queue.Enqueue(e);
        return ++_found < MaxHits;
    }

    private void AskOneDrive(OnlineHits ask)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var alt in Query.Alternatives)
        {
            var text = alt.Replace('*', ' ').Replace('?', ' ').Trim();      // it finds whole words and word starts; wildcards are applied to its answer
            if (text.Length == 0) continue;
            foreach (var e in ask(Query.Root, text))
            {
                _stop.Token.ThrowIfCancellationRequested();
                if (Query.Content ? e.IsDir : !_match(e.Name)) continue;      // it also finds names by their content
                if (!Query.Sub && e.Folder is { Length: > 0 }) continue;
                if (seen.Add(Query.PathOf(e)) && !Found(e)) return;
            }
        }
    }

    private void Crawl(string root, bool showHidden)
    {
        int skip = Query.Root.Length == 0 ? 0 : root.TrimEnd('\\').Length;      // on all drives the folder is shown in full
        var opt = new EnumerationOptions
        {
            RecurseSubdirectories = Query.Sub, IgnoreInaccessible = true, ReturnSpecialDirectories = false,
            AttributesToSkip = showHidden ? 0 : FileAttributes.Hidden | FileAttributes.System,
        };
        var en = new FileSystemEnumerable<Entry>(root, (ref FileSystemEntry fe) =>
        {
            var e = PaneLocation.Make(ref fe);
            e.Folder = skip == 0 ? fe.Directory.ToString() : fe.Directory.Length > skip ? fe.Directory[skip..].TrimStart('\\').ToString() : "";
            return e;
        }, opt)
        {
            ShouldIncludePredicate = (ref FileSystemEntry fe) =>
            {
                _stop.Token.ThrowIfCancellationRequested();      // here, not only on a hit: a stopped search must not go on through the whole drive
                if (!Query.Content) return _match(fe.FileName.ToString());
                if (fe.IsDirectory) return false;
                if ((fe.Attributes & (FileAttributes)(0x400000 | 0x40000)) != 0) { _skipped++; return false; }      // recall on data access / on open = online-only
                return Contains(fe.ToFullPath());
            },
            // symlinks / junctions are not followed (AppData loops); cloud placeholders are not links
            ShouldRecursePredicate = FolderSize.Enters,
        };
        foreach (var e in en) if (!Found(e)) return;
    }

    // Files of an archive: names and, for a text, the contents of every file (each is unpacked in memory, so large ones are skipped).
    private void CrawlZip(string zip, string inner)
    {
        const long MaxUnpacked = 64L * 1024 * 1024;
        ZipOps.Walk(zip, inner, Query.Sub, (e, open) =>
        {
            _stop.Token.ThrowIfCancellationRequested();
            bool hit = Query.Content ? open != null && e.Size > 0 && e.Size <= MaxUnpacked && ContainsIn(open, e.Size) : _match(e.Name);
            return !hit || Found(e);
        });
    }

    private bool ContainsIn(Func<Stream> open, long size)
    {
        try
        {
            using var ms = new MemoryStream((int)size);
            using (var s = open()) s.CopyTo(ms);
            ms.Position = 0;
            return ContainsIn(ms);
        }
        catch (OperationCanceledException) { throw; }
        catch { return false; }
    }

    private bool Contains(string path)
    {
        _stop.Token.ThrowIfCancellationRequested();
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
            return ContainsIn(fs);
        }
        catch (OperationCanceledException) { throw; }
        catch { return false; }
    }

    private bool ContainsIn(Stream fs)
    {
        var ct = _stop.Token; var needle = Query.Text.Trim();
        ct.ThrowIfCancellationRequested();
        try
        {
            if (fs.Length == 0 || fs.Length > 256L * 1024 * 1024) return false;
            using var sr = new StreamReader(fs, TextOf(fs, needle), true, 64 * 1024);
            if (Query.Exact)      // a whole line must match the pattern
            {
                while (sr.ReadLine() is { } line) { if (_match(line)) return true; ct.ThrowIfCancellationRequested(); }
                return false;
            }
            const int Block = 65536;
            var buf = new char[Block + needle.Length];
            int keep = 0;      // the end of the previous block: the text may lie across two
            while (true)
            {
                int n = sr.Read(buf, keep, Block);
                if (n <= 0) return false;
                int len = keep + n;
                if (new ReadOnlySpan<char>(buf, 0, len).IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                keep = Math.Min(needle.Length - 1, len);
                Array.Copy(buf, len - keep, buf, 0, keep);
                ct.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { return false; }
    }

    // How a file without a mark at its start is read: UTF-8, what is not valid there by the code page of Windows; UTF-16 shows by its many zeros.
    private System.Text.Encoding TextOf(Stream fs, string needle)
    {
        var head = new byte[4096]; int n = fs.ReadAtLeast(head, head.Length, false); fs.Position = 0;
        int low = 0, high = 0; for (int i = 0; i + 1 < n; i += 2) { if (head[i] == 0) high++; if (head[i + 1] == 0) low++; }
        if (low > n / 5 && high < n / 50) return System.Text.Encoding.Unicode;
        if (high > n / 5 && low < n / 50) return System.Text.Encoding.BigEndianUnicode;
        return needle.All(char.IsAscii) ? System.Text.Encoding.UTF8 : _old.Value;      // (the fallback is slow in programs and pictures)
    }
    private readonly Lazy<System.Text.Encoding> _old;

    // The code page of Windows, or, when the text cannot be written in it (Czech on an English Windows), the first one in which it can.
    internal static int PageFor(string needle)
    {
        int own = GetACP();
        foreach (int page in new[] { own, 1250, 1252, 1251, 1253, 1254, 1257 })
            if (page != 65001 && System.Text.CodePagesEncodingProvider.Instance.GetEncoding(page) is { } e && e.GetString(e.GetBytes(needle)) == needle) return page;
        return own;
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern int GetACP();

    internal sealed class Ansi(int page) : System.Text.DecoderFallback
    {
        private readonly System.Text.Encoding _old = (page == 65001 ? null : System.Text.CodePagesEncodingProvider.Instance.GetEncoding(page)) ?? System.Text.Encoding.Latin1;
        public override int MaxCharCount => 4;
        public override System.Text.DecoderFallbackBuffer CreateFallbackBuffer() => new Buffer(_old);
        private sealed class Buffer(System.Text.Encoding old) : System.Text.DecoderFallbackBuffer
        {
            private string _s = ""; private int _i;
            public override bool Fallback(byte[] unknown, int index) { _s = old.GetString(unknown); _i = 0; return _s.Length > 0; }
            public override char GetNextChar() => _i < _s.Length ? _s[_i++] : '\0';
            public override bool MovePrevious() { if (_i == 0) return false; _i--; return true; }
            public override int Remaining => _s.Length - _i;
            public override void Reset() { _s = ""; _i = 0; }
        }
    }

    // ---- matching ----------------------------------------------------------------------------------------------------
    private const RegexOptions Rx = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline;
    private static string Wild(string w) => Regex.Escape(w).Replace("\\*", ".*").Replace("\\?", ".");

    private static Func<string, bool> Matcher(SearchQuery q, out bool bad)
    {
        bad = false;
        if (q.Exact)
        {
            var t = q.Text.Trim();
            try
            {
                var rx = new Regex("^(?:" + (t.IndexOfAny("^$+(){}|[]\\".ToCharArray()) >= 0 ? t : Wild(t)) + ")$", Rx, TimeSpan.FromMilliseconds(200));
                return n => { try { return rx.IsMatch(n); } catch (RegexMatchTimeoutException) { return false; } };
            }
            catch (ArgumentException) { bad = true; return _ => false; }
        }
        var alternatives = q.Alternatives.Select(a => a.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Word).ToArray()).ToArray();
        return n => alternatives.Any(words => words.All(w => w(n)));
    }

    private static Func<string, bool> Word(string w)
    {
        if (w.IndexOfAny(new[] { '*', '?' }) < 0) return n => n.Contains(w, Same);
        var rx = new Regex("^" + Wild(w) + "$", Rx);
        return rx.IsMatch;
    }
}
