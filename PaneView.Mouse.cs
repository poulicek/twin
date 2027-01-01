namespace Twin;

// PaneView: mouse, tooltips (address-bar buttons, cut off properties), rubber band, dragging out.
internal sealed partial class PaneView
{
    // ---- mouse --------------------------------------------------------------------------------------------------
    private int RowAt(int y) => _list.Offers && y >= AddRect.Top && y < AddRect.Bottom ? _items.Count - 1 : Tiles || y < RowsTop || y >= RowsTop + VisRows * _rowH || y < RowsTop + _rowH && Pinned.Length > 0 ? -1 : _list.Rows.ItemAt(_top + (y - RowsTop) / _rowH);

    // What the mouse can be on in the list's own card, outside the rows: the same answer for the click, the highlight, the tooltip and the drawing.
    private enum Part { None, Back, Forward, Places, View, Address, Copy, Subfolders, Contents, CloseSearch, ClosePair, Enlarge, Preview, Filter, Crumb, Header, Scrollbar, Props }
    private readonly record struct Spot(Part Part, int Crumb = -1, Col Column = 0, bool Address = false)      // Address: somewhere in the address bar
    {
        public bool IsCrumb(int i) => Part == Part.Crumb && Crumb == i;
        public bool IsHeader(Col column) => Part == Part.Header && Column == column;
    }
    private Spot _hover;

    // A button is lit under the mouse, and as long as the popup it opened is there, wherever the mouse is.
    private Part _openPart;
    private ViewButton _openButton;
    private bool Lit(Part part) => _hover.Part == part || part != Part.None && _openPart == part;
    private bool Lit(ViewButton button) => _hoverView == button || button != ViewButton.None && _openButton == button;
    private void Opens(Part part, Action menu) => MenuOpener.Lit(on => { _openPart = on ? part : Part.None; Invalidate(); }, menu);
    private void Opens(ViewButton button, Action menu) => MenuOpener.Lit(on => HoldLit(button, on), menu);
    private void HoldLit(ViewButton button, bool on) { _openButton = on ? button : ViewButton.None; Invalidate(); }
    internal string LitForMenu => _openPart != Part.None ? _openPart.ToString() : _openButton != ViewButton.None ? _openButton.ToString() : "";      // (for tests)

    public void AskPlaces() { if (_lister is { } f) f.AskPlaces(); else Opens(Part.Places, () => PlacesRequested?.Invoke(this, PointToScreen(new Point(0, Px(46))))); }      // by key: below the address bar

    private Spot SpotAt(Point at)
    {
        if (_rProps.Contains(at)) return new(Part.Props);
        if (PreviewAt(at) >= 0) return new(Part.Preview);
        if (at.Y >= RowsTop) return OnBar(at) ? new(Part.Scrollbar) : default;
        if (WideButton.Contains(at)) return new(Part.Enlarge);
        if (at.Y >= _barH && Plain) return FilterChips().FindIndex(c => c.R.Contains(at)) is var chip and >= 0 ? new(Part.Filter, chip) : default;
        if (at.Y >= _barH) return HeaderAt(at) is { } column ? new(Part.Header, Column: column) : default;
        if (_lister != null) return _rClose.Contains(at) ? new(Part.ClosePair) : _rEnlarge.Contains(at) ? new(Part.Enlarge) : default;      // (the header of a view, not the address row)
        bool bar = _rAddr.Contains(at);
        if (ButtonAt(at) is var button and not Part.None) return new(button, Address: bar);
        if (!bar) return default;
        if (_search && Array.FindIndex(_rOpt, r => r.Contains(at)) is var option and >= 0) return new(Part.Subfolders + option, Address: true);
        if (_search && _rExit.Contains(at)) return new(Part.CloseSearch, Address: true);
        if (!_search && _path.Length > 0 && _rCopy.Contains(at)) return new(Part.Copy, Address: true);
        return _crumbs.FindIndex(c => c.R.Contains(at)) is var crumb and >= 0 ? new(Part.Crumb, crumb, Address: true) : new(Part.Address, Address: true);
    }

