namespace Twin;

// PaneView: browsing (rules: TilePair, ViewSession.PlainAfter). The narrow list shows everything in its folder; the other panel what its cursor is on: a file's preview
// (the F3 view), nothing for a folder, and for ".." the tiles of the folder itself (in the narrow list under Media only). Those tiles are the other panel's own list of the same place, so the two are a pair
// (_lister in the one with the tiles, _gallery in the one with the list). One of them leads: it goes places and has the history; the other follows it (Follow), hands on where it is told
// to go (Navigate) and has its own place (_own) back when the pair ends. A preview begun from a list: that list leads. Tiles that were enlarged: they lead.
internal sealed partial class PaneView
{
    private PaneView? _lister;           // in the panel with the tiles: the one with the list beside them
    private PaneView? _gallery;          // in that one: the panel with the tiles
    private sealed record OwnPlace(string Path, string? Focus, string SortKey, bool SortDesc, bool Tiles);
    private OwnPlace? _own;              // of the one that follows: what it shows again afterwards
    private bool _plain => _list.Filter != null;      // the list beside an enlarged view: names only, higher rows, a filter in place of the header (PaneView.Filter)
    private bool _pairEnded;             // it was ended while the list was narrow: it does not begin again by itself until that list was wide
    private bool _follows, _goesHome;
    private bool _fromTile;              // the preview was opened on a tile: closing it leads back to the tiles
    private string? _heading;            // where the tiles were sent last by the list beside them

    public bool InPair => _lister != null || _gallery != null;
    private PaneView? PairTiles => _lister != null ? this : _gallery;        // the one with the tiles, asked in either
    private PaneView? Leader => _own == null ? null : _lister ?? _gallery;
    public bool Wide => ShowsOther || _lister != null;                       // the one of two panels that is enlarged by a command
    private bool Plain => _plain;
    private Navigation Past => Leader?._nav ?? _nav;                         // whose Back and Forward this panel has

    // This panel does not show the place it is at for the other one: it is covered, follows, or is on its way back. Nothing is copied or moved there (F5, F6).
    public bool Simplified => _plain || _own != null || _goesHome && _nav.Going;

    // What is saved, and what the other panel's folder is to a command: of the one that follows, the place it goes back to.
    public (string Path, string SortKey, bool SortDesc) Saved => _own is { } own ? (own.Path, own.SortKey, own.SortDesc) : (_path, SortKey, SortDesc);

    // It begins with the filter that the item under the cursor belongs to, or the one given; tiles for ".." that are seen already stay (pictures and videos).
    private void SetPlain(bool on, PlainFilter? filter = null)
    {
        if (on == _plain) return;
        _list.Filter = on ? filter ?? (_gallery != null && TilesWanted ? PlainFilter.Media : PlainList.For(Current)) : null;
        SizeRows(); SyncFwd(); Relayout(); EnsureVisible(); Invalidate();
    }

    // ---- what the other panel shows of the list's cursor ----

    // For ".." the tiles of the folder; not where the plain list is to show everything or texts: there it is a folder as any other.
    private bool TilesWanted => Current is { IsUp: true } && !InResults && _canTiles && (_list.Filter is null or PlainFilter.Media);

    // Asked whenever the list is drawn: does the other panel show something else than it should?
    private bool PreviewStale => _viewer != this && (_viewer != null || _gallery != null) && (Current != null || InResults)
        && (TilesWanted ? _viewer != null || _own == null && !PaneLocation.Same(_gallery!._path, _path) : _viewer == null || _gallery != null && _own == null && !_plain && !_fromTile);

    private void SyncPreview()
    {
        if (IsDisposed || !PreviewStale) return;
        if (TilesWanted) { ShowTiles(_viewer ?? _gallery!); return; }
        if (_gallery is { } g)
        {
            g._heading = null;
            if (_viewer == null)
            {
                if (g.ContainsFocus) Focus();
                OpenView(); _f3.Deactivate();
            }
            if (_own == null && !_plain && !_fromTile) Release();      // (beside an ordinary list the covered panel is at its own place: F5 goes there)
        }
    }

    // The tiles of this list's folder in the other panel. The view lies over them until they are there. Tiles that lead are never sent anywhere: the list is on its way to them.
    private void ShowTiles(PaneView v)
    {
        if (_gallery == null)
        {
            v.CancelEdit(false); v.EndSearch(false);
            v._own = v.OwnNow();
            v._lister = this; _gallery = v; v._heading = null;
            (v.SortKey, v.SortDesc) = (SortKey, SortDesc);
            v._list.Pictures = true;
        }
        if (!PaneLocation.Same(v._path, _path) || v._nav.Going)
        {
            if (_own == null && v._heading != _path) { v._heading = _path; v.Follow(_path, null); }
            return;
        }
        bool active = _f3.Active;
        HideView();
        if (active) v.Focus();      // (the view was the active one: so are the tiles)
        v.SyncFwd(); v.Relayout(); v.Invalidate();
    }

    private OwnPlace OwnNow() => new(_path, Current is { Folder: null } c ? c.Name : null, SortKey, SortDesc, Tiles);

    // Back to the place it had before it followed.
    private void GoHome(OwnPlace own)
    {
        _own = null;
        (SortKey, SortDesc) = (own.SortKey, own.SortDesc);
        if (!own.Tiles || !PaneLocation.Same(own.Path, _path)) _list.Pictures = false;
        if (own.Tiles && !_tiles || !PaneLocation.Same(own.Path, _path) || _nav.Going) { Navigate(own.Path, own.Focus, push: false, view: own.Tiles ? PanelView.Tiles : null); _goesHome = true; }
        else { _list.Sort(); _list.Focus(own.Focus); EnsureVisible(); }
        ForgetHover(); SyncFwd(); Relayout(); Invalidate();
    }

