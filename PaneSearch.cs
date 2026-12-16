using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Text.RegularExpressions;

namespace Twin;

// In-panel search (Ctrl+F, or text typed into the address bar that is not a path).
// Ctrl+F puts a search box in the address bar; every keystroke restarts a recursive name search below the current folder and the
// panel itself turns into the result list (name + dim relative folder). Because the results ARE the panel, everything works on them
// directly: Space marks, F5 / F6 / F8 / Share / Ctrl+C act on the found files. Enter opens the item (Ctrl+Enter = show it in its folder),
// Esc (or Backspace on an empty query) = back to the folder as it was.
internal sealed partial class PaneView
{
    private sealed class SearchState
    {
        public readonly ConcurrentQueue<Entry> Queue = new();
        public volatile bool Done;
        public volatile string? Error;      // online search failed (signed out, offline)
    }

    public bool SearchSub = true, SearchContent = false, SearchExact = false;       // options of the current search session (reset to these defaults when a search starts)
    public void SetSearchOptions(bool sub, bool content, bool exact) { SearchSub = sub; SearchContent = content; SearchExact = exact; _keepOptions = true; }      // diagnostics
    private readonly TextBox _sbox = new() { Visible = false, BorderStyle = BorderStyle.None };
    private bool _sContent;
    private bool _keepOptions;      // the next search starts with the options as they are (restoring a search from history)
    private readonly System.Windows.Forms.Timer _sDebounce = new() { Interval = 140 };
    private readonly System.Windows.Forms.Timer _sPump = new() { Interval = 80 };
    private CancellationTokenSource? _sCts;
    private SearchState? _sState;
    private bool _search;          // search box open
    private bool _sShowing;        // the list currently holds search results (not the folder listing)
    private bool _sBusy;
    private string _sRoot = "";
    private Func<string, bool>? _sMatch;
    private string _sFirst = "";
    private bool _sBad;           // exact mode: the pattern is not a valid regular expression
    private const int MaxHits = 20000;

    public bool Searching => _search;
    // Back / Forward history can hold "the search results": a marker entry that points at a saved snapshot of the search.
    private const char SearchMark = '\u0001';
    private sealed record SearchSnap(string Root, string Query, bool Sub, bool Content, bool Exact, string? Focus);
    private readonly Dictionary<string, SearchSnap> _snaps = new();
    private string? _backMark;         // history entry to push instead of the folder when a navigation leaves search results
    private string? _sFocusFull;       // after a restored search finishes, put the cursor on this item

    // Called before a navigation: when search results are showing, remember them and return the history marker for them.
    private string? SnapshotSearch()
    {
        if (!_search || !_sShowing || _sbox.Text.Trim().Length == 0) return null;
        var key = SearchMark + (_snaps.Count + 1).ToString();
        _snaps[key] = new SearchSnap(_sRoot, _sbox.Text.Trim(), SearchSub, SearchContent, SearchExact, Current is { IsUp: false } c ? PathOf(c) : null);
        return key;
    }

    private async void RestoreSearch(string key)
    {
        if (!_snaps.TryGetValue(key, out var s)) return;
        EndSearch(false);
        SearchSub = s.Sub; SearchContent = s.Content; SearchExact = s.Exact;
        _keepOptions = true;
        await LoadAsync(s.Root, null, false, false);
        BeginSearch(s.Query);
        _sFocusFull = s.Focus;
    }

    public string HistoryLabel(string p) => p.Length > 0 && p[0] == SearchMark && _snaps.TryGetValue(p, out var s) ? $"Search \"{s.Query}\" in {s.Root}" : p.Length == 0 ? "This PC" : p;

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

    private void InitSearch()
    {
        Controls.Add(_sbox);
        _sbox.TextChanged += (_, _) => { _sDebounce.Stop(); _sDebounce.Start(); };
        _sbox.KeyDown += SearchKey;
        _sbox.GotFocus += (_, _) => Invalidate();
        _sbox.LostFocus += (_, _) => { if (_search && !_sShowing && !_rAddr.Contains(PointToClient(Cursor.Position))) EndSearch(false); };      // nothing to show: close, like an address editor
        _sDebounce.Tick += (_, _) => { _sDebounce.Stop(); RunSearch(_sbox.Text); };
        _sPump.Tick += (_, _) => PumpSearch();
    }

