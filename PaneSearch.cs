namespace Twin;

// In-panel search (Ctrl+F, or text typed into the address bar that is not a path): the box, its options, and the results shown as the list.
// What is found and in which order is Search.cs. Every keystroke restarts the search below the current folder (This PC = all drives) and the
// panel itself turns into the result list (name + dim relative folder). Because the results ARE the panel, everything works on them
// directly: Space marks, F5 / F6 / F8 / Share / Ctrl+C act on the found files. Enter opens the item (Ctrl+Enter = show it in its folder),
// Esc (or Backspace on an empty query) = back to the folder as it was.
internal sealed partial class PaneView
{
    private readonly TextBox _sbox = new() { Visible = false, BorderStyle = BorderStyle.None };
    private readonly System.Windows.Forms.Timer _sDebounce = new() { Interval = 140 };
    private readonly System.Windows.Forms.Timer _sPump = new() { Interval = 80 };
    private bool _search;                            // the search box is open
    private SearchQuery _query = new("", "");        // folder, last text and options of the box
    private Search? _results;                        // the search whose hits the list shows; null = the list is the folder
    private List<Entry>? _again;                     // searching again (Ctrl+R): the new hits, shown when they are complete
    private string? _focusHit;                       // put the cursor on this item when the search is finished
    private bool _keepOptions;                       // the next search starts with the options as they are
    private bool InResults => _results != null;

    public void SetSearchOptions(bool sub, bool content, bool exact) { _query = _query with { Sub = sub, Content = content, Exact = exact }; _keepOptions = true; }      // diagnostics

    // ---- Back / Forward: a visited place is a folder or the results of a search in it --------------------------------
    private sealed record Visit(string Path, SearchQuery? Search = null, string? Focus = null)
    {
        public string Label => Search?.Title ?? (Path.Length == 0 ? "This PC" : Path);
    }

    private Visit Here() => _results is { } r ? new(_path, _query with { Text = r.Query.Text }, Current is { IsUp: false } c ? PathOf(c) : null) : new(_path);

