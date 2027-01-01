namespace Twin;

// In-panel search (Ctrl+F, or text typed into the address bar that is not a path): the box, its options, and the results shown as the list.
// What is found and in which order is Search.cs. Every keystroke restarts the search below the current folder (This PC = all drives) and the
// panel itself turns into the result list (name + dim relative folder). Because the results ARE the panel, everything works on them
// directly: Space marks, F5 / F6 / F8 / Share / Ctrl+C act on the found files. Enter opens the item (Ctrl+Enter = show it in its folder),
// Esc (or Backspace on an empty query) = back to the folder as it was.
internal sealed partial class PaneView
{
    private readonly LineBox _sbox = new() { Visible = false };
    private readonly System.Windows.Forms.Timer _sDebounce = new() { Interval = 140 };
    private readonly System.Windows.Forms.Timer _sPump = new() { Interval = 80 };
    private bool _search;                            // the search box is open
    private SearchQuery _query = new("", "");        // folder, last text and options of the box
    private Search? _results;                        // the search whose hits the list shows; null = the list is the folder
    private List<Entry>? _again;                     // searching again (Ctrl+R): the new hits, shown when they are complete
    private string? _focusHit;                       // put the cursor on this item when the search is finished
    private bool _keepOptions;                       // the next search starts with the options as they are
    public bool InResults => _results != null;
    public bool InBrought => _results is { Query.Brought: not null };
    public bool TakesNothing => InResults && !InBrought;      // results are no place to copy to; what a transfer brought is shown in its folder: more can go there
    public bool InDuplicates => _results is { Query.Duplicates: true };
    private bool _ownTiles;                          // the tiles were switched on for duplicates or for what a transfer brought: they go with them
    private string Sought => _results is { Query: { Content: true, Duplicates: false } q } ? q.Text : "";      // what the view marks in the text of a found file

    public void SetSearchOptions(bool sub, bool content, bool names = false, Brought? brought = null) { _query = _query with { Sub = sub, Content = content, Names = names, Brought = brought }; _keepOptions = true; }      // diagnostics, Back / Forward, what a transfer brought

    private Navigation.Visit Here() => _results is { } r ? new(_path, _query with { Text = r.Query.Text, Brought = r.Query.Brought }, Current is { IsItem: true } c ? PathOf(c) : null) : new(_path);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

    private void InitSearch()
    {
        Controls.Add(_sbox);
        _sbox.TextChanged += (_, _) => { _sDebounce.Stop(); _sDebounce.Start(); UpdateSuggest(); };
        _sbox.KeyDown += (s, e) => { if (!SuggestKey(e)) SearchKey(s, e); };
        _sbox.GotFocus += (_, _) => { Activated?.Invoke(this); Invalidate(); _sugOff = false; UpdateSuggest(); };
        _sbox.LostFocus += (_, _) => { HideSuggest(); Invalidate(); if (_search && !InResults && !_rAddr.Contains(PointToClient(Cursor.Position))) WhenLeft(_sbox, () => { if (!InResults) EndSearch(false); }); WhenLeft(_sbox, CloseBox); };      // nothing to show: close, like an address editor
        _sDebounce.Tick += (_, _) => RunSearch(_sbox.Text);
        _sPump.Tick += (_, _) => PumpSearch();
    }

    // Ctrl+F
    public void UserSearch() { if (_lister is { } list) { list.Focus(); list.BeginSearch(); } else BeginSearch(); }      // (the list beside the tiles has the box)

    public void BeginSearch(bool focus = true)
    {
        if (_lister != null) EndPair();      // (the results of a transfer, or Back to those of a search)
        if (!_search)
        {
            _search = true;
            _fromAddr = true;      // one box for both: text that is also a place (an alias, a sub-folder) navigates on Enter
            _query = _keepOptions ? _query with { Root = _path, Text = "" } : _row.NewSearch(_path);      // every search session starts with the default options
            _keepOptions = false;
        }
        _sbox.Font = Ui.Font(13f * DeviceDpi / 96f);
        _sbox.BackColor = Theme.P.Field; _sbox.ForeColor = Theme.P.Text;
        _sbox.Visible = true;
        UpdateCue();
        if (focus) { FocusBox(); _sbox.SelectAll(); } else Relayout();
        Invalidate();
    }

    // search started from the address bar: the typed text is the query, focus goes to the result list
    private bool _fromAddr;