    public void BeginSearch()
    {
        if (_path.Length == 0 && !_search || InZip) return;
        if (!_search)
        {
            _search = true; _sRoot = _path;
            _fromAddr = true;      // one box for both: text that is also a place (an alias, a sub-folder) navigates on Enter
            if (!_keepOptions) { SearchSub = true; SearchContent = false; SearchExact = false; }      // every search session starts with the defaults
            _keepOptions = false;
        }
        _sbox.Font = Ui.Font(13f * DeviceDpi / 96f);
        _sbox.BackColor = Theme.P.Field; _sbox.ForeColor = Theme.P.Text;
        _sbox.Visible = true;
        UpdateCue();
        PlaceSearchBox();
        _sbox.Focus(); _sbox.SelectAll();
        Invalidate();
    }

    // search started from the address bar: the typed text is the query, focus goes to the result list
    private bool _fromAddr;

    public void BeginSearch(string query)
    {
        BeginSearch();
        _sbox.Text = query; _sbox.SelectionStart = query.Length;
        _sDebounce.Stop(); RunSearch(query);
    }

    private void UpdateCue()
    {
        var leaf = OnlineDrive.Is(_sRoot) ? (OnlineDrive.Leaf(_sRoot) is { Length: > 0 } ol ? ol : "OneDrive Online") : System.IO.Path.GetFileName(_sRoot.TrimEnd('\\')); if (leaf.Length == 0) leaf = _sRoot;
        bool plain = !SearchContent && !SearchExact;
        string what = SearchContent ? (SearchExact ? "Exact lines in files of " : "Text in files of ") : SearchExact ? "Exact name in " : "Search in ";
        SendMessage(_sbox.Handle, 0x1501 /*EM_SETCUEBANNER*/, (IntPtr)1, what + leaf + (SearchSub ? "" : " (this folder only)") + (plain ? ", or enter a path" : ""));      // native placeholder: the box is opaque, a drawn hint hid behind it
    }

    // Path-looking text (a pasted path, ~, %ENV%, a link) is an address, not a name to search - unless the options say it is a pattern or a text.
    private bool IsPathText(string q) => !SearchContent && !SearchExact && (OnlineDrive.IsLink(q) || q.IndexOfAny(new[] { '\\', '/', ':' }) >= 0 || q == "~" || q.StartsWith("~\\") || q.StartsWith("~/") || q.StartsWith("%") && q.IndexOf('%', 1) > 0 || q == ".." || q == ".");      // (a leading dot alone is a search: ".pdf")

    // Enter in the box: an address goes there. True when it was handled.
    private bool GoFromBox()
    {
        var t = _sbox.Text.Trim().Trim('"');
        if (t.Length == 0) return false;
        if (OnlineDrive.IsLink(t)) { OnlineLinkEntered?.Invoke(this, t); return true; }
        bool pathy = IsPathText(t);
        if (!pathy && !(_fromAddr && !SearchContent && !SearchExact)) return false;
        if (Places.Resolve(t, _sRoot) is { } pr) { Navigate(pr.Dir, pr.Focus); return true; }
        if (pathy) { ShowMessage("Path not found: " + t); return true; }
        return false;
    }

    private void ToggleSearchOption(int i)
    {
        if (i == 0) SearchSub = !SearchSub; else if (i == 1) SearchContent = !SearchContent; else SearchExact = !SearchExact;
        OptionsChanged();
    }

    private void OptionsChanged()
    {
        UpdateCue();
        _sbox.Focus(); Invalidate();
        if (_sbox.Text.Trim().Length > 0) { _sDebounce.Stop(); RunSearch(_sbox.Text); }
    }

    private void PlaceSearchBox()
    {
        if (!_search) return;
        int h = _sbox.PreferredHeight, left = Px(36), right = Px(28) * 4 + Px(8);
        _sbox.SetBounds(_rAddr.X + left, _rAddr.Y + (_rAddr.Height - h) / 2, Math.Max(Px(20), _rAddr.Width - left - right), h);
    }