    private async void Return(Visit v)
    {
        if (v.Search is not { } q) { Navigate(v.Path, null, false); return; }
        EndSearch(false);
        await LoadAsync(v.Path, null, false, false);
        if (_path != v.Path || _search) return;      // the folder is gone, or something else was opened meanwhile
        SetSearchOptions(q.Sub, q.Content, q.Exact);
        BeginSearch(q.Text);
        _focusHit = v.Focus;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

    private void InitSearch()
    {
        Controls.Add(_sbox);
        _sbox.TextChanged += (_, _) => { _sDebounce.Stop(); _sDebounce.Start(); };
        _sbox.KeyDown += SearchKey;
        _sbox.GotFocus += (_, _) => Invalidate();
        _sbox.LostFocus += (_, _) => { if (_search && !InResults && !_rAddr.Contains(PointToClient(Cursor.Position))) EndSearch(false); };      // nothing to show: close, like an address editor
        _sDebounce.Tick += (_, _) => { _sDebounce.Stop(); RunSearch(_sbox.Text); };
        _sPump.Tick += (_, _) => PumpSearch();
    }

    public void BeginSearch()
    {
        if (InZip) return;
        if (!_search)
        {
            _search = true;
            _fromAddr = true;      // one box for both: text that is also a place (an alias, a sub-folder) navigates on Enter
            _query = _keepOptions ? _query with { Root = _path, Text = "" } : new(_path, "");      // every search session starts with the default options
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
        var leaf = PaneLocation.TitleOf(_query.Root);
        bool plain = !_query.Content && !_query.Exact;
        string what = _query.Content ? (_query.Exact ? "Exact lines in files of " : "Text in files of ") : _query.Exact ? "Exact name in " : "Search in ";
        SendMessage(_sbox.Handle, 0x1501 /*EM_SETCUEBANNER*/, (IntPtr)1, what + leaf + (_query.Sub ? "" : " (this folder only)") + (plain ? ", or enter a path" : ""));      // native placeholder: the box is opaque, a drawn hint hid behind it
    }

    // Path-looking text (a pasted path, ~, %ENV%, a link) is an address, not a name to search - unless the options say it is a pattern or a text.
    private bool IsPathText(string q) => !_query.Content && !_query.Exact && (OnlinePath.IsLink(q) || q.IndexOfAny(new[] { '\\', '/', ':' }) >= 0 || q == "~" || q.StartsWith("~\\") || q.StartsWith("~/") || q.StartsWith("%") && q.IndexOf('%', 1) > 0 || q == ".." || q == ".");      // (a leading dot alone is a search: ".pdf")

    // Enter in the box: an address goes there. True when it was handled.
    private bool GoFromBox()
    {
        var t = _sbox.Text.Trim().Trim('"');
        if (t.Length == 0) return false;
        if (OnlinePath.IsLink(t)) { OnlineLinkEntered?.Invoke(this, t); return true; }
        bool pathy = IsPathText(t);
        if (!pathy && !(_fromAddr && !_query.Content && !_query.Exact)) return false;
        if (Places.Resolve(t, _query.Root) is { } pr) { Navigate(pr.Dir, pr.Focus); return true; }
        if (pathy) { ShowMessage("Path not found: " + t); return true; }
        return false;
    }

    private void ToggleSearchOption(int i)
    {
        _query = i == 0 ? _query with { Sub = !_query.Sub } : i == 1 ? _query with { Content = !_query.Content } : _query with { Exact = !_query.Exact };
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
        bool had = InResults;
        _sDebounce.Stop(); LeaveResults();
        _search = false; _fromAddr = false; _sbox.Visible = false; _sbox.Text = "";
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

    private void LeaveResults() { _sPump.Stop(); _results?.Stop(); _results = null; _again = null; _focusHit = null; }

    private void RunSearch(string text)
    {
        _query = _query with { Text = text.Trim() };
        if (_query.CanRun && !IsPathText(_query.Text)) { StartSearch(); return; }
        bool had = InResults;
        LeaveResults();
        if (had) _ = LoadAsync(_path, null, false, false);
        Invalidate();
    }

    // again = the same search once more: the hits shown now stay until the new ones are complete, the cursor and the marks are kept
    private void StartSearch(bool again = false)
    {
        LeaveResults();
        _gen++;                                   // a folder load still in flight must not overwrite the results
        _results = Search.Start(_query, ShowHidden);
        if (again) _again = new(); else { _items = new(); _cursor = 0; _top = 0; }
        _sPump.Start();
        Invalidate();
    }

    // What the user asks for with Ctrl+R: the folder is read again, a search runs again.
    public void Reload() { if (InResults) StartSearch(true); else Refresh2(); }

    // Moves what was found into the list (arrival order while running, best first once finished).
    private void PumpSearch()
    {
        if (_results is not { } s) { _sPump.Stop(); return; }
        if (_edit.Visible) return;      // a name is being edited: the rows stay where they are until it is done
        var into = _again ?? _items; int had = into.Count;
        s.Take(into);
        if (s.Running) { if (into.Count != had || s.Query.Content) Invalidate(); return; }
        _sPump.Stop();
        if (s.Error != null) ShowMessage(s.Error);
        var at = _focusHit ?? (Current is { IsUp: false } c && (_again != null || _cursor > 0) ? PathOf(c) : null); _focusHit = null;      // a cursor nobody moved goes to the best hit
        if (_again is { } hits)
        {
            _again = null;
            if (s.Error == null)      // offline: better the old hits than none
            {
                var marked = _items.Where(x => x.Sel).Select(PathOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var x in hits) x.Sel = marked.Contains(PathOf(x));
                _items = hits;
            }
        }
        Sort();
        int i = at == null ? -1 : _items.FindIndex(x => string.Equals(PathOf(x), at, StringComparison.OrdinalIgnoreCase));
        _cursor = i >= 0 ? i : Math.Clamp(_cursor, 0, Math.Max(0, _items.Count - 1));
        EnsureVisible(); Invalidate();
    }

    // Ctrl+Enter on a result: close the search and show the item in its own folder.
    private void RevealCurrent()
    {
        if (Current is not { } c || c.IsUp) return;
        if (System.IO.Path.GetDirectoryName(PathOf(c)) is not { } dir) return;
        Navigate(dir, c.Name);
        Focus();
    }

    // After file operations the results stay; the items that are gone drop out (removed: what Twin deleted or moved away on OneDrive).
    private void DropGone(Search results, IReadOnlyCollection<string>? removed)
    {
        var cur = Current;
        results.DropGone(_items, removed);
        if (_again != null) results.DropGone(_again, removed);
        int i = cur == null ? -1 : _items.IndexOf(cur);
        _cursor = i >= 0 ? i : Math.Clamp(_cursor, 0, Math.Max(0, _items.Count - 1));
        EnsureVisible(); Invalidate();
    }

    private void DrawSearchBar(Graphics g, Palette p)
    {
        var box = _rAddr;
        bool[] on = { _query.Sub, _query.Content, _query.Exact };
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

    private string SearchStatus(Search s)
    {
        var q = s.Query; int n = _items.Count;
        return (q.Content ? (q.Exact ? "[contents, exact] " : "[contents] ") : q.Exact ? "[exact] " : "") + (s.BadPattern ? "[invalid pattern] " : "") + (q.Sub ? "" : "[this folder] ")
            + (s.Running ? "Searching…  " : "") + (n >= Search.MaxHits ? $"{Search.MaxHits:N0}+ found" : $"{n:N0} found")
            + (s.Skipped > 0 ? $" · {s.Skipped:N0} online-only file{(s.Skipped == 1 ? "" : "s")} skipped" : "");
    }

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
