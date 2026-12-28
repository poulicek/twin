namespace Twin;

// PaneView: mouse, tooltips (address-bar buttons, cut off properties), rubber band, dragging out.
internal sealed partial class PaneView
{
    // ---- mouse --------------------------------------------------------------------------------------------------
    private int RowAt(int y) => Tiles || y < RowsTop || y >= RowsTop + VisRows * _rowH ? -1 : _list.Rows.ItemAt(_top + (y - RowsTop) / _rowH);

    // sortable header under the mouse ("" = none)
    private string HeaderAt(Point pt)
    {
        if (pt.Y < _barH || pt.Y >= RowsTop) return "";
        if (Tiles) return TileChips().FirstOrDefault(c => c.R.Contains(pt)).Id ?? "";
        if (pt.X < _xNameEnd) return pt.X >= Px(26) ? "Name" : "";
        return _layout.At(pt.X) is { } col and not (Col.Git or Col.Path or Col.Attr) ? col.ToString() : "";
    }

    // header title -> sort key (Bytes sorts like Size, Time like Date)
    private static string? SortKeyOf(string header) => header switch
    {
        "Name" => "name", "Ext" => "ext", "Size" or "Bytes" => "size", "Date" or "Time" => "date", _ => null,
    };

    private Rectangle ThumbRect()
    {
        var (y, h) = Tiles ? Grid.Thumb(RowsHeight, Px(28)) : _view.Thumb(RowsHeight, Px(28));
        int w = _hoverThumb || _dragThumb ? Px(8) : Px(4);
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
    private void UpdateTip(int btn, int icon, bool addr = false, int crumb = -1)
    {
        string t = btn switch { 0 => "Back (Alt+Left)", 1 => "Forward (Alt+Right)", 2 => "Places (Alt+F1 / Alt+F2)", 3 => ViewTip(), _ => "" };
        if (t.Length == 0) t = icon switch { 1 => "Copy folder path", 11 => "Include subfolders", 12 => "Search in file contents", 6 => "Close search (Esc)", _ => "" };
        if (addr && Narrow && !_search && _path.Length > 0) t = _path + (btn == 2 ? "\n" + t : "");      // the bar shows only a part of it
        if (t.Length == 0 && crumb >= 0) t = _crumbs[crumb].Tip;      // "...": the path left out; a shortened name: the whole of it
        if (t.Length == 0 && _hoverProps) t = _propsTip;
        if (t == _tipText) return;
        _tip.AutoPopDelay = _hoverProps ? 30000 : 8000;      // (the properties take longer to read)
        _tipText = t;
        _tip.Hide(this);
        _tip.SetToolTip(this, t.Length == 0 ? null : t);
    }

    private int ButtonAt(Point p) => Covered ? -1 : _rBack.Contains(p) ? 0 : _nav.Forward.Count > 0 && _row.Forward && _fwdT > 0.6 && _rFwd.Contains(p) ? 1 : (Narrow ? !_search && _rAddr.Contains(p) : _rPlaces.Contains(p)) ? 2 : HasViewButton && _viewT > 0.6 && _rView.Contains(p) ? 3 : -1;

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
        if (e.Y < _barH)
        {
            if (e.Button == MouseButtons.Right && ButtonAt(e.Location) is var rb && rb is 0 or 1)
            {
                var r = rb == 0 ? _rBack : _rFwd;
                HistoryRequested?.Invoke(this, PointToScreen(new Point(r.X, r.Bottom + Px(2))), rb == 0);
                return;
            }
            if (e.Button == MouseButtons.Right && ButtonAt(e.Location) == 2 && _path.Length > 0) { ContextRequested?.Invoke(this, PointToScreen(new Point(_rPlaces.X, _rPlaces.Bottom + Px(2))), ContextKind.Drive); return; }      // the drive's menu
            if (e.Button != MouseButtons.Left) return;
            switch (ButtonAt(e.Location))
            {
                case 0: GoBack(); return;
                case 1: GoForward(); return;
                case 2: PlacesRequested?.Invoke(this, PointToScreen(new Point(_rPlaces.X, _rPlaces.Bottom + Px(2)))); return;
                case 3: PressView(); return;
            }
            if (!_rAddr.Contains(e.Location)) return;
            if (_search) for (int i = 0; i < _rOpt.Length; i++) if (_rOpt[i].Contains(e.Location)) { ToggleSearchOption(i); return; }
            if (_path.Length > 0 && _rCopy.Contains(e.Location)) { CopyPath(); return; }
            for (int i = 0; i < _crumbs.Count; i++)
                if (_crumbs[i].R.Contains(e.Location)) { if (_crumbs[i].Path.Length > 0 || _path.Length == 0) Navigate(_crumbs[i].Path); return; }
            BeginPathEdit();
            return;
        }
        if (e.Y < RowsTop)
        {
            if (e.Button == MouseButtons.Right) { if (!Tiles) ColumnsRequested?.Invoke(this, PointToScreen(e.Location)); return; }
            if (e.Button != MouseButtons.Left) return;
            if (SortKeyOf(HeaderAt(e.Location)) is { } key) SetSort(key, true);
            return;
        }
        var tr = ThumbRect();
        if (e.Button == MouseButtons.Left && OnBar(e.Location))
        {
            if (tr.Contains(e.Location) || (e.X >= tr.X - Px(4) && e.Y >= tr.Top && e.Y <= tr.Bottom)) { _dragThumb = true; _dragY = e.Y; _dragTop = Tiles ? Grid.Scroll : _top; Capture = true; }
            else { int page = Tiles ? Math.Max(1, RowsHeight / (Grid.Wish + Grid.Gap)) : VisRows; Scroll(e.Y < tr.Top ? -page : page); }
            return;
        }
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
        else if (e.Button == MouseButtons.Right) _cursor = idx;
        EnsureVisible(); Invalidate();
        if (selected) Selected(clicked: true);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _editor?.EndParagraphDrag();
        _dragItem = null; _push = null; _levelDrag = false;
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
        _bandX0 = _bandX1 = e.X; _bandY0 = _bandY1 = e.Y - RowsTop + BandOffset;
        Invalidate();
    }

