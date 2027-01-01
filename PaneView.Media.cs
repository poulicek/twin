namespace Twin;

// PaneView: Media (rules: MediaBrowse). The panel with the tiles (_folders is the other one) is the one that goes places and has the history; the other shows the folders
// of the same place, hands on where it is told to go (Navigate) and follows (Follow). It has its own place back when Media ends. The view of a tile (F3) is that of
// the folder list's item, so it lies over the tiles and everything about the F3 view works as always.
internal sealed partial class PaneView
{
    private PaneView? _folders;          // in the panel with the tiles: the one that lists the folders beside them
    private PaneView? _gallery;          // in that one: the panel with the tiles
    private sealed record OwnPlace(string Path, string? Focus, string SortKey, bool SortDesc, bool Tiles);
    private OwnPlace? _own;              // of the panel with the folders: what it shows again afterwards
    private bool _mediaEnded;            // Media was ended while the list was narrow: it does not begin again by itself until that list was wide
    private bool _follows;

    public bool InMedia => _folders != null || _gallery != null;
    private PaneView? MediaPanel => _folders != null ? this : _gallery;      // the one with the tiles, asked in either
    public bool Wide => ShowsOther || _folders != null;                      // the one of two panels that is enlarged by a command
    private bool Plain => _list.Sections || _list.Beside != Beside.All;      // the simple look of a list beside a view: names only, higher rows, no header
    private Navigation Past => _gallery?._nav ?? _nav;                       // whose Back and Forward this panel has

    // Folders beside the tiles themselves, not beside one of them: there is no search then.
    public bool TilesLarge => MediaPanel is { ShowsOther: false };
    private bool SearchOff() { if (TilesLarge) ShowMessage(Commands.NoTileSearch); return TilesLarge; }

    // The list is a simplified one: the other panel is covered or only shows what this one is at, so nothing is copied there (F5, F6).
    public bool Simplified => Plain;

    // What is saved, and what the other panel's folder is to a command: in Media the place the panel goes back to.
    public (string Path, string SortKey, bool SortDesc) Saved => _own is { } own ? (own.Path, own.SortKey, own.SortDesc) : (_path, SortKey, SortDesc);

    private bool CanMedia => Tiles && !InResults && !InMedia && _viewer == null && _of == null && Across?.Invoke() is { InMedia: false };

    private void BeginMedia()
    {
        var f = Across!()!;
        f.CloseFull(); f.CancelEdit(false);
        bool results = f.InResults;
        f.EndSearch(false);
        f._own = new(f._path, f.Current is { Folder: null } c ? c.Name : null, f.SortKey, f.SortDesc, f.Tiles);
        if (f.Tiles) f.LeaveTiles();
        _folders = f; f._gallery = this; _mediaEnded = false;
        (f.SortKey, f.SortDesc) = (SortKey, SortDesc);
        f.ShowBeside(Beside.Folders);
        if (results || !PaneLocation.Same(f._path, _path)) f.Follow(_path, null);
        ForgetHover(); SyncFwd(); Relayout(); Invalidate();
    }

    // byUser: not because of a new width; the window then takes the enlarging back.
    public void EndMedia(bool byUser = true)
    {
        if (MediaPanel is not { _folders: { } f } g) return;
        bool keys = f.ContainsFocus || g.ContainsFocus;
        f.CloseFull();
        var own = f._own!;
        g._folders = null; f._gallery = null; f._own = null; g._mediaEnded = true;
        (f.SortKey, f.SortDesc) = (own.SortKey, own.SortDesc);
        f.ShowBeside(Beside.All);
        if (own.Tiles || !PaneLocation.Same(own.Path, f._path) || f._nav.Going) f.Navigate(own.Path, own.Focus, push: false, view: own.Tiles ? PanelView.Tiles : null);
        else { f._list.Focus(own.Focus); f.EnsureVisible(); }
        if (keys) g.Focus();
        if (g._items.Count == 0) g.LeaveTiles();
        g.ForgetHover(); g.SyncFwd(); g.Relayout(); g.Invalidate();
        if (byUser) g.ViewClosed?.Invoke();
    }

    // In the panel with tiles: the widths are new.
    private void MediaBy(NotesCause cause)
    {
        if (_folders == null && !CanMedia) return;
        bool narrow = (_folders ?? Across!()!).OneColumn, on = _folders != null;
        if (!narrow) _mediaEnded = false;
        bool then = MediaBrowse.After(cause, on, narrow, _mediaEnded);
        if (then && !on) BeginMedia(); else if (!then && on) { EndMedia(byUser: false); _mediaEnded = narrow; }
    }

    private void ShowBeside(Beside what)
    {
        _list.Beside = what;
        if (what == Beside.Folders) _cursor = 0;
        SizeRows(); SyncFwd(); Relayout(); EnsureVisible(); Invalidate();
    }

    private void Follow(string path, string? focus)
    {
        _follows = true;
        try { Navigate(path, focus, push: false); } finally { _follows = false; }
    }

    // The tiles go to another place: the view of a picture makes way for them, the keys stay where they are.
    private void LeaveMediaPlace()
    {
        if (_folders is not { _viewer: not null } f) return;
        bool keys = f.ContainsFocus;
        f.CloseFull();
        if (keys) f.Focus();
    }

    // The shapes of the pictures of a place the tiles go to, so that they do not jump; a moment at most.
    private async Task<(List<Entry> Items, long Free)> Shaped(string path, Task<(List<Entry> Items, long Free)> listing)
    {
        var r = await listing;
        if (_folders == null) return r;
        var at = PaneLocation.Of(path);
        var need = r.Items.Where(e => e.Width == 0 && Media.Is(e)).Select(e => (E: e, Path: at.PathOf(e))).Where(x => !Thumbnails.Shared.Shape(x.E, x.Path)).ToList();
        if (need.Count > 0) await Task.WhenAny(Thumbnails.Shared.ReadShapes(need), Task.Delay(600));
        foreach (var (e, p) in need) Thumbnails.Shared.Shape(e, p);
        return r;
    }

    // F3 on a tile: the folder list gets the files too, its cursor on this one, and shows it over the tiles.
    private void ViewTile()
    {
        if (_folders is not { } f || Current is not { } it || f._nav.Going || !PaneLocation.Same(f._path, _path)) return;
        f.ShowBeside(Beside.Media);
        if (!f._list.Focus(PaneList.Key(it))) { f.ShowBeside(Beside.Folders); return; }      // (not read there yet)
        f._list.TakeMarks(_list);
        f.EnsureVisible(); f.OpenView(); f.Focus();
    }

    // That view has closed (asked in the folder list): the tiles again, on the file seen last.
    private void BackToTiles(Entry? seen)
    {
        var g = _gallery!; bool keys = ContainsFocus || g.ContainsFocus;
        if (_search) EndSearch(true); else g._list.TakeMarks(_list);      // (the search was one in the list: it ends with the view)
        ShowBeside(Beside.Folders);
        if (seen is { IsDir: false } && g._list.Focus(PaneList.Key(seen))) g.EnsureVisible();
        if (keys) g.Focus();
        g.Invalidate();
    }
}