    public void BeginSearch(string query, bool focus = true)
    {
        if (!_loc.CanSearch) { ShowMessage(NoSearch); return; }
        BeginSearch(focus);
        _sbox.Text = query; _sbox.SelectionStart = query.Length;
        RunSearch(query);
    }

    private const string NoSearch = "Search does not work in Favorites";

    private void UpdateCue()
    {
        var leaf = PaneLocation.TitleOf(_query.Root);
        string what = _query.Names ? "Search files of " : _query.Content ? "Text in files of " : "Search in ";
        SendMessage(_sbox.Handle, 0x1501 /*EM_SETCUEBANNER*/, (IntPtr)1, what + leaf + (_query.Sub ? "" : " (this folder only)") + (_query.Content ? "" : ", or enter a path"));      // native placeholder: the box is opaque, a drawn hint hid behind it
    }

    // Path-looking text (a pasted path, ~, %ENV%, a link) is an address, not a name to search - unless the options say it is a pattern or a text.
    private bool IsPathText(string q) => !_query.Content && AddressText.IsPath(q);

    // Enter in the box: an address goes there. True when it was handled.
    private bool GoFromBox()
    {
        var t = _sbox.Text.Trim().Trim('"');
        if (t.Length == 0) return false;
        if (OnlinePath.IsLink(t)) { OnlineLinkEntered?.Invoke(this, t); return true; }
        if (Duplicates.Is(t) || _results?.Query.Brought?.Word == t) return false;
        bool pathy = IsPathText(t);
        if (!pathy && !(_fromAddr && !_query.Content)) return false;
        if (Places.Resolve(t, _query.Root) is { } pr) { Navigate(pr.Dir, pr.Focus); return true; }
        if (pathy) { ShowMessage("Path not found: " + t); return true; }
        return false;
    }

    private void ToggleSearchOption(int i)
    {
        _query = i == 0 ? _query with { Sub = !_query.Sub, Brought = null } : _query with { Content = !_query.Content, Names = false, Brought = null };
        UpdateCue();
        FocusBox(); UpdateSuggest();
        if (_sbox.Text.Trim().Length > 0) RunSearch(_sbox.Text);
    }

    private void PlaceSearchBox()
    {
        if (!_search) return;
        _sbox.Visible = _of == null;      // (a child control would lie over a picture shown here)
        int h = _sbox.LineHeight, left = Px(36), right = Narrow ? Px(32) : Px(28) * _rOpt.Length + Px(8);
        _sbox.SetBounds(_rAddr.X + left, _rAddr.Y + (_rAddr.Height - h) / 2, Math.Max(Px(20), _rAddr.Width - left - right), h);
    }

    // The plain folder again instead of the results: nothing marked, the cursor where it was before.
    private void BackToFolder() { _list.Clear(); _view.Center(); _nav.Refresh(_lastFocus.GetValueOrDefault(_path)); }

