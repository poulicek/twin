using System.Drawing.Drawing2D;
using System.Text;

namespace Twin;

// PaneView: drawing (address row, header, rows, badges, status line).
internal sealed partial class PaneView
{
    // ---- painting -----------------------------------------------------------------------------------------------
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; var p = Theme.P;
        if (Fit().Shown != _layout.Shown || Gutter != _gutter || TooNarrow != Narrow) Relayout();
        SyncFull();
        if (DrawBusyOnly(g, p, e.ClipRectangle)) return;
        using (var b = new SolidBrush(p.Surround)) g.FillRectangle(b, e.ClipRectangle);
        var card = new Rectangle(0, 0, Width, Height);
        using var cardPath = Gfx.Round(new RectangleF(0, 0, Width, Height), _radius);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var b = new SolidBrush(p.Back)) g.FillPath(b, cardPath);
        g.SmoothingMode = SmoothingMode.Default;
        var state = g.Save();
        g.SetClip(cardPath, CombineMode.Intersect);
        if (DrawFull(g, p)) DrawBusy(g, p);
        else
        {
            DrawBar(g, p);
            DrawHeader(g, p);
            DrawRows(g, p, e.ClipRectangle);
            DrawBusyNote(g, p);
            DrawDropMark(g, p);
            DrawStatus(g, p);
            DrawBusy(g, p);
        }
        if (_edit.Visible && _renaming)
        {
            Gfx.FillRound(g, p.Field, _editBox, Px(5));
            Gfx.StrokeRound(g, p.Accent, _editBox, Px(5));
        }
        g.Restore(state);
        Gfx.StrokeRound(g, Active ? Theme.Blend(p.Stroke, p.Accent, 0.55) : p.Stroke, card, _radius);
    }

    private void DrawNav(Graphics g, Palette p, Rectangle r, string glyph, bool enabled, Part part, double alpha = 1)
    {
        if (Lit(part) && enabled && alpha >= 0.99) Gfx.FillRound(g, p.Hover, r, Px(5));
        var col = enabled ? p.Text : Theme.Blend(p.Dim, p.Back, 0.55);
        if (alpha < 0.99) col = Color.FromArgb((int)(255 * alpha), col);
        Gfx.Glyph(g, glyph, _icons, r, col);
    }

    private void DrawBar(Graphics g, Palette p)
    {
        if (_lister != null) { _crumbs.Clear(); DrawViewHead(g, p, PaneLocation.TitleOf(_path), false); return; }
        if (!Covered && !Narrow) DrawNav(g, p, _rBack, "", Past.Back.Count > 0 || _search, Part.Back);
        if (_fwdT > 0.02 && _row.Forward && !Covered) DrawNav(g, p, _rFwd, "", true, Part.Forward, _fwdT * _fwdT);

        if (_viewT > 0.02 && !Covered)      // ViewSwitch: to tiles or back to the list; it slides in like the forward button
        {
            DrawNav(g, p, _rView, ViewGlyph, true, Part.View, _viewT * _viewT);
        }
        var box = _rAddr;
        Gfx.FillRound(g, p.Field, box, Px(6));
        Gfx.StrokeRound(g, p.Stroke, box, Px(6));
        if (Active)
        {
            var st = g.Save();
            using (var gp = Gfx.Round(box, Px(6))) g.SetClip(gp, CombineMode.Intersect);
            using var b = new SolidBrush(p.Accent);
            g.FillRectangle(b, box.X, box.Bottom - Px(2), box.Width, Px(2));
            g.Restore(st);
        }

        _crumbs.Clear();
        if (_search) { DrawSearchBar(g, p); return; }
        if (_edit.Visible && !_renaming) return;
        if (_slide < 1)      // only the part that changed animates, in place (see SlideFrom)
        {
            bool both = _slideOld > _slideCommon && _slideNew > _slideCommon;
            double eOut = SplitGlide.Ease(both ? Math.Min(1, _slide * 2) : _slide), eIn = SplitGlide.Ease(both ? Math.Max(0, _slide * 2 - 1) : _slide);
            var stc = g.Save();
            g.SetClip(new Rectangle(box.X + Px(2), box.Y + Px(2), _crumbEnd - box.X - Px(2), box.Height - Px(4)), CombineMode.Intersect);
            DrawCrumbRow(g, p, box, _slideFrom, false, _slideCommon, 2, eOut);
            DrawCrumbRow(g, p, box, _loc, true, _slideCommon, 1, eIn);
            g.Restore(stc);
        }
        else DrawCrumbRow(g, p, box, _loc, true, 0, 0, 1);

        // right end of the address bar: the copy-path button while the mouse is over the bar, else a house for the home folder or a filled star for a favourite
        if (Narrow) return;      // (no room for it)
        if (_path.Length > 0 && _hover.Address)
        {
            if (_hover.Part == Part.Copy) Gfx.FillRound(g, p.Hover, Rectangle.Inflate(_rCopy, -Px(1), -Px(4)), Px(4));
            Gfx.Glyph(g, "", _icons, _rCopy, p.Text);
        }
        else if (_path.Length > 0 && IsHomePath?.Invoke(_path) == true) Gfx.Glyph(g, "\uE80F", _icons, _rCopy, p.AccentText);      // the home folder: a house
        else if (_path.Length > 0 && IsFavorite?.Invoke(_path) == true) Gfx.Glyph(g, "", _icons, _rCopy, p.AccentText);
    }
    // The path of the address bar. `common` crumbs are the same before and after a change; mode 0 = at rest, 1 = the new path (its part after the common crumbs
    // is uncovered from the left), 2 = the old path (only that part: it is covered from the right); e = 0..1 how far. `live` = hover, click targets.
    // Inside an archive there is no folder on the disk to ask: the archive file's own icon (the one its row shows).
    private static Bitmap? ZipIcon(string zipFile) { var e = new Entry(); e.Rename(System.IO.Path.GetFileName(zipFile)); return ShellIcons.Get(e, zipFile); }

    private void DrawCrumbRow(Graphics g, Palette p, Rectangle box, PaneLocation loc, bool live, int common, int mode, double e)
    {
        string path = loc.Path; bool online = loc.Kind == LocationKind.Online;
        var parts = loc.Crumbs();
        const TextFormatFlags mf = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        int sep = Px(16), pad = Px(7), ch = Px(22);
        int left = box.X + Px(9), iconX = left;
        left += _icon + Px(6);
        int limit = _crumbEnd - Px(2);
        var widths = parts.Select(t => TextRenderer.MeasureText(g, t.Label, _font, Size.Empty, mf).Width + 2 * pad).ToList();
        var row = CrumbLayout.Fit(widths, left, limit, sep, Px(24), Px(24), Narrow);      // (the layout and the wipe are numbers: CrumbLayout)
        int start = row.Start, cy = box.Y + (box.Height - ch) / 2;
        var cut = row.CutX >= 0 ? new Rectangle(row.CutX, cy, Px(24), ch) : Rectangle.Empty;       // the "..." button
        var rs = new Rectangle[parts.Count];
        for (int i = start; i < parts.Count; i++) rs[i] = new Rectangle(row.X[i], cy, row.W[i], ch);
        // what moves: everything from crumb `first` on (with the icon when nothing is common)
        int first = Math.Max(common, start);
        bool all = mode != 0 && common <= 0;
        // Only the uncovered slice of the part that changes is drawn: a clip, which TextRenderer obeys only with PreserveGraphicsClipping.
        int soft = Px(18);      // the soft edge of the wipe; it travels past the end so the last letters are uncovered gently too
        var (x0, tailW, shownW) = CrumbLayout.Wipe(row, parts.Count, common, mode, e, box.X + Px(2), sep, soft, _crumbEnd);      // new part: uncovered from the left; old part: covered from the right
        int by = box.Y + Px(2), bh = box.Height - Px(4);
        bool wiping = mode != 0 && shownW > 0 && tailW > 0;
        if (mode == 2 && !wiping) return;      // nothing of the old part is left to show
        var shown = new Rectangle(x0, by, Math.Max(0, shownW), bh);
        const TextFormatFlags keepClip = TextFormatFlags.PreserveGraphicsClipping;
        const TextFormatFlags glyphF = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

        if (live && Lit(Part.Places)) Gfx.FillRound(g, p.Hover, _rPlaces, Px(5));
        // the folder's own icon (OneDrive, Downloads… have their own) instead of a separate cloud mark
        if (all ? wiping : mode != 2)
        {
            var sti = g.Save();
            if (all) g.SetClip(shown, CombineMode.Intersect);
            if (mode == 1 && !all && e <= 0) { path = _slideFrom.Path; online = _slideFrom.Kind == LocationKind.Online; }      // the icon changes when the new part starts to come
            bool favs = FavoritesFolder.Is(path);
            var ic = path.Length == 0 || online || favs ? null : ZipPath.Split(path) is { } inZip ? ZipIcon(inZip.Zip)
                : ShellIcons.Get(new Entry { IsDir = true, IsDrive = path.TrimEnd('\\').Length <= 2,
                Name = path, Stem = path, Attr = FileAttributes.System }, path);     // System: always load this folder's own icon
            if (ic != null) g.DrawImage(ic, new Rectangle(iconX, box.Y + (box.Height - _icon) / 2, _icon, _icon));
            else if (path.Length == 0 || online || favs) TextRenderer.DrawText(g, OnlinePath.IsDevice(path) ? "\uE722" : online ? "\uE753" : favs ? "\uE735" : "\uE7F4", _icons, new Rectangle(iconX, box.Y, _icon, box.Height), p.Dim, glyphF | keepClip);
            g.Restore(sti);
        }
        if (Narrow && limit - left < Px(24)) return;      // (beside the view button in the narrowest panel: no room for a letter)
        if (row.CutX >= 0 && mode != 2)
        {
            if (live && _hover.IsCrumb(_crumbs.Count)) Gfx.FillRound(g, p.Hover, cut, Px(4));
            Gfx.Glyph(g, "\uE712", _icons, cut, p.Dim);
            if (live) _crumbs.Add((cut, parts[start - 1].Path, Native.Plain(parts[start - 1].Path)));
        }
        for (int i = start; i < parts.Count; i++)
        {
            bool moves = mode != 0 && i >= first;
            if (moves && !wiping) continue;      // not uncovered yet
            if (mode == 2 && !moves) continue;
            Color c = i == parts.Count - 1 ? p.Text : p.Dim;
            if (mode == 1 && i == first - 1 && _slideOld == first != (_slideNew == first))      // the crumb where old and new meet: it becomes / stops being the last one
                c = _slideNew == first ? Theme.Blend(p.Dim, p.Text, e) : Theme.Blend(p.Text, p.Dim, e);
            var st = g.Save();
            if (moves) g.SetClip(shown, CombineMode.Intersect);
            if (i > start) TextRenderer.DrawText(g, "\uE76C", _iconsSmall, new Rectangle(rs[i].X - sep, cy, sep, ch), p.Dim, glyphF | keepClip);
            var r = rs[i];
            if (live && !moves && _hover.IsCrumb(_crumbs.Count)) Gfx.FillRound(g, p.Hover, r, Px(4));
            TextRenderer.DrawText(g, parts[i].Label, _font, Rectangle.Inflate(r, -pad, 0), c, Gfx.Cell | keepClip);
            g.Restore(st);
            if (live) _crumbs.Add((r, parts[i].Path, r.Width < widths[i] ? parts[i].Label : ""));
        }
        if (wiping && shownW < tailW + soft)      // the soft edge: the field colour fades in over the last `soft` pixels of what is uncovered
        {
            var st = g.Save();
            g.SetClip(shown, CombineMode.Intersect);
            var fr = new Rectangle(x0 + shownW - soft, by, soft, bh);
            using (var lb = new LinearGradientBrush(new Rectangle(fr.X - 1, fr.Y, fr.Width + 2, fr.Height), Color.FromArgb(0, p.Field), p.Field, LinearGradientMode.Horizontal))
                g.FillRectangle(lb, fr);
            g.Restore(st);
        }
    }

    private void DrawHeader(Graphics g, Palette p)
    {
        if (Tiles) { DrawTileHeader(g, p); return; }
        int y = _barH;
        if (Plain) { DrawFilter(g, p); return; }
        Gfx.Line(g, p.Stroke, Px(8), y + _hdrH - 1, Width - Px(8), y + _hdrH - 1);
        void H(string t, int x, int w, Col col)              // titles are always left-aligned
        {
            if (w <= Px(14)) return;
            var key = ColumnSet.SortKey(col);
            if (_hover.IsHeader(col)) Gfx.FillRound(g, p.Hover, new Rectangle(x + Px(2), y + Px(4), w - Px(4), _hdrH - Px(8)), Px(4));
            bool sorted = SortKey == key && key.Length > 0;
            var ink = sorted ? p.Text : p.HeaderText;
            int arrow = sorted ? Px(14) : 0;
            var r = new Rectangle(x + Px(6), y, Math.Max(0, w - Px(12) - arrow), _hdrH);
            TextRenderer.DrawText(g, t, _small, r, ink, Gfx.Cell);
            if (sorted)
            {
                int tw = TextRenderer.MeasureText(g, t, _small, Size.Empty, TextFormatFlags.NoPadding).Width;
                int ax = r.X + Math.Min(tw, r.Width) + Px(2);
                Gfx.Glyph(g, SortDesc ? "" : "", _iconsSmall, new Rectangle(ax, y, Px(12), _hdrH), p.HeaderText);
            }
        }
        H("Name", Px(26), _xNameEnd - Px(26), 0);
        if (ShowStatus) H("Status", _xStatus, _wStatus, Col.Status);
        if (ShowGit) H("Git", _xGit, _wGit, Col.Git);
        if (ShowPath) H("Path", _xPath, _wPath, Col.Path);
        if (ShowExt) H("Ext", _xExt, _wExt, Col.Ext);
        if (ShowSize) H("Size", _xSize, _wSize, Col.Size);
        if (ShowBytes) H("Bytes", _xBytes, _wBytes, Col.Bytes);
        if (ShowDate) H("Date", _xDate, _wDate, Col.Date);
        if (ShowTime) H("Time", _xTime, _wTime, Col.Time);
        if (ShowAttr) H("Attr", _xAttr, _wAttr, Col.Attr);
    }

    private void DrawRows(Graphics g, Palette p, Rectangle clip)
    {
        var area = new Rectangle(0, RowsTop, Width, RowsHeight);
        var st = g.Save();
        g.SetClip(Rectangle.Intersect(area, clip), CombineMode.Intersect);
        if (Tiles) { _previewRect = Rectangle.Empty; DrawTiles(g, p, clip); g.Restore(st); return; }
        bool on = Active && !InBox;
        var map = _list.Rows; string pinned = Pinned;
        for (int r = 0; r < VisRows; r++)
        {
            if (_top + r >= map.Count) break;
            int i = map.ItemAt(_top + r), y = RowsTop + r * _rowH;
            if (y + _rowH < clip.Top || y > clip.Bottom) continue;
            if ((r == 0 && pinned.Length > 0 ? pinned : i < 0 ? map.HeadingAt(_top + r) : "") is { Length: > 0 } month)
            {
                DrawMonth(g, p, month, y, _gutter);
                continue;
            }
            if (i < 0) { Gfx.Line(g, p.Stroke, Px(12), y + _rowH / 2, Width - Px(12) - _gutter, y + _rowH / 2); continue; }      // (files without a date)
            DrawRow(g, p, _items[i], i, y, on);      // (on = the list has the keys)
            if (i > 0 && !PlainList.ByCreation(_list.Filter) && _items[i].Group != _items[i - 1].Group) Gfx.Line(g, Theme.Blend(p.Stroke, p.Text, 0.25), Px(12), y, Width - Px(12) - _gutter, y);      // (another group of duplicates)
        }
        if (_band) DrawBand(g, p);
        var tr = ThumbRect();
        if (!tr.IsEmpty) Gfx.FillRound(g, _dragThumb || _hover.Part == Part.Scrollbar ? p.ThumbHot : p.Thumb, tr, tr.Width / 2);
        DrawPreview(g, p);
        g.Restore(st);
        if (_list.Offers) DrawAdd(g, p, on);
    }

    // The name of a month above its files (tiles are scrolled by pixels: it may be cut at the edge).
    private void DrawMonth(Graphics g, Palette p, string month, int y, int gutter) =>
        TextRenderer.DrawText(g, month, _small, new Rectangle(Px(12), y, Math.Max(0, Width - Px(24) - gutter), _rowH - Px(5)), p.Dim, TextFormatFlags.Bottom | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);

    private void DrawCursor(Graphics g, Palette p, Rectangle r, bool on)
    {
        if (!InBox) Gfx.FillRound(g, on ? p.CursorOn : p.CursorOff, r, Px(5));
        // hairline (always one device pixel, whatever the DPI) in a soft tone: crisp, not heavy
        Gfx.StrokeRound(g, on ? Theme.Blend(p.CursorOn, p.Accent, 0.28) : InBox ? Theme.Blend(p.CursorOn, p.Accent, 0.5) : Theme.Blend(p.CursorOff, p.Text, 0.07), r, Px(5), 1f);
    }

    private void DrawRow(Graphics g, Palette p, Entry it, int i, int y, bool on)
    {
        bool cur = i == _cursor;
        var rowR = new Rectangle(Px(6), y + 1, Width - Px(12) - _gutter, _rowH - 2);
        if (cur) DrawCursor(g, p, rowR, on);
        else if (it.Sel) Gfx.FillRound(g, Theme.Blend(p.Back, p.SelText, 0.10), rowR, Px(5));

        var fg = it.Sel ? p.SelText : it.Hidden ? p.Dim : p.Text;
        int ix = Px(12), iy = y + (_rowH - _icon) / 2;
        var ir = new Rectangle(ix, iy, _icon, _icon);
        if (it.IsUp) Gfx.Glyph(g, "", _icons, ir, p.Accent);
        else
        {
            var bmp = ShellIcons.Get(it, it.IsNew ? "" : PathOf(it));
            if (bmp != null)
            {
                var old = g.InterpolationMode; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(bmp, ir); g.InterpolationMode = old;
            }
            var cl = CloudOf(it);
            if (cl != Cloud.None && !ShowStatus) { int bd = Px(11); DrawBadge(g, p, new Rectangle(ir.Right - bd + Px(3), ir.Bottom - bd + Px(3), bd, bd), cl); }
        }
        int tx = ix + _icon + Px(8);
        bool inSearch = InResults && it.Folder != null && !Plain;      // results: whole name + dim folder, the Ext column makes room (a plain list shows names only)
        string shown = it.IsDir ? (it.IsDrive ? it.Stem : it.Name) : (Plain || ShowExt && !inSearch ? it.Stem : it.Name);     // no Ext column: show the whole file name (of a plain list the status line says the type)
        int nameEnd = inSearch && !ShowPath ? _xSize - Px(8) : _xNameEnd - Px(2);
        if (RowButton(i) is { IsEmpty: false } open)
        {
            bool lit = _hover.Part == Part.Preview && i == _rowHover;
            if (lit) { Gfx.FillRound(g, p.Field, open, Px(5)); Gfx.StrokeRound(g, p.Stroke, open, Px(5)); }
            Gfx.Glyph(g, PreviewGlyph, _icons, open, lit ? p.AccentText : i == _rowHover ? p.Text : p.Dim);
            nameEnd = Math.Min(nameEnd, open.Left - Px(4));
        }
        // quick search (type a name): the typed part is marked on the cursor row and a caret follows it, like Salamander
        int caretX = -1;
        if (cur && _qs.Length > 0 && it.Name.StartsWith(_qs, Search.Same))
        {
            var pre = shown.Substring(0, Math.Min(_qs.Length, shown.Length));
            int pw = NameText.Width(g, pre, _font);
            if (_qs.Length > shown.Length) pw += Px(2);
            Gfx.FillRound(g, Theme.Blend(p.CursorOn, p.Accent, 0.55), new Rectangle(tx - Px(1), y + Px(4), pw + Px(2), _rowH - Px(8)), Px(3));
            caretX = tx + pw;
        }
        NameText.Draw(g, shown, _font, new Rectangle(tx, y, Math.Max(0, nameEnd - tx), _rowH), fg);      // (digits of one width: names line up)
        if (caretX >= 0) { using var cb = new SolidBrush(p.Text); g.FillRectangle(cb, caretX + Px(1), y + Px(5), Math.Max(1, Px(1)), _rowH - Px(10)); }
        if (it.Target is { } to)
        {
            if (ShowPath) TextRenderer.DrawText(g, to, _small, new Rectangle(_xPath + Px(6), y, _wPath - Px(10), _rowH), p.Dim, Gfx.Cell | TextFormatFlags.PathEllipsis);
            if (it.Number <= 9)
            {
                int at = tx + NameText.Width(g, shown, _font) + Px(10), room = nameEnd - at - Px(2);
                if (room > Px(30)) TextRenderer.DrawText(g, Commands.JumpKey(Jump.Favorite, it.Number), _small, new Rectangle(at, y, room, _rowH), p.Dim, Gfx.Cell);
            }
        }
        else if (ShowPath && inSearch) { if (it.Folder is { Length: > 0 } pf) TextRenderer.DrawText(g, pf, _small, new Rectangle(_xPath + Px(6), y, _wPath - Px(10), _rowH), p.Dim, Gfx.Cell | TextFormatFlags.PathEllipsis); }
        else if (inSearch && it.Folder is { Length: > 0 } fl)
        {
            int nw = NameText.Width(g, shown, _font);
            int fx = tx + nw + Px(10), fw = nameEnd - fx - Px(2);
            if (fw > Px(30)) TextRenderer.DrawText(g, fl, _small, new Rectangle(fx, y, fw, _rowH), p.Dim, Gfx.Cell);
        }
        if (ShowStatus && !it.IsUp && !it.IsDrive && !it.IsNew && CloudOf(it) is var sc && sc != Cloud.None)
        {
            int sd = Px(12);
            DrawBadge(g, p, new Rectangle(_xStatus + Px(8), y + (_rowH - sd) / 2, sd, sd), sc, false);
        }
        if (ShowGit && GitMarkOf(it) is var gm && gm != GitMark.None)
        {
            int gd = Px(12);
            DrawGitMark(g, p, new Rectangle(_xGit + Px(8), y + (_rowH - gd) / 2, gd, gd), gm);
        }
        if (ShowExt && it.Ext.Length > 0 && !inSearch)
            TextRenderer.DrawText(g, it.Ext, _small, new Rectangle(_xExt + Px(6), y, _wExt - Px(8), _rowH), it.Sel ? fg : p.Dim, Gfx.Cell);
        var sizeColor = it.IsDir && it.DirSize < 0 && !it.IsDrive ? p.Dim : fg;
        if (ShowSize) TextRenderer.DrawText(g, ColumnSet.SizeText(it, false), _small, new Rectangle(_xSize, y, _wSize - Px(8), _rowH), sizeColor, Gfx.Cell | TextFormatFlags.Right);
        if (ShowBytes) TextRenderer.DrawText(g, ColumnSet.SizeText(it, true), _small, new Rectangle(_xBytes, y, _wBytes - Px(8), _rowH), sizeColor, Gfx.Cell | TextFormatFlags.Right);
        if (!it.IsUp && !it.IsDrive && !it.IsNew)
        {
            var sub = it.Sel ? fg : p.Dim;
            if (ShowDate && it.Time != default) TextRenderer.DrawText(g, it.Time.ToString("d MMM yyyy"), _small, new Rectangle(_xDate + Px(6), y, _wDate - Px(6), _rowH), sub, Gfx.Cell);
            if (ShowTime && it.Time != default) TextRenderer.DrawText(g, it.Time.ToString("HH:mm"), _small, new Rectangle(_xTime + Px(6), y, _wTime - Px(6), _rowH), sub, Gfx.Cell);
            if (ShowAttr) TextRenderer.DrawText(g, AttrText(it.Attr), _small, new Rectangle(_xAttr + Px(6), y, _wAttr - Px(6), _rowH), sub, Gfx.Cell);
        }
    }

    // OneDrive status on the file icon: cloud = online only, ring + tick = on this device, filled tick = always keep.
    private void DrawBadge(Graphics g, Palette p, Rectangle r, Cloud c, bool halo = true)
    {
        var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
        if (halo) { using var hb = new SolidBrush(p.Back); g.FillEllipse(hb, Rectangle.Inflate(r, Px(1), Px(1))); }
        if (c == Cloud.Online)
        {
            g.SmoothingMode = old;
            using var f = Ui.IconFont(r.Width * 1.15f);
            Gfx.Glyph(g, "", f, Rectangle.Inflate(r, Px(2), Px(2)), p.Blue);
            return;
        }
        if (c == Cloud.Syncing)
        {
            using var pen = new Pen(p.Blue, Math.Max(1.4f, Px(1) * 1.4f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            var ring = new RectangleF(r.X + r.Width * .12f, r.Y + r.Height * .12f, r.Width * .76f, r.Height * .76f);
            g.DrawArc(pen, ring, 200, 130); g.DrawArc(pen, ring, 20, 130);
            using var hb = new SolidBrush(p.Blue); float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, u = r.Width / 10f;
            g.FillPolygon(hb, new[] { new PointF(cx + 3.6f * u, cy - 1.2f * u), new PointF(cx + 4.6f * u, cy + 1.6f * u), new PointF(cx + 1.6f * u, cy + .6f * u) });
            g.FillPolygon(hb, new[] { new PointF(cx - 3.6f * u, cy + 1.2f * u), new PointF(cx - 4.6f * u, cy - 1.6f * u), new PointF(cx - 1.6f * u, cy - .6f * u) });
            g.SmoothingMode = old; return;
        }
        if (c == Cloud.Pinned) { using var b = new SolidBrush(p.Green); g.FillEllipse(b, r); }
        else { using var pen = new Pen(p.Green, Math.Max(1f, Px(1))); g.DrawEllipse(pen, r.X + .5f, r.Y + .5f, r.Width - 1, r.Height - 1); }
        using (var pen = new Pen(c == Cloud.Pinned ? Color.White : p.Green, Math.Max(1f, DeviceDpi / 96f * 1.2f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, u = r.Width / 10f;
            g.DrawLines(pen, new[] { new PointF(cx - 2.3f * u, cy + .1f * u), new PointF(cx - .6f * u, cy + 1.9f * u), new PointF(cx + 2.4f * u, cy - 1.8f * u) });
        }
        g.SmoothingMode = old;
    }

    private static string AttrText(FileAttributes a)
    {
        var sb = new StringBuilder(4);
        if ((a & FileAttributes.Archive) != 0) sb.Append('A');
        if ((a & FileAttributes.ReadOnly) != 0) sb.Append('R');
        if ((a & FileAttributes.Hidden) != 0) sb.Append('H');
        if ((a & FileAttributes.System) != 0) sb.Append('S');
        return sb.ToString();
    }

    private void DrawStatus(Graphics g, Palette p)
    {
        int y = Height - _statH;
        Gfx.Line(g, p.Stroke, Px(8), y, Width - Px(8), y);
        string text; Color col = p.Dim; bool isProps = false;
        if (_busy > 0) { text = _msg.Length > 0 ? _msg : _downloads.Count > 0 ? _downloads.Values.Last().Text : _busyText; col = p.AccentText; }
        else if (_msg.Length > 0) { text = _msg; col = p.SelText; }
        else if (_results is { } found) { text = SearchStatus(found); col = p.AccentText; }
        else if (_qs.Length > 0) { text = "Search: " + _qs; col = p.AccentText; }
        else
        {
            var sel = Summary(true);
            var all = Summary(false);
            if (sel.Files + sel.Dirs > 0) { text = $"{sel.Files + sel.Dirs} of {all.Files + all.Dirs} selected · {Native.FormatSize(sel.Size)}"; col = p.SelText; }
            else if (PropsLine() is { Length: > 0 } props) (text, isProps) = (props, true);      // the item under the cursor (on "..": the open folder)
            else if (Tiles) text = $"{Media.Count(_items)} · {Native.FormatSize(all.Size)}";
            else text = InFavorites ? $"{all.Dirs + all.Files} favorites" + (_filterText.Length > 0 ? $" · filter {_filterText}" : "") : _path.Length == 0 ? $"{_items.Count} drives" : $"{all.Files} files, {all.Dirs} folders · {Native.FormatSize(all.Size)}" + (_filterText.Length > 0 ? $" · filter {_filterText}" : "");
        }
        string right = _free >= 0 ? Native.FormatSize(_free) + " free" : "";
        if (Current is { } c && CloudOf(c) != Cloud.None && _msg.Length == 0)
            right = CloudText(CloudOf(c)) + (right.Length > 0 ? "  ·  " + right : "");
        if (_git != null && _msg.Length == 0 && !InResults && _git.Branch.Length > 0)
            right = "git " + _git.Summary + (_git.Changes > 0 ? $" · {_git.Changes} changed" : "") + (right.Length > 0 ? "  ·  " + right : "");
        if (Plain) right = "";      // (the type of the file is all it says there)
        int rw = right.Length > 0 ? Math.Min(Width / 2, TextRenderer.MeasureText(g, right, _small, Size.Empty, TextFormatFlags.NoPadding).Width + Px(4)) : 0;
        if (rw > 0) TextRenderer.DrawText(g, right, _small, new Rectangle(Width - Px(12) - rw, y, rw, _statH), p.Dim, Gfx.Cell | TextFormatFlags.Right);
        var room = new Rectangle(Px(12), y, Math.Max(0, Width - Px(28) - rw), _statH);
        PlaceProps(g, isProps ? text : "", room);
        if (_hover.Part == Part.Props && _propsClick) { Gfx.FillRound(g, p.Hover, _rProps, Px(4)); col = p.Text; }
        TextRenderer.DrawText(g, text, _small, room, col, Gfx.Cell);
    }
}