    private void UpdateBand(Point p)
    {
        if (!_bandMoved)
        {
            var ds = SystemInformation.DragSize;
            if (Math.Abs(p.X - _bandX0) < ds.Width && Math.Abs(p.Y - RowsTop + BandOffset - _bandY0) < ds.Height) return;      // (still a click)
            _bandMoved = true;
            if (!_bandKeep) _list.Unmark();
        }
        if (Tiles) { TileBand(p); return; }
        if (p.Y < RowsTop) Scroll(-1); else if (p.Y >= RowsTop + RowsHeight) Scroll(1);
        _bandX1 = Math.Clamp(p.X, 0, Width); _bandY1 = Math.Max(0, p.Y - RowsTop + _top * _rowH);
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
            DoDragDrop(new OnlineData(ents.Select(e => new OnlineData.Src(PathOf(e), e.IsDir, e.Time, e.Size)).ToList()), DragDropEffects.Copy | DragDropEffects.Move);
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
        if (_of == null && e.Button == MouseButtons.Left && !OnBar(e.Location) && !(Tiles && OnBadge(e.Location)) && (Tiles ? TileAt(e.Location) : RowAt(e.Y)) is var i && i >= 0 && i < _items.Count) Open(_items[i]);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_levelDrag)
        {
            if (e.Button != MouseButtons.Left || _of == null) _levelDrag = false;
            else { DragLevels(e.Location); return; }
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
        if (Tiles && TileAt(e.Location) is var th && th != _tileHover) { _tileHover = th; Invalidate(); }
        if (_dragItem is { } di && e.Button == MouseButtons.Left)
        {
            var ds = SystemInformation.DragSize;
            if (Math.Abs(e.X - _dragFrom.X) >= ds.Width || Math.Abs(e.Y - _dragFrom.Y) >= ds.Height) { _dragItem = null; DragOut(di); return; }
        }
        if (_dragThumb)
        {
            if (Tiles) Grid.Drag(_dragTop, e.Y - _dragY, RowsHeight, Px(28)); else _view.Drag(_dragTop, e.Y - _dragY, RowsHeight, Px(28));
            Invalidate(); return;
        }
        int hc = -1, hb = -1, hi = 0;
        bool ha = false;
        if (e.Y < _barH)
        {
            hb = ButtonAt(e.Location);
            ha = _rAddr.Contains(e.Location);
            if (ha && (_search || _path.Length > 0)) hi = _search ? (Array.FindIndex(_rOpt, r => r.Contains(e.Location)) is var oi and >= 0 ? 11 + oi : 0) : _rCopy.Contains(e.Location) ? 1 : 0;
            if (hb < 0 && hi == 0) for (int i = 0; i < _crumbs.Count; i++) if (_crumbs[i].R.Contains(e.Location)) { hc = i; break; }
        }
        bool ht = e.Y >= RowsTop && e.X >= Width - Px(18) && !ThumbRect().IsEmpty;
        bool hp = _rProps.Contains(e.Location);
        if (hp != _hoverProps) { _hoverProps = hp; Invalidate(); }
        UpdateTip(hb, hi, ha, hc);
        string hh = HeaderAt(e.Location);
        if (hh != _hoverHdr) { _hoverHdr = hh; Invalidate(); }
        if (hc != _hoverCrumb || hb != _hoverBtn || ht != _hoverThumb || ha != _hoverAddr || hi != _hoverIcon)
        { _hoverCrumb = hc; _hoverBtn = hb; _hoverThumb = ht; _hoverAddr = ha; _hoverIcon = hi; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_of != null) HoverView(new Point(-1, -1));
        if (_hoverProps) { _hoverProps = false; Invalidate(); }
        if (_hoverHdr.Length > 0) { _hoverHdr = ""; Invalidate(); }
        if (_tileHover != -1) { _tileHover = -1; Invalidate(); }
        if (_hoverCrumb != -1 || _hoverBtn != -1 || _hoverThumb || _hoverAddr) { _hoverCrumb = -1; _hoverBtn = -1; _hoverThumb = false; _hoverAddr = false; _hoverIcon = 0; Invalidate(); }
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
