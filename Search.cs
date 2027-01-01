using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Text.RegularExpressions;

namespace Twin;

// What to look for and where. Root = a folder, an onedrive: folder, or "" (This PC = all fixed drives).
//   Names:    words separated by spaces must all be in the name; a word with * or ? covers the whole name; ";" separates alternatives ("*.cs;*.txt").
//             Text that reads as a regular expression (SearchPattern) also finds what the expression matches.
//   Content:  files that contain the text, or have a line that matches it as wildcards / regular expression.
//   Names:    (with Content) also the files whose name a name search would find; they come first.
internal sealed record SearchQuery(string Root, string Text, bool Sub = true, bool Content = false, bool Names = false)
{
    // Not looked for but known: the files a transfer brought, somewhere below Root. Back / Forward and Ctrl+R show those that are still there.
    public Brought? Brought { get; init; }
    public bool OwnTiles => Duplicates || Brought is { OnlyMedia: true } && ZipPath.Split(Root) == null;      // shown as tiles without being asked (an archive has none)
    // "duplicates:" (Duplicates.Query): files with the same contents instead of a text. The contents option looks for the word itself.
    public bool Duplicates => (!Content || Names) && Twin.Duplicates.Is(Text);
    // "" and ";" find nothing; on all drives a single letter would match nearly everything
    public bool CanRun => Alternatives.Length > 0 && Text.Trim().Length >= (Root.Length == 0 ? 2 : 1);
    public string[] Alternatives => (Content ? new[] { Text.Trim() } : Text.Split(';', StringSplitOptions.TrimEntries)).Where(a => a.Length > 0).ToArray();
    public string Title => Brought != null ? $"{Brought.Word} to {Root}" : Duplicates ? $"{Twin.Duplicates.Label} in {Root}" : $"Search \"{Text}\" in {(Root.Length == 0 ? "This PC" : Root)}";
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
    // one folder of an online drive, for what that search cannot answer (wildcards, regular expressions)
    public delegate List<Entry> OnlineList(string dir);
    private const int ReadsAtOnce = 4;

    private readonly ConcurrentQueue<Entry> _queue = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<string, bool> _match;
    private readonly Regex? _line;      // Content: what a line may match besides containing the text
    private readonly string[] _first;      // the words a good hit starts with
    private volatile bool _done;
    private volatile int _skipped;
    private volatile string? _error;
    private int _found;
    private bool _device => OnlinePath.IsDevice(Query.Root);      // has no search of its own and answers one question at a time
    private bool _all;      // no limit of hits, and an online drive is read folder by folder: its own search may not tell everything

    public SearchQuery Query { get; }
    private readonly Lazy<PaneLocation> _root;             // (looks at the disk: asked on the search's threads)
    public string PathOf(Entry hit) => _root.Value.PathOf(hit);
    public bool Running { get; private set; } = true;      // false once Take has handed over everything
    public string? Error => _error;                        // it ended early: folder not readable, signed out, offline
    public bool BadPattern { get; }                        // reads as a regular expression but is none: only its letters are searched for
    public int Skipped => _skipped;                        // Content, duplicates: online-only files, which are never read (that would download them)
    public int Unread => _finder?.Unread ?? 0;             // duplicates: files that could not be read
    public string Progress => _finder?.Progress ?? "";     // duplicates: how far the comparing is
    private readonly DuplicateFinder? _finder;

    private Search(SearchQuery q)
    {
        Query = q;
        _root = new(() => PaneLocation.Of(q.Root));
        _old = new(() => System.Text.Encoding.GetEncoding("utf-8", System.Text.EncoderFallback.ReplacementFallback, new Ansi(PageFor(q.Text))));
        var t = q.Text.Trim();
        if (q.Duplicates) { _finder = new(PathOf, _stop.Token); q = q with { Text = t = Duplicates.Names(t) }; }      // (from here on: the names they are looked for among)
        var regex = Expression(t, out bool bad); BadPattern = bad;
        var names = q.Content && q.Names ? q with { Content = false } : q;      // (";" separates alternatives in names only)
        _match = _finder != null && t.Length == 0 ? _ => true : Matcher(names, regex);
        _line = q.Content ? LinePattern(t) : null;
        _first = names.Content ? new[] { "" } : names.Alternatives.Select(a => a.Split(' ')[0]).ToArray();
    }