    private Part ButtonAt(Point p) => Covered ? Part.None : _rBack.Contains(p) ? Part.Back : Past.Forward.Count > 0 && _row.Forward && _fwdT > 0.6 && _rFwd.Contains(p) ? Part.Forward
        : (Narrow ? !_search && _rAddr.Contains(p) : _rPlaces.Contains(p)) ? Part.Places : HasViewButton && _viewT > 0.6 && _rView.Contains(p) ? Part.View : Part.None;

    // The header that sorts, under the mouse (0 = the name); null = none.
    private Col? HeaderAt(Point pt)
    {
        if (Tiles) { foreach (var c in TileChips()) if (c.R.Contains(pt)) return c.Col; return null; }
        Col? at = pt.X < _xNameEnd ? pt.X >= Px(26) ? 0 : null : _layout.At(pt.X);
        return at is { } column && ColumnSet.SortKey(column).Length > 0 ? column : null;
    }

    private void Hover(Spot spot)
    {
        SayTip(TipOf(spot), spot.Part == Part.Props ? 30000 : 8000);      // (the properties take longer to read)
        if (spot == _hover) return;
        _hover = spot; Invalidate();
    }

    // The mouse has gone, or something else covers what it was on: nothing is lit, no tooltip is left behind.
    private void ForgetHover()
    {
        _hover = default; _tileHover = -1; HoverRow(-1); _hoverView = ViewButton.None; HoverFoot(new(-1, -1));
        _tip.Hide(this); SayTip("");
        Invalidate();
    }

    private Rectangle ThumbRect()
    {
        var (y, h) = Tiles ? Grid.Thumb(RowsHeight, Px(28)) : _view.Thumb(RowsHeight, Px(28));
        int w = _hover.Part == Part.Scrollbar || _dragThumb ? Px(8) : Px(4);
        return h == 0 ? Rectangle.Empty : new Rectangle(Width - Px(6) - w, RowsTop + y, w, h);
    }

    // On the strip of the scrollbar (not on the row beside it)?
    private bool OnBar(Point p) => p.X >= Width - Px(16) && p.Y >= RowsTop && p.Y < RowsTop + RowsHeight && !ThumbRect().IsEmpty;

    // ---- tooltips: the address-bar buttons (themed, with the shortcut) and a cut off properties line (one fact per line) ----
    private readonly ToolTip _tip = new() { OwnerDraw = true, InitialDelay = 450, ReshowDelay = 150, AutoPopDelay = 8000 };
    private string _tipText = "";
    private void InitTips()
    {
        Gfx.StyleTip(_tip, () => _small, Px);
    }
    private string TipOf(Spot spot)
    {
        string t = spot.Part switch
        {
            Part.Back => "Back (Alt+Left)", Part.Forward => "Forward (Alt+Right)", Part.Places => "Places (Alt+F1 / Alt+F2)", Part.View => ViewTip(),
            Part.Copy => "Copy folder path", Part.Subfolders => "Include subfolders", Part.Contents => "Search in file contents",
            Part.CloseSearch => "Close search (Esc)", Part.ClosePair => "Close preview (Esc)", Part.Preview => "Preview (F3)", Part.Filter => FilterTips[spot.Crumb], Part.Enlarge => IsEnlarged?.Invoke(this) == true ? "Back to the size before (Ctrl+F3)" : "Enlarge tiles (Ctrl+F3)", Part.Props => _propsTip, _ => "",
        };
        if (spot.Address && Narrow && !_search && _path.Length > 0) return _path + (spot.Part == Part.Places ? "\n" + t : "");      // the bar shows only a part of it
        return spot.Part == Part.Crumb ? _crumbs[spot.Crumb].Tip : t;      // "...": the path left out; a shortened name: the whole of it
    }

    private void SayTip(string text, int ms = 8000)
    {
        if (text == _tipText) return;
        _tip.AutoPopDelay = ms;
        _tipText = text;
        _tip.Hide(this);
        _tip.SetToolTip(this, text.Length == 0 ? null : text);
    }