    // Leaves search mode. restore = put the plain folder listing back (Esc); false when a navigation is about to replace the list anyway.
    public void EndSearch(bool restore)
    {
        if (!_search) return;
        bool had = InResults;
        LeaveResults(); HideSuggest();
        _search = false; _fromAddr = false; _sbox.Visible = false; _sbox.Text = ""; _boxOpen = false; Relayout();
        _sDebounce.Stop();      // (an emptied box asks for a search, too)
        if (restore && had) BackToFolder();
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
                if (_sbox.Text.Trim().Length == 0) break;      // nothing to look for: the item under the cursor is not what Enter is about here
                if (!e.Control && GoFromBox()) break;
                RememberSearch(_sbox.Text);
                if (_sDebounce.Enabled || !InResults) { RunSearch(_sbox.Text); Focus(); break; }      // just typed: look first
                Focus(); if (e.Control) RevealCurrent(); break;      // Enter only hands the keys to the list
            case Keys.Down: case Keys.Up: case Keys.PageDown: case Keys.PageUp:
                e.SuppressKeyPress = true; RememberSearch(_sbox.Text); Focus();
                HandleKey(e.KeyCode);
                break;
            case Keys.F: if (e.Control) { e.SuppressKeyPress = true; _sbox.SelectAll(); } break;
        }
    }

    private void LeaveResults(bool keepTiles = false)
    {
        _sPump.Stop(); _results?.Stop(); _results = null; OrderList(); _again = null; _focusHit = null;
        if (!keepTiles && _ownTiles) { _ownTiles = false; _list.Pictures = false; _tileHover = -1; Thumbnails.Shared.OnScreen(this, []); Relayout(); }
    }

    // The list's own order ("by name"), as what it shows wants it: the best hits first, the favorites by their keys. Asked whenever that changes.
    private void OrderList() => _list.Best = _results is { } r ? r.Compare : InFavorites ? (a, b) => a.Number - b.Number : null;

    // At once, whatever was typed a moment ago.
    private void RunSearch(string text)
    {
        _sDebounce.Stop();
        _query = _query with { Text = text.Trim(), Brought = _query.Brought is { } b && b.Word == text.Trim() ? b : null };
        if (_query.CanRun && !IsPathText(_query.Text))
        {
            if (_loc.CanSearch) StartSearch(); else ShowMessage(NoSearch);      // (also what the address bar typed, a recent search, an option)
            return;
        }
        bool had = InResults;
        LeaveResults();
        if (had) BackToFolder();
        Invalidate();
    }

    // again = the same search once more: the hits shown now stay until the new ones are complete, the cursor and the marks are kept
    private void StartSearch(bool again = false)
    {
        if (_query.Duplicates && _own != null) { ShowMessage("Not available while a view is enlarged"); return; }
        bool newly = _query.OwnTiles && _results?.Query.OwnTiles != true;      // (searched again, or for other names: the view the user has chosen since stays)
        LeaveResults(keepTiles: _query.OwnTiles);
        if (!again && Current is { Folder: null } c) _lastFocus[_path] = c.Name;
        _nav.Cancel();                            // a folder still being read must not overwrite the results
        _results = Search.Start(_query, ShowHidden); OrderList();
        if (again) _again = new(); else { _list.Clear(); _view.Center(); }
        if (newly && !_tiles)
        {
            if (_plain) CloseFull();
            _ownTiles = true; _list.Pictures = true; _tileHover = -1; Relayout();
        }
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
        int Count() => _again?.Count ?? _list.All.Count(); int had = Count();
        if (_again is { } later) s.Take(later); else _list.Arrive(s.Take);
        if (s.Running) { if (Count() != had || s.Query.Content || InDuplicates) Invalidate(); return; }
        _sPump.Stop();
        if (s.Error != null) ShowMessage(s.Error);
        var at = _focusHit ?? (Current is { IsUp: false } c && (_again != null || _cursor > 0) ? PathOf(c) : null); _focusHit = null;      // a cursor nobody moved goes to the best hit
        bool first = _again == null;
        if (_again is { } hits)
        {
            _again = null;
            if (s.Error == null) _list.Renew(hits);      // offline: better the old hits than none
        }
        else _list.Sort();
        DropLone();
        if (at == null) _list.FocusBest(); else _list.Focus(x => string.Equals(PathOf(x), at, StringComparison.OrdinalIgnoreCase));
        _view.Keep(); Invalidate();
        if (first && InDuplicates && _items.Count > 0) MarkExtra(byUser: false);      // (searched again: the marks are kept)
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
    private async void DropGone(Search results, IReadOnlyCollection<string>? removed)
    {
        if (OnlinePath.Is(results.Query.Root)) { _list.Drop(l => results.DropGone(l, removed)); if (_again != null) results.DropGone(_again, removed); }
        else
        {
            var shown = _list.All.Where(x => !x.IsUp).Concat(_again ?? new()).ToList();
            var was = shown.ToDictionary(x => x, PathOf); var gone = await Task.Run(() => results.Gone(shown));
            if (_results != results || IsDisposed) return;
            gone.RemoveWhere(x => PathOf(x) != was[x]);      // renamed meanwhile
            if (gone.Count > 0) { _list.Drop(l => l.RemoveAll(gone.Contains)); _again?.RemoveAll(gone.Contains); }
        }
        DropLone();
        _view.Keep(); Invalidate();
    }

    // Duplicates: a file whose copies are gone is none any more. Not while the first hits still come: the rest of a group may be on its way.
    private void DropLone()
    {
        if (_results is not { Query.Duplicates: true } s || s.Running && _again == null) return;
        if (Duplicates.Lone(_list.All) is { Count: > 0 } lone) _list.Drop(l => l.RemoveAll(lone.Contains));
    }

    // Duplicates: every copy but the oldest of its group is marked, by itself when they are found (not over marks the user has made by then). The disk is asked first, so that the one that stays is there and is still the same file.
    public void MarkExtraCopies() => MarkExtra(byUser: true);
    private async void MarkExtra(bool byUser)
    {
        if (!InDuplicates || _results is not { } results || !byUser && _items.Any(e => e.Sel)) return;
        var files = _list.All.Where(e => e.Group != 0).ToDictionary(e => e, PathOf);
        HashSet<Entry> extra;
        using (Busy("Looking at the files…")) extra = await Task.Run(() => Duplicates.Extra(files.Keys, e => Unchanged(e, files[e])));
        if (_results != results || IsDisposed || !byUser && _items.Any(e => e.Sel)) return;
        _list.MarkExtra(extra);
        if (extra.Count == 0 && byUser) ShowMessage("No extra copies to mark");
        Invalidate();
    }

    // Duplicates that are to be deleted, whoever marked them: without those of which no copy would be left on the disk.
    public async Task<List<Entry>> Deletable(List<Entry> wanted)
    {
        var files = _list.All.Where(e => e.Group != 0).ToDictionary(e => e, PathOf); var results = _results;
        List<Entry> may;
        using (Busy("Looking at the files…")) may = await Task.Run(() => Duplicates.Deletable(files.Keys, wanted, e => files.TryGetValue(e, out var p) && Unchanged(e, p)));
        if (_results != results || IsDisposed) return new();
        if (may.Count < wanted.Count) ShowMessage($"{wanted.Count - may.Count:N0} left out: changed, or no other copy would stay");
        return may;
    }

    private static bool Unchanged(Entry e, string path)
    {
        try { var f = new FileInfo(path); return f.Exists && f.Length == e.Size && f.LastWriteTime == e.Time; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private void DrawSearchBar(Graphics g, Palette p)
    {
        var box = _rAddr;
        bool[] on = { _query.Sub, _query.Content };
        string[] glyph = { "\uE8B7", "\uE8A5" };
        for (int i = 0; i < _rOpt.Length && !_rOpt[i].IsEmpty; i++)      // (a narrow bar has none)
        {
            var r = Rectangle.Inflate(_rOpt[i], -Px(1), -Px(4)); bool lit = _hover.Part == Part.Subfolders + i;
            Gfx.Toggle(g, r, Px(4), on[i], lit);
            Gfx.Glyph(g, glyph[i], _icons, _rOpt[i], on[i] ? p.AccentText : lit ? p.Text : p.Dim);
        }
        if (!_rExit.IsEmpty)
        {
            bool lit = _hover.Part == Part.CloseSearch;
            if (lit) Gfx.FillRound(g, p.Hover, Rectangle.Inflate(_rExit, -Px(1), -Px(4)), Px(4));
            Gfx.Glyph(g, "\uE711", _icons, _rExit, lit ? p.Text : p.Dim);
        }
        Gfx.Glyph(g, "\uE721", _icons, new Rectangle(box.X + Px(8), box.Y, Px(24), box.Height), p.AccentText);
    }

    private string SearchStatus(Search s)
    {
        var q = s.Query; int n = _items.Count;
        if (q.Brought is { } b) return s.Running ? $"Looking for the {b.Word.ToLowerInvariant()} files…" : $"{n:N0} {b.Word.ToLowerInvariant()}";
        if (q.Duplicates) return (q.Sub ? "" : "[this folder] ") + Duplicates.Status(_items, s.Running ? s.Progress : null, s.Skipped, s.Unread);
        return (q.Content && !q.Names ? "[contents] " : "") + (s.BadPattern ? "[invalid pattern] " : "") + (q.Sub ? "" : "[this folder] ")
            + (s.Running ? "Searching…  " : "") + (_list.All.Count() >= Search.MaxHits ? $"{Search.MaxHits:N0}+ found" : $"{n:N0} found")
            + (s.Skipped > 0 ? $" · {s.Skipped:N0} online-only file{(s.Skipped == 1 ? "" : "s")} skipped" : "")
            + (Plain && Current?.Folder is { Length: > 0 } folder ? " · " + folder : "");      // (a plain list shows names only)
    }

    // debug: --search "query"
    public void DebugAddr(string q)      // diagnostic: --addr "text" (a trailing "\n" presses Enter); "" shows the box as the address bar opens it
    {
        BeginPathEdit();
        bool enter = q.EndsWith("\n"); q = q.TrimEnd('\n');
        if (q.Length > 0) { _sbox.Text = q; RunSearch(q); }
        if (enter && !GoFromBox()) { Focus(); }
    }
    public void DebugSearch(string q) { BeginSearch(); _sbox.Text = q; RunSearch(q); }
}