    // Every file the query finds, however many (the files of an F5 / F6 with a filter): blocking, no folders among them. Throws when the place cannot be read, or when stopped.
    public static List<(Entry File, string Path)> Files(SearchQuery query, bool showHidden, CancellationToken stop, OnlineList? list = null)
    {
        if (!query.CanRun || query.Duplicates) return new();
        var s = new Search(query) { _all = true };
        using var _ = stop.Register(s.Stop);
        s.Work(showHidden, null, list);
        stop.ThrowIfCancellationRequested();
        if (s.Error != null) throw new IOException(s.Error);
        return s._queue.Where(e => !e.IsDir).Select(e => (e, s.PathOf(e))).ToList();
    }

    public static Search Start(SearchQuery query, bool showHidden, OnlineHits? online = null, OnlineList? list = null)
    {
        var s = new Search(query);
        Task.Run(() => s.Work(showHidden, online, list));
        return s;
    }

    private void Work(bool showHidden, OnlineHits? online, OnlineList? list)
    {
        try
        {
            if (!Query.CanRun) return;
            if (Query.Brought is { } brought) LookUp(brought, list ?? (d => OnlineServices.Of(d).Read(d, null)));
            else if (_finder != null) CompareFiles(showHidden);
            else if (OnlinePath.Is(Query.Root))
            {
                if (_device && (!Query.Content || Query.Names) || !Query.Content && (_all || SearchPattern.Is(Query.Text))) WalkOnline(list ?? (d => OnlineServices.Of(d).Read(d, null)));
                else
                {
                    AskOneDrive(online ?? ((r, q) => OnlineServices.Of(r).Search(r, q)));
                    if (Query.Names && SearchPattern.Is(Query.Text) && _found < MaxHits) WalkOnline(list ?? (d => OnlineServices.Of(d).Read(d, null)));      // (it knows no patterns: the names are looked through)
                }
            }
            else if (ZipPath.Split(Query.Root) is { } zip) CrawlZip(zip.Zip, zip.Inner);
            else if (Query.Root.Length > 0) Crawl(Query.Root, showHidden);
            else foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            {
                try { Crawl(d.Name, showHidden); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }      // the other drives still count
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _error = ex.Message; }
        finally { _done = true; }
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

    // With Names: a file found by its name (asked again and again while sorting).
    private bool Named(Entry e) => Query.Names && !e.IsDir && _named.GetOrAdd(e.Name, _match);
    private readonly ConcurrentDictionary<string, bool> _named = new();

    // Pictures a transfer brought: as they were taken; other files of one by name. Else the best first: names that start with the first word, then shorter names, then alphabetical. Contents: by folder, after those found by name.
    public int Compare(Entry a, Entry b)
    {
        var cmp = StringComparer.CurrentCultureIgnoreCase;
        if (Query.Brought is { } brought)
        {
            int t = brought.OnlyMedia ? a.Time.CompareTo(b.Time) : 0; if (t == 0) t = cmp.Compare(a.Name, b.Name);
            return t != 0 ? t : cmp.Compare(a.Folder, b.Folder);
        }
        bool named = Named(a);
        if (named != Named(b)) return named ? -1 : 1;
        if (Query.Content && !named)
        {
            int c = cmp.Compare(a.Folder, b.Folder); return c != 0 ? c : cmp.Compare(a.Name, b.Name);
        }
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
            var inner = hits.ToDictionary(x => x, x => z.EntryOf(x));
            var left = ZipOps.Still(z.Zip, hits.Select(x => (inner[x], x.IsDir)).ToList());
            return hits.Where(x => !left.Contains((inner[x], x.IsDir))).ToHashSet();
        }
        if (Query.Root.Length > 0 && !Directory.Exists(Query.Root)) return new();
        return hits.Where(x => !(x.IsDir ? Directory.Exists(PathOf(x)) : File.Exists(PathOf(x)))).ToHashSet();
    }

    // After file operations: hits on a local disk are looked up there; OneDrive is not asked again, so `removed` says what Twin deleted or moved away.
    public void DropGone(List<Entry> hits, IReadOnlyCollection<string>? removed = null)
    {
        if (!OnlinePath.Is(Query.Root)) { var gone = Gone(hits); hits.RemoveAll(gone.Contains); return; }
        if (removed == null || removed.Count == 0) return;
        hits.RemoveAll(x => PathOf(x) is var p && removed.Any(r => p.Equals(r, StringComparison.OrdinalIgnoreCase) || p.StartsWith(r.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)));
    }

    // ---- finding -----------------------------------------------------------------------------------------------------
    // False when the limit is reached.
    private bool Found(Entry e)
    {
        _stop.Token.ThrowIfCancellationRequested();
        _queue.Enqueue(e);
        return ++_found < MaxHits || _all;
    }

    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);      // online: found already
    private void AskOneDrive(OnlineHits ask)
    {
        foreach (var alt in Query.Alternatives)
        {
            var text = alt.Replace('*', ' ').Replace('?', ' ').Trim();      // it finds whole words and word starts; wildcards are applied to its answer
            if (text.Length == 0) continue;
            foreach (var e in ask(Query.Root, text))
            {
                _stop.Token.ThrowIfCancellationRequested();
                if (Query.Content ? e.IsDir : !_match(e.Name)) continue;      // it also finds names by their content
                if (!Query.Sub && e.Folder is { Length: > 0 }) continue;
                if (_seen.Add(PathOf(e)) && !Found(e)) return;
            }
        }
    }

