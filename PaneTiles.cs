using System.Drawing.Drawing2D;

namespace Twin;

// The tiles view of a panel: only the pictures and videos of the folder (or of the search results), as a gallery of thumbnails. The list holds just those while it
// is on (so marks, sorting, F5 / F6 / F8 and dragging work as they always do) and the folders are not shown, so nothing can be entered. Another place resets it
// (`Show`). By date they are ordered by the day they were taken, under the name of each month (PaneList.ByTaken). The layout is TileGrid's (rows of tiles that keep the shape of their picture; the sizes come from MediaSize), the thumbnails are Thumbnails' (loaded in the
// background, a few at a time, only what is on the screen).
internal sealed partial class PaneView
{
    public static int TileWish = 150;                  // the height of a row of tiles in pixels at 96 dpi (Ctrl + wheel), the same for every panel
    private bool _tiles => _list.Pictures;             // the list holds the pictures and videos, the rest is put aside (PaneList)
    private readonly TileGrid _grid = new();
    private int _tileHover = -1;
    private Rectangle _rView;                          // the button that switches the view
    private Font _iconsBig = null!;
    private bool _canTiles;      // is there something to show as tiles here (ViewSession.Button)
    private bool _dimBusy;                             // the sizes of pictures are being read
    private Rectangle _tileArea;                       // where tiles are drawn: what TextRenderer draws ignores the clip, so text only goes where it fits whole

    public bool Tiles => _tiles && !InZip && !_plain;      // (the plain list beside a view is a list)

    // Can the panel show tiles here: a folder (also online) or search results with at least one picture or video in it. Once on, it can always be left.
    // Kept as a value (UpdateCanTiles, told by PaneList.Changed): the view button slides in and out with it.
    public bool CanTiles => _canTiles;
    private ViewAction ViewDoes => ViewSession.Button(Tiles, _canTiles, Plain);
    private bool HasViewButton => ViewDoes != ViewAction.Nothing;
    private void UpdateCanTiles()
    {
        bool now = _tiles || !InZip && (InResults || _loc.Kind is LocationKind.Folder or LocationKind.Online) && _list.All.Any(e => e.Group != 0 || Media.Is(e));
        if (now == _canTiles) return;
        _canTiles = now; SyncFwd();
    }

    // The view button: what it does is ViewSession's rule.
    private void PressView() { if (HasViewButton) ToggleTiles(); }

    private string ViewGlyph => ViewDoes == ViewAction.Tiles ? "\uE80A" : "\uE8FD";

    private TileGrid Grid { get { _grid.Set(Width, RowsHeight, Px(TileWish), Px(6), Px(12), _items.Count, i => Thumbnails.Ratio(_items[i]), Px(20), InDuplicates ? i => _items[i].Group : null, _list.Months, _rowH); return _grid; } }

    private string ViewTip() => ViewDoes switch
    {
        ViewAction.Tiles => InDuplicates ? "Tiles (Ctrl + wheel changes their size)" : "Tiles: only the pictures and videos (Ctrl + wheel changes their size)",
        ViewAction.LeaveTiles => "Back to the list (Backspace)",
        _ => "",
    };

    // The tiles come only when the shapes of the pictures are known (a moment at most: what is not known by then is laid out again when it is),
    // otherwise the gallery would be drawn with squares and jump a moment later.
    public async void ToggleTiles()
    {
        if (PairTiles is { _lister: { } beside } g) { var leads = beside._own == null ? beside : g; EndPair(); leads.ToggleTiles(); return; }
        if (_tiles) { LeaveTiles(); SayView(); return; }
        if (!CanTiles || _entering) return;
        if (SizesToRead() is { } need)
        {
            _entering = true; string at = _path; bool results = InResults;
            using (Busy("Reading the sizes of the pictures…"))
                await Task.WhenAny(Thumbnails.Shared.ReadShapes(need), Task.Delay(1500));
            _entering = false;
            if (!PaneLocation.Same(at, _path) || results != InResults || IsDisposed) return;      // (the panel went elsewhere meanwhile; a refresh of the same folder is no reason to give up)
            SizesToRead();      // (what arrived meanwhile and is known already)
        }
        if (_plain) CloseFull();
        EnterTiles();
        SayView();
    }