    // The list leads: the other panel has its own place back, and the preview goes on over it.
    private void Release()
    {
        if (_gallery is not { _own: { } own } g) return;
        g._lister = null; _gallery = null; _fromTile = false;
        g.GoHome(own);
    }

    // ---- tiles that are enlarged ----

    private bool CanPair => Tiles && !InResults && !InPair && _viewer == null && _of == null && Across?.Invoke() is { InPair: false };

    private void BeginPair()
    {
        var f = Across!()!;
        f.CloseFull(); f.CancelEdit(false);
        bool results = f.InResults;
        f.EndSearch(false);
        f._own = f.OwnNow();
        if (f.Tiles) f.LeaveTiles();
        _lister = f; f._gallery = this; _pairEnded = false;
        (f.SortKey, f.SortDesc) = (SortKey, SortDesc);
        f.SetPlain(true, PlainFilter.Media);      // (the tiles are what was selected)
        if (results || !PaneLocation.Same(f._path, _path)) { f._list.Clear(); f.Follow(_path, ".."); }
        else { f._list.Sort(); f.ToUp(); }
        ForgetHover(); SyncFwd(); Relayout(); Invalidate();
    }

    private void ToUp() { _list.Focus(x => x.IsUp); EnsureVisible(); Invalidate(); }

    // Both end it, asked in either panel: the one that led stays where it is. byUser: not because of a new width; the window then takes the enlarging back.
    public void EndPair(bool byUser = true)
    {
        if (PairTiles is not { _lister: { } f } g) return;
        bool keys = f.ContainsFocus || g.ContainsFocus, listLeads = f._own == null;
        f.HideView();
        g._lister = null; f._gallery = null; g._heading = null; g._pairEnded = true;
        f.SetPlain(false);
        if (listLeads) g.GoHome(g._own!); else f.GoHome(f._own!);
        if (keys) (listLeads ? f : g).Focus();
        if (!listLeads && (g._items.Count == 0 || g.InZip)) g.LeaveTiles();
        g.ForgetHover(); g.SyncFwd(); g.Relayout(); g.Invalidate();
        if (byUser) g.ViewClosed?.Invoke();
    }

    // In the panel with tiles of its own: the widths are new.
    private void PairBy(WidthCause cause)
    {
        if (_lister == null && !CanPair) return;
        bool narrow = (_lister ?? Across!()!).OneColumn, on = _lister != null;
        if (!narrow) _pairEnded = false;
        bool then = TilePair.After(cause, on, narrow, _pairEnded);
        if (then && !on) BeginPair(); else if (!then && on) { EndPair(byUser: false); _pairEnded = narrow; }
    }

    private void Follow(string path, string? focus)
    {
        _follows = true;
        try { Navigate(path, focus, push: false); } finally { _follows = false; }
    }

    // The one that leads has come to a place. Tiles that have the keys take the list along to "..", so that they stay in sight.
    private void TakeAlong(string path, string? focus)
    {
        if (_lister is { _own: not null } f) f.Follow(path, ContainsFocus ? ".." : focus);
        else if (_lister is { } leads && IsHandleCreated) BeginInvoke(leads.SyncPreview);      // (these tiles were waited for)
    }

    // The shapes of the pictures of a place the tiles go to, so that they do not jump; a moment at most.
    private async Task<(List<Entry> Items, long Free)> Shaped(string path, Task<(List<Entry> Items, long Free)> listing)
    {
        var r = await listing;
        if (_lister == null) return r;
        var at = PaneLocation.Of(path);
        var need = r.Items.Where(e => e.Width == 0 && Media.Is(e)).Select(e => (E: e, Path: at.PathOf(e))).Where(x => !Thumbnails.Shared.Shape(x.E, x.Path)).ToList();
        if (need.Count > 0) await Task.WhenAny(Thumbnails.Shared.ReadShapes(need), Task.Delay(600));
        foreach (var (e, p) in need) Thumbnails.Shared.Shape(e, p);
        return r;
    }

    // F3 on a tile: the list's cursor goes to that file, whose preview lies over the tiles.
    private void ViewTile()
    {
        if (_lister is not { } f || Current is not { } it || f._nav.Going || !PaneLocation.Same(f._path, _path)) return;
        if (!f._list.Reveal(PaneList.Key(it))) return;      // (not read there yet)
        f._list.TakeMarks(_list);
        f._fromTile = true;
        f.EnsureVisible(); f.OpenView(); f.Focus();
    }

    // The preview has closed (asked in the list): the tiles again, on the file seen last.
    private void BackToTiles(Entry? seen)
    {
        var g = _gallery!; bool keys = ContainsFocus || g.ContainsFocus;
        if (_search) { _lastFocus[_path] = ".."; EndSearch(true); } else g._list.TakeMarks(_list);      // (the search was one in the list: it ends with the preview)
        if (_plain) _list.Filter = PlainFilter.Media;      // (with another one ".." has no tiles)
        ToUp();
        if (seen is { IsDir: false } && g._list.Focus(PaneList.Key(seen))) g.EnsureVisible();
        if (keys) g.Focus();
        g.Invalidate();
    }
}