    // Diagnostics: synthesize a left click at a client point (`--shot ... --click x,y`).
    public void DebugNewFolder(string name) { BeginNewFolder(); _edit.Text = name; CommitEdit(); }
    public void DebugType(string keys) { foreach (var ch in keys) { if (ch == (char)8) HandleKey(Keys.Back); else { _qs += ch; QuickFind(); } } }

    public void DebugClick(int x, int y)
    {
        var a = new MouseEventArgs(MouseButtons.Left, 1, x, y, 0);
        OnMouseMove(a); Update();
        OnMouseDown(a); OnMouseUp(a); Update();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _dragItem = null;
        var hit = _edit.Visible && e.Y >= RowsTop && RowAt(e.Y) is var at and >= 0 && at < _items.Count ? _items[at] : null;
        if (_of != null)      // (a view is shown here: its buttons, and a click anywhere else activates it)
        {
            if (e.Button == MouseButtons.Left && ClickView(e.Location)) return;
            if (e.Button is not (MouseButtons.Left or MouseButtons.Right)) return;
            _of.EnterView();
            if (e.Button == MouseButtons.Right) return;      // (the menu comes with the button up)
            if (TextShown && e.X < _editor!.Left && e.Y >= _editor.Top && e.Y < _editor.Bottom) _editor.SelectParagraphAt(e.Y - _editor.Top);
            if (PictureActive && PictureCut && _picView.Contains(e.Location)) _push = e.Location;
            return;
        }
        LeaveView();
        if (e.Button == MouseButtons.XButton1) { GoBack(); return; }
        if (e.Button == MouseButtons.XButton2) { GoForward(); return; }
        if (_edit.Visible) CancelEdit(true);
        if (e.Button == MouseButtons.Left && _rProps.Contains(e.Location)) { _tip.Hide(this); if (_propsClick && e.Clicks == 1) ShowProps(); return; }      // (a double click opens one window)
        if (hit != null && _items.IndexOf(hit) is var now and >= 0 && RowAt(e.Y) != now) e = new(e.Button, e.Clicks, e.X, RowY(now) + _rowH / 2, e.Delta);      // the row of the new item went away: what was under the mouse has moved
        if (e.Y < RowsTop) { HeadDown(e); return; }
        var tr = ThumbRect();
        if (e.Button == MouseButtons.Left && OnBar(e.Location))
        {
            if (tr.Contains(e.Location) || (e.X >= tr.X - Px(4) && e.Y >= tr.Top && e.Y <= tr.Bottom)) { _dragThumb = true; _dragY = e.Y; _dragTop = Tiles ? Grid.Scroll : _top; Capture = true; }
            else { int page = Tiles ? Math.Max(1, RowsHeight / (Grid.Wish + Grid.Gap)) : VisRows; Scroll(e.Y < tr.Top ? -page : page); }
            return;
        }
        if (e.Clicks == 1) _pressedPreview = false;
        if (e.Button == MouseButtons.Left && e.Clicks == 1 && PreviewAt(e.Location) is var shown and >= 0) { _pressedPreview = true; _qs = ""; _cursor = shown; ToggleFull(); return; }
        if (Tiles) { TileDown(e); return; }
        int idx = RowAt(e.Y);
        ContextOnItem = idx >= 0 && idx < _items.Count;
        if (e.Button == MouseButtons.Left && e.Y >= RowsTop && e.Y < RowsTop + RowsHeight && (idx < 0 || idx >= _items.Count || e.X < Px(6))) { BeginBand(e); return; }
        if (idx < 0 || idx >= _items.Count) return;
        _qs = "";
        bool selected = false;
        if (e.Button == MouseButtons.Left)
        {
            var was = Current;
            if (_list.Click(idx, (ModifierKeys & Keys.Control) != 0, (ModifierKeys & Keys.Shift) != 0, false, e.Clicks) == PaneList.Clicked.Drag) { _dragItem = PathOf(_items[idx]); _dragFrom = e.Location; }
            selected = ViewSession.ClickSelects(Current != was, Current is { IsAdd: true }, (ModifierKeys & (Keys.Control | Keys.Shift)) != 0);
        }
        else if (e.Button == MouseButtons.Right) { _cursor = idx; ArmRightDrag(idx, e.Location); }
        EnsureVisible(); Invalidate();
        if (selected) Selected(clicked: true);
    }