    public PanelView View => Tiles ? PanelView.Tiles : PanelView.List;

    // A place that has its own view (a favorite) has arrived.
    private void Apply(PanelView view)
    {
        if (view == PanelView.Tiles && !_plain) ToggleTiles();      // (beside a preview ".." shows them)
    }

    // The view the user has switched to (not one that ends by itself), for whoever remembers it: a favorite does.
    public event Action<PaneView>? ViewSwitched;
    private void SayView() { if (!InResults) ViewSwitched?.Invoke(this); }
    private (string Path, PanelView View)? _wantView;      // the view the place being opened is to be shown in

    private bool _entering;      // the sizes are being read before the tiles are shown

    private void EnterTiles()
    {
        if (_tiles || !CanTiles) return;
        ForgetKept(); CancelEdit(false); _qs = "";
        _list.Pictures = true; _tileHover = -1;
        Relayout(); Grid.Center(_cursor); Invalidate();
    }

    // Back to the list: the whole listing at once, then a folder is read again.
    public void LeaveTiles()
    {
        if (!_tiles) return;
        CancelEdit(false); _ownTiles = false; _list.Pictures = false; _tileHover = -1; Thumbnails.Shared.OnScreen(this, []);
        _view.Keep(); Relayout(); Invalidate();
        if (!InResults) _nav.Refresh();
    }

    // The listing of a place that is read again: in tiles the known shapes are filled in at once, so the tiles do not jump.
    private List<Entry> Shape(string path, List<Entry> items)
    {
        if (_tiles) foreach (var e in items) if (Media.Is(e)) Thumbnails.Shared.Shape(e, PathOf(e));
        return WithUp(path, items);
    }

    private void ZoomTiles(int dir)
    {
        int now = Math.Clamp(TileWish + dir * 20, 90, 350);
        if (now == TileWish) return;
        TileWish = now; Grid.Reveal(_cursor); Invalidate();
    }

    // ---- keys ----
    // The sizes of the pictures and videos that are not known yet are read in the background (a few at a time); the tiles are laid out again as they arrive.
    private async void AskSizes()
    {
        if (_dimBusy || SizesToRead() is not { } need) return;
        _dimBusy = true;
        try { await Thumbnails.Shared.ReadShapes(need); }      // (Loaded is raised on the way: the tiles are drawn again)
        finally { _dimBusy = false; }
    }

    // The pictures and videos of the list whose shape is not known: what is known already (also from an earlier listing) is filled in on the way.
    private List<(Entry E, string Path)>? SizesToRead()
    {
        List<(Entry E, string Path)>? need = null;
        foreach (var e in _items) if (e.Width == 0 && Media.Is(e) && PathOf(e) is var p && !Thumbnails.Shared.Shape(e, p)) (need ??= new()).Add((e, p));
        return need;
    }

    private bool TileKey(Keys k, bool shift)
    {
        var g = Grid; int to;
        switch (k)
        {
            case Keys.Left: to = g.Before(_cursor); break;
            case Keys.Right: to = g.After(_cursor); break;
            case Keys.Up: to = g.Up(_cursor); break;
            case Keys.Down: to = g.Down(_cursor); break;
            case Keys.PageUp: to = g.Page(_cursor, -1); break;
            case Keys.PageDown: to = g.Page(_cursor, 1); break;
            case Keys.Back: if (shift) return false; if (_lister == null) ToggleTiles(); else if (_loc.Parent is { } up) Navigate(up, ".."); return true;      // (without the list beside there is no folder above: back to the list)
            default: return false;
        }
        if (shift) ShiftMove(to, false); else MoveTo(to);
        return true;
    }

    // ---- mouse ----
    private int TileAt(Point pt) => pt.Y < RowsTop || pt.Y >= RowsTop + RowsHeight ? -1 : Grid.At(pt.X, pt.Y - RowsTop);