    // Leaves search mode. restore = put the plain folder listing back (Esc); false when a navigation is about to replace the list anyway.
    public void EndSearch(bool restore)
    {
        if (!_search) return;
        _sDebounce.Stop(); _sPump.Stop(); _sCts?.Cancel(); _sCts = null; _sState = null; _sBusy = false;
        _search = false; _fromAddr = false; _sbox.Visible = false; _sbox.Text = "";
        bool had = _sShowing; _sShowing = false;
        if (restore && had) _ = LoadAsync(_path, null, false, false);
        if (restore) Focus();
        Invalidate();
    }

    private void SearchKey(object? s, KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Escape: e.SuppressKeyPress = true; if (_items.Any(x => x.Sel)) ClearSelection(); else EndSearch(true); break;      // marked items first, then the search
            case Keys.Enter:
                e.SuppressKeyPress = true;
                if (!e.Control && GoFromBox()) break;
                Focus(); if (e.Control) RevealCurrent(); else if (Current is { IsUp: false } c0) Open(c0); break;
            case Keys.Down: case Keys.Up: case Keys.PageDown: case Keys.PageUp:
                e.SuppressKeyPress = true; Focus();
                HandleKey(e.KeyCode);
                break;
            case Keys.F: if (e.Control) { e.SuppressKeyPress = true; _sbox.SelectAll(); } break;
        }
    }

    // Matcher: words separated by spaces, all must be found in the name; a word with * or ? is a wildcard pattern.
    // Exact mode: the whole name must match the query - a regular expression when it uses regex syntax (^ $ + ( ) { } | [ ] \), else a wildcard pattern (* ?; no wildcard = same name).
    private static Func<string, bool> BuildMatcher(string q, bool exact, out bool bad)
    {
        bad = false;
        if (exact)
        {
            string pat = q.IndexOfAny(new[] { '^', '$', '+', '(', ')', '{', '}', '|', '[', ']', '\\' }) >= 0 ? q : Regex.Escape(q).Replace("\\*", ".*").Replace("\\?", ".");
            try
            {
                var rx = new Regex("^(?:" + pat + ")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromMilliseconds(200));
                return n => { try { return rx.IsMatch(n); } catch (RegexMatchTimeoutException) { return false; } };
            }
            catch (ArgumentException) { bad = true; return _ => false; }
        }
        var tests = new List<Func<string, bool>>();
        foreach (var w in q.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (w.IndexOfAny(new[] { '*', '?' }) >= 0)
            {
                var rx = new Regex("^" + Regex.Escape(w).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
                tests.Add(n => rx.IsMatch(n));
            }
            else { var ww = w; tests.Add(n => n.Contains(ww, StringComparison.CurrentCultureIgnoreCase)); }
        }
        return n => { foreach (var t in tests) if (!t(n)) return false; return true; };
    }

    private void RunSearch(string q)
    {
        _sCts?.Cancel(); _sCts = null; _sState = null;
        q = q.Trim();
        if (q.Length == 0 || IsPathText(q))
        {
            _sBusy = false; _sPump.Stop();
            if (_sShowing) { _sShowing = false; _ = LoadAsync(_path, null, false, false); }
            Invalidate(); return;
        }
        _gen++;                                   // a folder load still in flight must not overwrite the results
        _sShowing = true; _sBusy = true;
        _items = new List<Entry>(); _cursor = 0; _top = 0;
        _sContent = SearchContent;
        _sMatch = BuildMatcher(q, SearchExact, out _sBad); _sFirst = _sContent || SearchExact ? "" : q.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        var cts = _sCts = new CancellationTokenSource();
        var st = _sState = new SearchState();
        var root = _sRoot; bool hidden = ShowHidden; var match = _sMatch; bool sub = SearchSub; string? needle = SearchContent ? q : null; var lineTest = SearchContent && SearchExact ? match : null;
        _sPump.Start();
        Task.Run(() =>
        {
            try
            {
                if (OnlineDrive.Is(root)) OnlineDrive.Search(root, sub, needle != null, q.Replace('*', ' ').Replace('?', ' '), BuildMatcher(q, false, out _), st.Queue.Enqueue, MaxHits, cts.Token);      // OneDrive's own search: no regular expressions
                else Crawl(root, hidden, match, sub, needle, lineTest, st, cts.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { st.Error = ex.Message; }
            finally { st.Done = true; }
        });
        Invalidate();
    }

    private static void Crawl(string root, bool hidden, Func<string, bool> match, bool sub, string? needle, Func<string, bool>? lineTest, SearchState st, CancellationToken ct)
    {
        string rootTrim = root.TrimEnd('\\');
        var opt = new EnumerationOptions
        {
            RecurseSubdirectories = sub, IgnoreInaccessible = true, ReturnSpecialDirectories = false,
            AttributesToSkip = hidden ? 0 : FileAttributes.Hidden | FileAttributes.System,
        };
        var en = new FileSystemEnumerable<Entry>(root, (ref FileSystemEntry fe) =>
        {
            var name = fe.FileName.ToString(); bool dir = fe.IsDirectory;
            var e = new Entry { Name = name, Stem = name, IsDir = dir, Time = fe.LastWriteTimeUtc.LocalDateTime, Size = dir ? -1 : fe.Length, Attr = fe.Attributes, Hidden = (fe.Attributes & FileAttributes.Hidden) != 0 };
            if (!dir) { int i = name.LastIndexOf('.'); if (i > 0 && i < name.Length - 1) { e.Stem = name[..i]; e.Ext = name[(i + 1)..]; } }
            var d = fe.Directory.ToString();
            e.Folder = d.Length > rootTrim.Length ? d[rootTrim.Length..].TrimStart('\\') : "";
            return e;
        }, opt)
        {
            // content mode: files only, and never cloud placeholders (reading them would download them)
            ShouldIncludePredicate = needle == null
                ? (ref FileSystemEntry fe) => match(fe.FileName.ToString())
                : (ref FileSystemEntry fe) => !fe.IsDirectory && (fe.Attributes & (FileAttributes)(0x400000 | 0x40000)) == 0 && FileContains(fe.ToFullPath(), needle, lineTest, ct),
            // symlinks / junctions are not followed (AppData loops); cloud placeholders are not links
            ShouldRecursePredicate = (ref FileSystemEntry fe) => (fe.Attributes & FileAttributes.ReparsePoint) == 0 || IsRealDir(fe.ToFullPath()),
        };
        int n = 0;
        foreach (var e in en)
        {
            ct.ThrowIfCancellationRequested();
            st.Queue.Enqueue(e);
            if (++n >= MaxHits) break;
        }
    }

    private static bool FileContains(string path, string needle, Func<string, bool>? lineTest, CancellationToken ct)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
            if (fs.Length == 0 || fs.Length > 256L * 1024 * 1024) return false;
            using var sr = new StreamReader(fs, System.Text.Encoding.UTF8, true, 64 * 1024);
            if (lineTest != null)      // exact mode: a whole line must match the pattern (regular expression or wildcards)
            {
                while (sr.ReadLine() is { } line) { if (lineTest(line)) return true; ct.ThrowIfCancellationRequested(); }
                return false;
            }
            const int Block = 65536;
            var buf = new char[Block + needle.Length];
            int keep = 0;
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

    private static bool IsRealDir(string path)
    {
        try { return new DirectoryInfo(path).LinkTarget == null; } catch { return false; }
    }

    // Moves what the worker found into the list (arrival order while running, relevance order once finished).
    private void PumpSearch()
    {
        var st = _sState;
        if (st == null || !_sShowing) { _sPump.Stop(); return; }
        int added = 0;
        while (added < 2000 && st.Queue.TryDequeue(out var e)) { _items.Add(e); added++; }
        if (st.Done && st.Queue.IsEmpty)
        {
            _sPump.Stop(); _sBusy = false;
            if (st.Error != null) ShowMessage(st.Error);
            var cur = Current;
            Sort();
            if (cur != null) { int i = _items.IndexOf(cur); if (i >= 0) _cursor = i; }
            if (_sFocusFull != null) { var ff = _sFocusFull; _sFocusFull = null; int j = _items.FindIndex(x => !x.IsUp && string.Equals(PathOf(x), ff, StringComparison.OrdinalIgnoreCase)); if (j >= 0) _cursor = j; }
            EnsureVisible();
            Invalidate(); return;
        }
        if (added > 0) Invalidate();
    }

    // Result order: names that start with the first word, then shorter names, then alphabetical.
    private int SearchCmp(Entry a, Entry b)
    {
        if (_sContent) { int c = StringComparer.CurrentCultureIgnoreCase.Compare(a.Folder, b.Folder); return c != 0 ? c : StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name); }
        int Rank(Entry x) => x.Stem.StartsWith(_sFirst, StringComparison.CurrentCultureIgnoreCase) ? 0 : 1;
        int r = Rank(a).CompareTo(Rank(b));
        if (r != 0) return r;
        r = a.Stem.Length.CompareTo(b.Stem.Length);
        if (r != 0) return r;
        r = StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
        return r != 0 ? r : StringComparer.CurrentCultureIgnoreCase.Compare(a.Folder, b.Folder);
    }

    // Ctrl+Enter on a result: close the search and show the item in its own folder.
    private void RevealCurrent()
    {
        if (Current is not { } c || c.IsUp) return;
        var full = PathOf(c);
        var dir = System.IO.Path.GetDirectoryName(full);
        if (dir == null) return;
        Navigate(dir, c.Name);
        Focus();
    }

    // After file operations the results stay; entries that no longer exist drop out.
    private void PruneSearch()
    {
        var cur = Current;
        _items.RemoveAll(x => !(x.IsDir ? Directory.Exists(PathOf(x)) : File.Exists(PathOf(x))));
        _cursor = cur != null && _items.IndexOf(cur) is var i && i >= 0 ? i : Math.Min(_cursor, Math.Max(0, _items.Count - 1));
        Invalidate();
    }

    private void DrawSearchBar(Graphics g, Palette p)
    {
        var box = _rAddr;
        bool[] on = { SearchSub, SearchContent, SearchExact };
        string[] glyph = { "\uE8B7", "\uE8A5", "\uE9D5" };
        for (int i = 0; i < 3; i++)
        {
            var r = Rectangle.Inflate(_rOpt[i], -Px(1), -Px(4));
            if (on[i]) Gfx.FillRound(g, Theme.Blend(p.Field, p.Accent, 0.25), r, Px(4));
            else if (_hoverIcon == 11 + i) Gfx.FillRound(g, p.Hover, r, Px(4));
            var ink = on[i] ? p.AccentText : _hoverIcon == 11 + i ? p.Text : p.Dim;
            if (i == 2) TextRenderer.DrawText(g, ".*", _font, _rOpt[i], ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);      // regular-expression style label
            else Gfx.Glyph(g, glyph[i], _icons, _rOpt[i], ink);
        }
        if (_hoverIcon == 6) Gfx.FillRound(g, p.Hover, Rectangle.Inflate(_rCopy, -Px(1), -Px(4)), Px(4));
        Gfx.Glyph(g, "\uE711", _icons, _rCopy, _hoverIcon == 6 ? p.Text : p.Dim);      // close search
        Gfx.Glyph(g, "\uE721", _icons, new Rectangle(box.X + Px(8), box.Y, Px(24), box.Height), p.AccentText);
    }

    private string SearchStatus() => (SearchContent ? (SearchExact ? "[contents, exact] " : "[contents] ") : SearchExact ? "[exact] " : "") + (SearchExact && _sBad ? "[invalid pattern] " : "") + (SearchSub ? "" : "[this folder] ") + (_sBusy ? "Searching…  " : "") + (_items.Count >= MaxHits ? $"{MaxHits:N0}+ found" : $"{_items.Count:N0} found");

    // debug: --search "query"
    public void DebugAddr(string q)      // diagnostic: --addr "text" (a trailing "\n" presses Enter); "" shows the box as the address bar opens it
    {
        BeginPathEdit();
        bool enter = q.EndsWith("\n"); q = q.TrimEnd('\n');
        if (q.Length > 0) { _sbox.Text = q; _sDebounce.Stop(); RunSearch(q); }
        if (enter && !GoFromBox()) { Focus(); }
    }
    public void DebugSearch(string q) { BeginSearch(); _sbox.Text = q; _sDebounce.Stop(); RunSearch(q); }
}