    // The right button drags too: where it is let go, Windows asks whether to copy, move or make a shortcut. Files of the disk only.
    private void ArmRightDrag(int idx, Point at)
    {
        if (InOnline || InZip || InFavorites || !_items[idx].IsItem) return;
        _dragItem = PathOf(_items[idx]); _dragFrom = at;
    }

    // A press above the rows: the address row and the headers.
    private void HeadDown(MouseEventArgs e)
    {
        Point Below(Rectangle r) => PointToScreen(new Point(r.X, r.Bottom + Px(2)));
        var spot = SpotAt(e.Location);
        if (e.Button == MouseButtons.Right)
        {
            if (e.Y >= _barH) { if (!Tiles && !Plain) ColumnsRequested?.Invoke(this, PointToScreen(e.Location)); }
            else if (spot.Part == Part.Back) Opens(Part.Back, () => HistoryRequested?.Invoke(this, Below(_rBack), true));
            else if (spot.Part == Part.Forward) Opens(Part.Forward, () => HistoryRequested?.Invoke(this, Below(_rFwd), false));
            else if (spot.Part == Part.Places && _path.Length > 0) Opens(Part.Places, () => ContextRequested?.Invoke(this, Below(_rPlaces), ContextKind.Drive));      // the drive's menu
        }
        if (e.Button != MouseButtons.Left) return;
        switch (spot.Part)
        {
            case Part.Back: GoBack(); break;
            case Part.Forward: GoForward(); break;
            case Part.Places: Opens(Part.Places, () => PlacesRequested?.Invoke(this, Below(_rPlaces))); break;
            case Part.View: PressView(); break;
            case Part.Filter: Choose((PlainFilter)spot.Crumb); break;
            case Part.Subfolders or Part.Contents: ToggleSearchOption(spot.Part - Part.Subfolders); break;
            case Part.CloseSearch: EndSearch(true); break;
            case Part.ClosePair: EndPair(); break;
            case Part.Enlarge: PressEnlarge(); break;
            case Part.Copy: CopyPath(); break;
            case Part.Crumb: if (_crumbs[spot.Crumb].Path is var to && (to.Length > 0 || _path.Length == 0)) Navigate(to); break;
            case Part.Address: BeginPathEdit(); break;
            case Part.Header: SetSort(ColumnSet.SortKey(spot.Column), true); break;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _editor?.EndParagraphDrag();
        _dragItem = null; _push = null; Levels.Release();
        if (_band) { _band = false; Capture = false; Invalidate(); return; }
        if (_dragThumb) { _dragThumb = false; Capture = false; Invalidate(); return; }
        if (e.Button == MouseButtons.Right && _of is { } src)      // (what is seen here is the other list's item, not this panel's)
        {
            src.ContextOnItem = src.Current is { IsItem: true };
            if (src.ContextOnItem) src.ContextRequested?.Invoke(src, PointToScreen(e.Location), (ModifierKeys & Keys.Shift) != 0 ? ContextKind.Full : ContextKind.Quick);
            return;
        }
        if (e.Button == MouseButtons.Right && e.Y >= RowsTop)
        {
            ContextOnItem = Tiles ? TileAt(e.Location) >= 0 : RowAt(e.Y) is var i && i >= 0 && i < _items.Count;
            ContextRequested?.Invoke(this, PointToScreen(e.Location), (ModifierKeys & Keys.Shift) != 0 ? ContextKind.Full : ContextKind.Quick);
        }
    }

    // ---- marking with a rubber band: press on the empty part of the list (or its left edge) and drag; Ctrl keeps the marks that were there ----
    private bool _band, _bandMoved, _bandKeep;      // a click on the empty part (to activate the panel) must not clear the marks: that happens when the mouse really drags
    private int _bandY0, _bandX0, _bandX1, _bandY1;      // the corner where it began (y counted from the first row of the list, so scrolling moves it) and the live one
    private HashSet<string> _bandKept = new();      // by key: a refresh during the drag brings new entries

    private void BeginBand(MouseEventArgs e)
    {
        _qs = ""; CancelEdit(false);
        bool keep = (ModifierKeys & Keys.Control) != 0;
        _bandKept = keep ? _items.Where(x => x.Sel).Select(PaneList.Key).ToHashSet() : new();
        _bandKeep = keep; _bandMoved = false;
        _band = true; Capture = true;
        _bandX0 = _bandX1 = e.X; _bandY0 = _bandY1 = BandY(e.Y);
        Invalidate();
    }

    // (the row under a pinned month is not seen, so the rectangle never reaches it)
    private int BandY(int y) => (Pinned.Length > 0 ? Math.Max(y - RowsTop, _rowH) : y - RowsTop) + BandOffset;

    private void UpdateBand(Point p)
    {
        if (!_bandMoved)
        {
            var ds = SystemInformation.DragSize;
            if (Math.Abs(p.X - _bandX0) < ds.Width && Math.Abs(BandY(p.Y) - _bandY0) < ds.Height) return;      // (still a click)
            _bandMoved = true;
            if (!_bandKeep) _list.Unmark();
        }
        if (Tiles) { TileBand(p); return; }
        if (p.Y < RowsTop) Scroll(-1); else if (p.Y >= RowsTop + RowsHeight) Scroll(1);
        _bandX1 = Math.Clamp(p.X, 0, Width); _bandY1 = Math.Max(0, BandY(p.Y));
        int a = Math.Min(_bandY0, _bandY1) / _rowH, b = Math.Max(_bandY0, _bandY1) / _rowH;
        var map = _list.Rows;
        _list.MarkBand(_bandKept, i => map.RowOf(i) is var row && row >= a && row <= b);
        int end = Math.Clamp(_bandY1 / _rowH, 0, Math.Max(0, map.Count - 1));
        _cursor = map.ItemAt(end) is var at and >= 0 ? at : map.ItemAt(end - 1);      // (between sections: the item above)
        Invalidate();
    }

    private void DrawBand(Graphics g, Palette p)
    {
        int top = RowsTop - BandOffset;
        var r = Rectangle.FromLTRB(Math.Min(_bandX0, _bandX1), top + Math.Min(_bandY0, _bandY1), Math.Max(_bandX0, _bandX1), top + Math.Max(_bandY0, _bandY1));
        using (var br = new SolidBrush(Color.FromArgb(46, p.Accent))) g.FillRectangle(br, r);
        using (var pen = new Pen(Color.FromArgb(150, p.Accent))) g.DrawRectangle(pen, r.X, r.Y, Math.Max(0, r.Width - 1), Math.Max(0, r.Height - 1));
    }

    // Drag the marked items (or the one under the mouse) to other windows, e.g. onto an Outlook message to attach them.
    private void DragOut(string path)
    {
        if (InFavorites) return;      // (a row is a pointer: dragged away, its folder itself would be moved)
        // by path: the list may have been reloaded since the button went down (new Entry objects)
        bool marked = _items.Any(x => x.Sel && PathOf(x) == path);
        if (InOnline)
        {
            // OneDrive items: virtual files for other programs, the private list for Twin panels (see OnlineDrag.cs)
            var ents = marked ? Targets() : _items.Where(x => PathOf(x) == path).Take(1).ToList();
            if (ents.Count == 0) return;
            Capture = false;
            DoDragDrop(new OnlineData(ents.Select(e => new OnlineData.Src(PathOf(e), e.IsDir, e.Time, e.Size)).ToList()), _loc.ReadOnly ? DragDropEffects.Copy : DragDropEffects.Copy | DragDropEffects.Move);
            return;
        }
        if (InZip)      // files of an archive: virtual files, each one is extracted when the target asks for it
        {
            var inside = marked ? Targets() : _items.Where(x => PathOf(x) == path).Take(1).ToList();
            if (inside.Count == 0) return;
            Capture = false;
            DoDragDrop(ZipDrag(inside), DragDropEffects.Copy);
            return;
        }
        var paths = marked ? Targets().Select(PathOf).ToList() : new List<string> { path };
        Capture = false;
        using var free = FolderWatch.LetGo(paths);
        if (ShellDrag.Run(Handle, paths)) Refresh2();
    }

    private OnlineData ZipDrag(List<Entry> items) => new(items.Select(e => new OnlineData.Src(PathOf(e), e.IsDir, e.Time, e.Size)).ToList(),
        list: p => ZipPath.Split(p) is { } a ? ZipOps.Read(a.Zip, a.Inner, null) : new(),
        open: p => ZipPath.Split(p) is { } a ? File.OpenRead(ZipOps.CopyToOpen(a.Zip, a.Inner)) : throw new FileNotFoundException(p),
        join: (a, b) => a.TrimEnd('\\') + "\\" + b,
        leaf: p => System.IO.Path.GetFileName(p.TrimEnd('\\')));

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (!_pressedPreview && _of == null && e.Button == MouseButtons.Left && !OnBar(e.Location) && !(Tiles && OnBadge(e.Location)) && (Tiles ? TileAt(e.Location) : RowAt(e.Y)) is var i && i >= 0 && i < _items.Count) Open(_items[i]);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Levels.Dragged)
        {
            if (e.Button != MouseButtons.Left || _of == null) Levels.Release();
            else { Levels.Drag(e.Location); Invalidate(); return; }
        }
        if (_push is { } from && _of != null)
        {
            if (e.Button != MouseButtons.Left) _push = null;
            else { Push(e.X - from.X, e.Y - from.Y); _push = e.Location; return; }
        }
        if (_of != null)
        {
            if (TextShown && _editor!.DraggingParagraphs && e.Button == MouseButtons.Left) { _editor.DragParagraphsTo(e.Y - _editor.Top); return; }
            HoverView(e.Location);
            Cursor = TextShown && e.X < _editor!.Left && e.Y >= _editor.Top && e.Y < _editor.Bottom ? TextEditor.MarginCursor : Cursors.Default;
            return;
        }
        Cursor = Cursors.Default;
        if (!_previewRect.IsEmpty && _previewRect.Contains(e.Location)) { _previewRect = Rectangle.Empty; Invalidate(); }
        if (_band) { UpdateBand(e.Location); return; }
        HoverRow(Tiles ? -1 : RowAt(e.Y));
        if (Tiles && TileAt(e.Location) is var th && th != _tileHover) { _tileHover = th; Invalidate(); }
        if (_dragItem is { } di && e.Button is MouseButtons.Left or MouseButtons.Right)
        {
            var ds = SystemInformation.DragSize;
            if (Math.Abs(e.X - _dragFrom.X) >= ds.Width || Math.Abs(e.Y - _dragFrom.Y) >= ds.Height) { _dragItem = null; DragOut(di); return; }
        }
        if (_dragThumb)
        {
            if (Tiles) Grid.Drag(_dragTop, e.Y - _dragY, RowsHeight, Px(28)); else _view.Drag(_dragTop, e.Y - _dragY, RowsHeight, Px(28));
            Invalidate(); return;
        }
        Hover(SpotAt(e.Location));
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        ForgetHover();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_of != null)
        {
            if (!LevelWheel(e.Location, e.Delta)) ViewWheel(e);
            return;
        }
        if (Tiles) { TileWheel(e); return; }
        _view.Wheel(e.Delta, SystemInformation.MouseWheelScrollLines);
        Invalidate();
    }
}