    private Rectangle TileRect(int i) => TileRect(Grid, i);
    private Rectangle TileRect(TileGrid g, int i) { var r = g.RectOf(i); r.Y += RowsTop; return r; }

    private Rectangle BadgeOf(Rectangle tile) => new(tile.X + Px(8), tile.Y + Px(8), Px(22), Px(22));

    private bool OnBadge(Point pt) => TileAt(pt) is var i and >= 0 && Rectangle.Inflate(BadgeOf(TileRect(i)), Px(4), Px(4)).Contains(pt);

    private int BandOffset => Tiles ? Grid.Scroll : _top * _rowH;

    private void TileDown(MouseEventArgs e)
    {
        int idx = TileAt(e.Location);
        ContextOnItem = idx >= 0;
        if (idx < 0) { if (e.Button == MouseButtons.Left) BeginBand(e); return; }
        _qs = "";
        if (e.Button == MouseButtons.Left)
        {
            if (_list.Click(idx, (ModifierKeys & Keys.Control) != 0, (ModifierKeys & Keys.Shift) != 0, OnBadge(e.Location), e.Clicks) == PaneList.Clicked.Drag) { _dragItem = PathOf(_items[idx]); _dragFrom = e.Location; }
        }
        else if (e.Button == MouseButtons.Right) { _cursor = idx; ArmRightDrag(idx, e.Location); }
        Invalidate();
    }

    private void TileBand(Point p)
    {
        var g = Grid;
        if (p.Y < RowsTop) g.ScrollBy(-Px(30)); else if (p.Y >= RowsTop + RowsHeight) g.ScrollBy(Px(30));
        _bandX1 = Math.Clamp(p.X, 0, Width); _bandY1 = Math.Max(0, p.Y - RowsTop + g.Scroll);
        var hit = g.Touching(Rectangle.FromLTRB(Math.Min(_bandX0, _bandX1), Math.Min(_bandY0, _bandY1), Math.Max(_bandX0, _bandX1), Math.Max(_bandY0, _bandY1))).ToHashSet();
        _list.MarkBand(_bandKept, hit.Contains);
        if (hit.Count > 0) _cursor = hit.Max();
        Invalidate();
    }

    private void TileWheel(MouseEventArgs e)
    {
        if ((ModifierKeys & Keys.Control) != 0) { ZoomTiles(e.Delta > 0 ? 1 : -1); return; }
        var g = Grid; g.ScrollBy(-(int)Math.Round(e.Delta / 120.0 * (g.Wish + g.Gap) * 0.5));
        Invalidate();
    }

    // where the editor of a name goes: over the foot of the tile
    private Rectangle EditRect()
    {
        if (!Tiles) return new Rectangle(Px(30), RowY(_cursor), Math.Max(Px(120), _xNameEnd - Px(34)), _rowH);
        var r = TileRect(_cursor);
        return new Rectangle(r.X + Px(4), r.Bottom - Px(36), r.Width - Px(8), Px(30));
    }

    // ---- header: the sorting, as one segmented control ("Sort by" is its label, not one of its options) ----
    private static readonly (string Text, Col Col)[] Sorts = { ("Name", 0), ("Type", Col.Ext), ("Taken", Col.Date), ("Size", Col.Size) };
    private string SortName((string Text, Col Col) s) => s.Col == Col.Date && InDuplicates ? "Date" : s.Text;      // (duplicates are files of every kind: by their last change)