    // Folder by folder, a few at once. A shortcut to a folder is not followed (like a junction on disk); a folder that is not ours to see is left out.
    private void WalkOnline(OnlineList list)
    {
        var waiting = new Queue<string>(); var reading = new List<(Task<List<Entry>> Read, string Folder)>();
        waiting.Enqueue("");
        while (waiting.Count > 0 || reading.Count > 0)
        {
            _stop.Token.ThrowIfCancellationRequested();
            while (reading.Count < (_device ? 1 : ReadsAtOnce) && waiting.TryDequeue(out var next))
            {
                var dir = next.Length == 0 ? Query.Root : OnlinePath.Join(Query.Root, next);
                reading.Add((Task.Run(() => list(dir)), next));
            }
            int i = Task.WaitAny(reading.Select(r => (Task)r.Read).ToArray(), _stop.Token);
            var (read, folder) = reading[i]; reading.RemoveAt(i);
            List<Entry> items;
            try { items = read.GetAwaiter().GetResult(); }
            catch (OnlineException ex) when (folder.Length > 0 && ex.Data["status"] is 403 or 404) { continue; }
            foreach (var e in items)
            {
                e.Folder = folder;
                if (Query.Sub && e.IsDir && !e.IsShortcut && (!_device || DeviceMedia.Enters(e))) waiting.Enqueue(Path.Combine(folder, e.Name));
                if (_match(e.Name) && !(Query.Content && e.IsDir) && _seen.Add(PathOf(e)) && !Found(e)) return;
            }
        }
    }

    // All files are compared, however many: the limit is one of hits that nobody would look through, and a group cut in two would be wrong.
    private void CompareFiles(bool showHidden)
    {
        if (_root.Value.Kind != LocationKind.Folder) throw new IOException(Duplicates.Refusal);
        _finder!.Find(Files(Query.Root, showHidden, (ref FileSystemEntry fe) =>
        {
            _stop.Token.ThrowIfCancellationRequested();
            if (fe.IsDirectory || fe.Length == 0 || !_match(fe.FileName.ToString())) return false;
            if (CloudRule.OnlineOnly(fe.Attributes) || CloudRule.SlowStorage(fe.Attributes)) { _skipped++; return false; }
            return true;
        }), group => { foreach (var e in group) _queue.Enqueue(e); });
    }

    // Folder by folder, hidden ones too; one that is gone has none of them.
    private void LookUp(Brought brought, OnlineList list)
    {
        var folders = brought.ByFolder(Query.Root);
        void Take(Entry e) { _stop.Token.ThrowIfCancellationRequested(); _queue.Enqueue(e); }
        if (ZipPath.Split(Query.Root) is { } zip)
        {
            ZipOps.Walk(zip.Zip, zip.Inner, true, (e, _) => { if (!e.IsDir && folders.TryGetValue(e.Folder ?? "", out var names) && names.Contains(e.Name)) Take(e); return true; });
            return;
        }
        bool online = OnlinePath.Is(Query.Root);
        foreach (var (folder, names) in folders)
        {
            _stop.Token.ThrowIfCancellationRequested();
            var dir = CopyPlan.FolderIn(Query.Root, folder, online);
            try
            {
                if (online) foreach (var e in list(dir).Where(e => !e.IsDir && names.Contains(e.Name))) { e.Folder = folder; Take(e); }
                else foreach (var e in Files(dir, true, (ref FileSystemEntry fe) => !fe.IsDirectory && names.Contains(fe.FileName.ToString()), sub: false)) Take(e);
            }
            catch (DirectoryNotFoundException) { }
            catch (OnlineException ex) when (folder.Length > 0 && ex.Data["status"] is 403 or 404) { }
        }
    }

    private void Crawl(string root, bool showHidden)
    {
        foreach (var e in Files(root, showHidden, (ref FileSystemEntry fe) =>
        {
            _stop.Token.ThrowIfCancellationRequested();      // here, not only on a hit: a stopped search must not go on through the whole drive
            if (!Query.Content) return _match(fe.FileName.ToString());
            if (fe.IsDirectory) return false;
            if (Query.Names && _match(fe.FileName.ToString())) return true;      // (not read then)
            if (CloudRule.OnlineOnly(fe.Attributes)) { _skipped++; return false; }
            return Contains(fe.ToFullPath());
        })) if (!Found(e)) return;
    }

    private FileSystemEnumerable<Entry> Files(string root, bool showHidden, FileSystemEnumerable<Entry>.FindPredicate include, bool? sub = null)
    {
        int skip = Query.Root.TrimEnd('\\').Length;      // on all drives the folder is shown in full
        var opt = new EnumerationOptions
        {
            RecurseSubdirectories = sub ?? Query.Sub, IgnoreInaccessible = true, ReturnSpecialDirectories = false,
            AttributesToSkip = showHidden ? 0 : FileAttributes.Hidden | FileAttributes.System,
        };
        return new FileSystemEnumerable<Entry>(root, (ref FileSystemEntry fe) =>
        {
            var e = PaneLocation.Make(ref fe);
            e.Folder = skip == 0 ? fe.Directory.ToString() : fe.Directory.Length > skip ? fe.Directory[skip..].TrimStart('\\').ToString() : "";
            return e;
        }, opt)
        {
            ShouldIncludePredicate = include,
            // symlinks / junctions are not followed (AppData loops); cloud placeholders are not links
            ShouldRecursePredicate = FolderSize.Enters,
        };
    }

    // Files of an archive: names and, for a text, the contents of every file (each is unpacked in memory, so large ones are skipped).
    private void CrawlZip(string zip, string inner)
    {
        const long MaxUnpacked = 64L * 1024 * 1024;
        ZipOps.Walk(zip, inner, Query.Sub, (e, open) =>
        {
            _stop.Token.ThrowIfCancellationRequested();
            bool hit = Query.Content ? !e.IsDir && Query.Names && _match(e.Name) || open != null && e.Size > 0 && e.Size <= MaxUnpacked && ContainsIn(open, e.Size) : _match(e.Name);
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
            if (_line != null)
            {
                while (sr.ReadLine() is { } line) { if (line.Contains(needle, StringComparison.OrdinalIgnoreCase) || Matches(_line, line)) return true; ct.ThrowIfCancellationRequested(); }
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
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(200);
    private static bool Matches(Regex rx, string text) { try { return rx.IsMatch(text); } catch (RegexMatchTimeoutException) { return false; } }

    private static Regex? Expression(string text, out bool bad)
    {
        bad = false;
        if (!SearchPattern.IsRegex(text)) return null;
        try { return new Regex(text, Rx, Patience); }
        catch (ArgumentException) { bad = true; return null; }
    }

    // Content: what a line may match besides containing the text (null: nothing). The text view marks the same.
    internal static Regex? LinePattern(string text) => Expression(text, out _) ?? (SearchPattern.HasWildcard(text) ? new Regex(SearchPattern.Wild(text), Rx, Patience) : null);

    private static Func<string, bool> Matcher(SearchQuery q, Regex? regex)
    {
        var alternatives = q.Alternatives.Select(a => a.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Word).ToArray()).ToArray();
        return n => alternatives.Any(words => words.All(w => w(n))) || regex != null && Matches(regex, n);
    }

    private static Func<string, bool> Word(string w)
    {
        if (w.IndexOfAny(new[] { '*', '?' }) < 0) return n => n.Contains(w, Same);
        var rx = new Regex("^" + SearchPattern.Wild(w) + "$", Rx);
        return rx.IsMatch;
    }
}