    private int _sortSeg;      // one width for all: nothing moves when the order changes
    private void SizeSorts() => _sortSeg = Sorts.Max(t => TextRenderer.MeasureText(t.Text, _small, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width) + Px(13) + Px(18);

    // The one threshold of a narrow panel, whatever it shows: the sorting of the tiles does not fit it. The address bar is a button then.
    private bool TooNarrow => Width < 2 * (Px(12) + Px(2)) + Sorts.Length * _sortSeg + Px(WideRoom);

    // The button at the right end of the sorting that enlarges the tiles with the list beside them, and back; empty = they cannot be.
    private const int WideRoom = 30;
    private Rectangle WideButton => Tiles && CanPair ?      // (beside the list it is in the header, as over any preview)
        new(Width - Px(8) - Px(26), _barH + (_hdrH - Px(24)) / 2, Px(26), Px(24)) : Rectangle.Empty;

    // the segments (each stands for a column of the list: the same click and hover code serves both); none in a narrow panel
    private List<(string Text, Col Col, Rectangle R)> TileChips()
    {
        if (TooNarrow) return [];
        int seg = _sortSeg, h = _hdrH - Px(12), y = _barH + (_hdrH - h) / 2, x = Width - Px(12) - Px(2) - (WideButton.IsEmpty ? 0 : Px(WideRoom)) - Sorts.Length * seg;
        return Sorts.Select((t, i) => (SortName(t), t.Col, new Rectangle(x + i * seg, y, seg, h))).ToList();
    }

    private void DrawTileHeader(Graphics g, Palette p)
    {
        const TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        int y = _barH;
        Gfx.Line(g, p.Stroke, Px(8), y + _hdrH - 1, Width - Px(8), y + _hdrH - 1);
        if (WideButton is { IsEmpty: false } wide)
        {
            if (_hover.Part == Part.Enlarge) Gfx.FillRound(g, p.Hover, wide, Px(5));
            Gfx.Glyph(g, EnlargeGlyph, _icons, wide, p.Text);
        }
        var chips = TileChips();
        if (chips.Count == 0) return;
        var frame = Rectangle.FromLTRB(chips[0].R.Left - Px(2), chips[0].R.Top - Px(2), chips[^1].R.Right + Px(2), chips[0].R.Bottom + Px(2));
        int lw = TextRenderer.MeasureText("Sort by", _small, Size.Empty, f).Width;
        if (frame.Left - Px(10) - lw >= Px(12)) TextRenderer.DrawText(g, "Sort by", _small, new Rectangle(frame.Left - Px(10) - lw, y, lw, _hdrH), p.Dim, Gfx.Cell);
        DrawSegments(g, p, chips.Select(c => (c.Text, c.R, SortKey == ColumnSet.SortKey(c.Col), _hover.IsHeader(c.Col))).ToList(), arrow: true);
    }

    // One control of several options (the order of the tiles, the filter of the plain list). arrow: the chosen one has the direction of the order behind its name.
    private void DrawSegments(Graphics g, Palette p, List<(string Text, Rectangle R, bool On, bool Hot)> parts, bool arrow)
    {
        const TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        var frame = Rectangle.FromLTRB(parts[0].R.Left - Px(2), parts[0].R.Top - Px(2), parts[^1].R.Right + Px(2), parts[0].R.Bottom + Px(2));
        Gfx.FillRound(g, p.Field, frame, Px(5));
        Gfx.StrokeRound(g, p.Stroke, frame, Px(5));
        foreach (var (t, r, on, hot) in parts)
        {
            Gfx.Toggle(g, r, Px(4), on, hot);
            int tw = TextRenderer.MeasureText(g, t, _small, Size.Empty, f).Width, aw = on && arrow ? Px(3) + Px(10) : 0;
            int sx = r.X + (r.Width - tw - aw) / 2;      // the name and its arrow, together in the middle
            TextRenderer.DrawText(g, t, _small, new Rectangle(sx, r.Y, tw + Px(1), r.Height), on ? p.AccentText : p.HeaderText, Gfx.Cell);
            if (on && arrow) Gfx.Glyph(g, SortDesc ? "\uE70D" : "\uE70E", _iconsSmall, new Rectangle(sx + tw + Px(3), r.Y, Px(10), r.Height), p.AccentText);
        }
    }

    // ---- the gallery ----
    private void DrawTiles(Graphics g, Palette p, Rectangle clip)
    {
        AskSizes();      // (first: what is known already shapes this picture)
        var grid = Grid; var area = _tileArea = new Rectangle(0, RowsTop, Width, RowsHeight);
        var (first, last) = grid.Visible();
        var shown = new List<(Entry, string, int)>();
        for (int i = first; i <= last; i++) { var tb = grid.RectOf(i); shown.Add((_items[i], PathOf(_items[i]), Math.Max(tb.Width, tb.Height))); }
        Thumbnails.Shared.OnScreen(this, shown);      // (before asking: what is not on the screen when its turn comes is not loaded)
        bool on = Active && !InBox;
        var oldSm = g.SmoothingMode; var oldIp = g.InterpolationMode;
        g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        foreach (var (a, b) in grid.Runs(first, last))      // the files of one group lie on one card
        {
            var card = Rectangle.Inflate(Rectangle.Union(TileRect(grid, a), TileRect(grid, b)), Px(6), Px(6));
            if (card.IntersectsWith(area) && card.IntersectsWith(clip)) Gfx.FillRound(g, Theme.Blend(p.Back, p.Text, 0.14), card, Px(14));
        }
        for (int i = first; i <= last; i++)
        {
            var r = TileRect(grid, i);
            if (!r.IntersectsWith(area) || !r.IntersectsWith(clip)) continue;
            var it = _items[i]; string path = PathOf(it);
            DrawTile(g, p, r, it, Thumbnails.Shared.For(it, path, Math.Max(r.Width, r.Height), Use.Tile), i == _cursor, i == _tileHover, on);
        }
        g.SmoothingMode = oldSm; g.InterpolationMode = oldIp;
        foreach (var (name, y, pinned) in grid.Heads()) DrawTileMonth(g, p, name, RowsTop + y, pinned);
        if (_band) DrawBand(g, p);
        var tr = ThumbRect();
        if (!tr.IsEmpty) Gfx.FillRound(g, _dragThumb || _hover.Part == Part.Scrollbar ? p.ThumbHot : p.Thumb, tr, tr.Width / 2);
        if (_items.Count == 0) TextRenderer.DrawText(g, !InDuplicates ? "No pictures or videos" : _results!.Running ? "Looking for duplicate files…" : _results.Error ?? "No duplicate files", _font, area, p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    // The name of a month as in the plain list; pinned: over the tiles that have gone under it.
    private void DrawTileMonth(Graphics g, Palette p, string name, int y, bool pinned)
    {
        if (pinned) { using var b = new SolidBrush(p.Back); g.FillRectangle(b, 0, y, Width, _rowH); }
        if (name.Length > 0) DrawMonth(g, p, name, y, 0);
        else if (!pinned) Gfx.Line(g, p.Stroke, Px(12), y + _rowH / 2, Width - Px(12), y + _rowH / 2);      // (files without a date)
    }

    private void DrawTile(Graphics g, Palette p, Rectangle r, Entry it, Picture? pic, bool cursor, bool hover, bool on)
    {
        int rad = Px(10); bool copy = it.Group != 0;      // (a duplicate always says its name and folder)
        using var path = Gfx.Round(r, rad);
        using (var b = new SolidBrush(Theme.Blend(p.Field, p.Text, 0.03))) g.FillPath(b, path);
        if (pic != null)
        {
            pic.Fill(g, path, r);
        }
        else
        {
            var glyph = new Rectangle(r.X, r.Y + r.Height / 2 - Px(34), r.Width, Px(40)); var label = new Rectangle(r.X + Px(10), r.Y + r.Height / 2 + Px(8), r.Width - Px(20), Px(20));
            if (copy) glyph.Y = r.Y + Math.Max(0, r.Height - Px(8) - Px(40) - glyph.Height) / 2;
            if (_tileArea.Contains(glyph)) Gfx.Glyph(g, Media.IsVideo(it) ? "\uE714" : Media.Is(it) ? "\uE91B" : "\uE7C3", _iconsBig, glyph, p.Dim);
            if (!copy && _tileArea.Contains(label)) TextRenderer.DrawText(g, it.Name, _small, label, p.Dim, Gfx.Cell | TextFormatFlags.HorizontalCenter);
        }
        if (it.Sel) using (var b = new SolidBrush(Color.FromArgb(48, p.Accent))) g.FillPath(b, path);
        else if (hover) using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 22 : 16, Theme.Dark ? Color.White : Color.Black))) g.FillPath(b, path);

        if (it.Sel || cursor)
        {
            var col = it.Sel || on ? p.Accent : Theme.Blend(p.Stroke, p.Text, 0.35);
            using var pen = new Pen(col, it.Sel ? Px(3) : Px(2)) { Alignment = PenAlignment.Inset };
            g.DrawPath(pen, path);
        }

        // the mark for selecting: a ring on the tile under the mouse (or the cursor), a tick when it is selected
        var bd = BadgeOf(r);
        if (it.Sel)
        {
            using (var b = new SolidBrush(p.Accent)) g.FillEllipse(b, bd);
            if (_tileArea.Contains(bd)) Gfx.Glyph(g, "\uE73E", _icons, bd, Color.White);
        }
        else if (hover || cursor && on)
        {
            using (var b = new SolidBrush(Color.FromArgb(110, 0, 0, 0))) g.FillEllipse(b, bd);
            using var pen = new Pen(Color.FromArgb(225, 255, 255, 255), Math.Max(1.5f, Px(1.5f)));
            g.DrawEllipse(pen, bd.X + .75f, bd.Y + .75f, bd.Width - 1.5f, bd.Height - 1.5f);
        }

        var open = TileButton(r, hover ? _tileHover : cursor ? _cursor : -1);
        if (!open.IsEmpty && _tileArea.Contains(open))
        {
            using (var b = new SolidBrush(Color.FromArgb(_hover.Part == Part.Preview && hover ? 210 : 110, 0, 0, 0))) g.FillEllipse(b, open);
            Gfx.Glyph(g, PreviewGlyph, _icons, open, Color.White);
        }

        // a video: a small play mark in the corner
        if (pic != null && Media.IsVideo(it) && !(copy && !open.IsEmpty))
        {
            var pm = new Rectangle(r.Right - Px(8) - Px(24), copy ? r.Y + Px(8) : r.Bottom - Px(8) - Px(24), Px(24), Px(24));
            using (var b = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillEllipse(b, pm);
            if (_tileArea.Contains(pm)) Gfx.Glyph(g, "\uE768", _icons, new Rectangle(pm.X + Px(1), pm.Y, pm.Width, pm.Height), Color.White);
        }

        if (copy)
        {
            var box = new Rectangle(r.X + Px(6), r.Bottom - Px(6) - Px(38), r.Width - Px(12), Px(38)); var line = new Rectangle(box.X + Px(8), box.Y + Px(2), box.Width - Px(16), Px(17));
            Gfx.FillRound(g, Color.FromArgb(165, 0, 0, 0), box, Px(7));
            if (!_tileArea.Contains(box)) return;
            TextRenderer.DrawText(g, it.Name, _small, line, Color.White, Gfx.Cell | TextFormatFlags.HorizontalCenter);
            line.Y += Px(17);
            TextRenderer.DrawText(g, it.Folder is { Length: > 0 } f ? f : PaneLocation.TitleOf(_path), _small, line, Color.FromArgb(200, 200, 200), Gfx.Cell | TextFormatFlags.HorizontalCenter | TextFormatFlags.PathEllipsis);
            return;
        }
        // the name, on a small dark pill (a tile without a picture shows it in the middle already)
        if (pic != null && (hover || cursor && on))
        {
            const TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            int tw = TextRenderer.MeasureText(g, it.Name, _small, Size.Empty, f).Width, ph = Px(24), pw = Math.Min(r.Width - Px(16), tw + Px(20));
            var pill = new Rectangle(r.X + (r.Width - pw) / 2, r.Bottom - Px(8) - ph, pw, ph);
            Gfx.FillRound(g, Color.FromArgb(165, 0, 0, 0), pill, Px(7));
            if (_tileArea.Contains(pill)) TextRenderer.DrawText(g, it.Name, _small, Rectangle.Inflate(pill, -Px(8), 0), Color.White, Gfx.Cell | TextFormatFlags.HorizontalCenter);
        }
    }
}
