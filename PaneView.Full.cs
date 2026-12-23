using System.Drawing.Drawing2D;

namespace Twin;

// PaneView: F3 over a file with a thumbnail, or a text or Markdown file: it, large, over the other panel, so the list with the cursor stays in sight; with one panel over this one
// (rules: FullView, the pictures: Thumbnails.Full, the text: PaneView.TextEdit). The cursor is the picture shown; Esc, F3 or the × goes back, the arrows and the other keys of the list go
// from item to item as usual (activated, for the zoom: PaneView.Zoom); a folder or a file with nothing to show leaves the view empty. For a thumbnail the file is never opened or downloaded; a text is read, and can be edited (PaneView.TextEdit).
internal sealed partial class PaneView
{
    public Func<PaneView?>? Across;      // the other panel when both are shown (set by the window)
    private PaneView? _viewer;           // the panel that shows the picture under this panel's cursor (the other one, or this one); null = closed
    private PaneView? _of;               // the panel whose picture this one shows; null = none
    private string _viewed = "";         // what the viewer was last asked to draw
    private enum ViewButton { None, Close, Find, Discard, ZoomOut, ZoomReset, ZoomIn }
    private Rectangle _rClose, _rFind;   // the buttons of the view's header (find: over a text)
    private ViewButton _hoverView;
    private readonly object _fullOwner = new();      // what this view asks Thumbnails for (dropped when it has moved on)

    private FullKind KindOf(Entry? e) => e == null ? FullKind.Empty : FullView.KindOf(e, _loc, PathOf(e));
    // F3. False when the cursor item has nothing to show (the key then does what it usually does).
    public bool ToggleFull()
    {
        if (_viewer != null) { CloseFull(); return true; }
        if (!FullView.Opens(KindOf(Current))) return false;
        var v = Across?.Invoke() ?? this;
        v.CloseFull(); v._of?.CloseFull(); v.CancelEdit(false);
        _viewer = v; v._of = this; _qs = ""; _viewed = "";
        _tip.Hide(this); v._tip.Hide(v); v.PlaceSearchBox(); Invalidate(); v.Invalidate();
        return true;
    }

    // Closes the view of this panel's picture, wherever it is shown.
    public void CloseFull()
    {
        if (_viewer is not { } v) return;
        _viewer = null; v._hoverView = ViewButton.None;
        bool keys = v != this && v.Focused;
        v._keyed = false; v._of = null; v.ResetPicture();
        if (keys) Focus();
        Thumbnails.Shared.OnScreen(v._fullOwner, []);
        _ = v.EndEdit();
        v._tip.Hide(v); v._tipText = "";
        v.PlaceSearchBox(); v.Invalidate(); Invalidate();
    }

    // Nothing to show any more, or the inline editor wants the place.
    private bool ViewOver => _viewer is { } v && (Current == null || v == this && (_edit.Visible || InBox));

    // Whenever this panel is drawn: the view in the other one follows the cursor, and closes when there is no item under it.
    private void SyncFull()
    {
        if (_viewer is not { } v) return;
        if (ViewOver) { BeginInvoke(() => { if (ViewOver) CloseFull(); }); return; }      // (closing saves and moves the keys: after the paint)
        if (Current == null) return;
        var it = Current!;
        string now = PathOf(it) + "|" + it.Time.Ticks + "|" + it.Size;
        if (now == _viewed) return;
        _viewed = now;
        v.ResetPicture();
        BeginInvoke(v.Follow);      // (files are opened and saved after the paint, not inside it)
        if (v != this) v.Invalidate();
    }

    // The viewer takes on the item under the cursor of the panel it shows: a text goes into the editor, anything else ends the one there.
    private void Follow()
    {
        if (_of is not { } src || src.Current is not { } it) return;
        var kind = src.KindOf(it);
        if (kind != FullKind.Picture) GiveKeysBack();      // (there the keys would have nothing to do, or a text would take the arrows)
        if (kind == FullKind.Text) ShowText(src.PathOf(it), StampOf(it));
        else _ = EndEdit();
        Invalidate();
    }

    // Shown in the other panel: taking that panel over (Tab, its own navigation) or hiding it ends the view.
    private void LeaveViewer() { if (_of != this) _of?.CloseFull(); }
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (!Visible) { LeaveViewer(); CloseFull(); } }

    private void StepFull(int by)
    {
        MoveTo(_cursor + by);
        if (KindOf(Current) == FullKind.Picture) Thumbnails.Shared.Urgent(Current!, PathOf(Current!));
    }

    // While the view is over the other panel the keys of the list work as usual (Shift + arrows mark, too); over this panel only the arrows move the hidden cursor.
    private bool FullKey(Keys keyData)
    {
        if ((keyData & (Keys.Control | Keys.Alt)) != 0) return false;
        if ((keyData & Keys.Shift) != 0 && _viewer != this && (keyData & Keys.KeyCode) is Keys.Up or Keys.Down) return false;
        switch (keyData & Keys.KeyCode)
        {
            case Keys.Escape: if ((keyData & Keys.Shift) != 0) return false; CloseFull(); return true;
            case Keys.Up: case Keys.Left: StepFull(-1); return true;
            case Keys.Down: case Keys.Right: StepFull(1); return true;
            // A shown text is scrolled by the page keys; Home and End only where the list they would move in is covered.
            case Keys.PageUp: case Keys.PageDown:
                if (!_viewer!.TextShown) return _viewer == this;
                _viewer._editor!.Page((keyData & Keys.KeyCode) == Keys.PageUp ? -1 : 1); return true;
            case Keys.Home: case Keys.End:
                if (_viewer == this && TextShown) _editor!.ScrollToEnd((keyData & Keys.KeyCode) == Keys.End);
                return _viewer == this;
            case Keys.Insert: case Keys.Space: return _viewer == this;
            default: return false;
        }
    }

    // Draws the picture of the panel `_of` instead of this panel; false = there is none to draw.
    private bool DrawFull(Graphics g, Palette p)
    {
        if (_of is not { } src) return false;
        if (src.Current is not { } it) { src.Invalidate(); return false; }      // (its next paint closes the view)
        string path = src.PathOf(it);
        var area = new Rectangle(Px(8), _barH + Px(8), Width - Px(16), Height - _barH - _statH - Px(16));
        var room = new Rectangle(0, Height - _statH, Width, _statH);
        Gfx.Line(g, p.Stroke, Px(8), room.Y, Width - Px(8), room.Y);
        var kind = src.KindOf(it);
        DrawViewHead(g, p, it.Name, kind == FullKind.Text);
        if (kind == FullKind.Text)
        {
            Thumbnails.Shared.OnScreen(_fullOwner, []);
            if (_editor != null) PlaceText();
            DrawTextFoot(g, p, DrawZoom(g, p, room), _editor?.Status ?? "", _editor?.Changed == true);
            return true;
        }
        _rDiscard = _rZoomOut = _rZoom = _rZoomIn = Rectangle.Empty;
        bool local = !OnlinePath.Is(path), media = Media.Is(it), sized = local && media && it.Width > 0;      // (a document has no size in pixels)
        if (sized) TextRenderer.DrawText(g, $"{it.Width} × {it.Height}", _small, Rectangle.FromLTRB(Px(16), room.Y, Width - Px(12), room.Bottom), p.Dim, Gfx.Cell);
        _picFit = Size.Empty;
        if (area.Width <= 0 || area.Height <= 0) return true;
        if (kind == FullKind.Empty)      // (nothing is asked for: the file may be one that reading would fetch)
        {
            Thumbnails.Shared.OnScreen(_fullOwner, []);
            DrawNothing(g, p, area);
            return true;
        }

        var near = new List<(Entry E, string Path)>();
        foreach (int n in new[] { src._cursor + 1, src._cursor - 1 }) if (n >= 0 && n < src._items.Count) near.Add((src._items[n], src.PathOf(src._items[n])));
        near.RemoveAll(t => src.KindOf(t.E) != FullKind.Picture);      // (only a picture is to be had ready)
        // A local picture's own size and orientation are read before its thumbnail is asked for, the neighbours' too: a thumbnail that arrives first
        // would pass for the picture's size.
        var unread = local ? near.Prepend((E: it, Path: path)).Where(t => t.E.Width == 0 && Media.Is(t.E)).ToList() : new();
        if (unread.Count > 0) _ = Thumbnails.Shared.ReadShapes(unread);
        near.RemoveAll(t => unread.Contains(t));
        int px = Math.Max(area.Width, area.Height) * _picZoom / 100;      // (enlarged, a larger thumbnail is asked for, up to the largest there is)
        if (_picZoom != ViewZoom.Normal) near.Clear();
        var pic = local && media && it.Width == 0 ? null : Thumbnails.Shared.Full(_fullOwner, it, path, px, near);
        if (pic == null)
        {
            if (Thumbnails.Shared.Missing(it, path, px)) DrawNothing(g, p, area);
            else Gfx.Glyph(g, "\uE91B", _iconsBig, area, p.Dim);
            return true;
        }

        double k = Math.Min((double)area.Width / pic.Width, (double)area.Height / pic.Height);
        if (sized) k = Math.Min(k, Math.Max(1.0, (double)it.Width / pic.Width));      // (a small picture is not blown up beyond its own size)
        (_picFit, _picView) = (new(Math.Max(1, (int)(pic.Width * k)), Math.Max(1, (int)(pic.Height * k))), area);
        DrawZoom(g, p, room);
        var clip = g.Save();
        g.SetClip(area, CombineMode.Intersect);
        var old = g.InterpolationMode; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        DrawPicture(g, pic, ViewZoom.Place(area, _picFit, _picZoom, _picAt));
        g.InterpolationMode = old;
        g.Restore(clip);
        return true;
    }

    private void DrawNothing(Graphics g, Palette p, Rectangle area) => TextRenderer.DrawText(g, "No thumbnail", _font, area, p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

    // The header, in the place of the list's address row: the item's name (the find bar lies over it while it is open), find and the ×, which always closes the view.
    private void DrawViewHead(Graphics g, Palette p, string name, bool text)
    {
        int top = (_barH - _btn) / 2;
        _rClose = new Rectangle(Width - Px(8) - _btn, top, _btn, _btn);
        _rFind = text ? new Rectangle(_rClose.X - Px(2) - _btn, top, _btn, _btn) : Rectangle.Empty;
        TextRenderer.DrawText(g, name, _font, Rectangle.FromLTRB(Px(16), top, (text ? _rFind : _rClose).Left - Px(6), top + _btn), p.Text, Gfx.Cell);
        Gfx.Line(g, p.Stroke, Px(8), _barH - 1, Width - Px(8), _barH - 1);
        if (text)
        {
            bool on = _editor?.Finds == true;
            if (on) Gfx.FillRound(g, Theme.Blend(p.Back, p.Accent, 0.22), _rFind, Px(5));
            else if (_hoverView == ViewButton.Find) Gfx.FillRound(g, p.Hover, _rFind, Px(5));
            Gfx.Glyph(g, "\uE721", _icons, _rFind, on ? p.AccentText : p.Text);
        }
        if (_hoverView == ViewButton.Close) Gfx.FillRound(g, p.Hover, _rClose, Px(5));
        Gfx.Glyph(g, "\uE8BB", _iconsSmall, _rClose, p.Text);
    }

    private ViewButton ViewButtonAt(Point at) => _rClose.Contains(at) ? ViewButton.Close : _rFind.Contains(at) ? ViewButton.Find : _rDiscard.Contains(at) ? ViewButton.Discard : ZoomButtonAt(at);

    // A click on a button of the view; false = there is none.
    private bool ClickView(Point at)
    {
        var b = ViewButtonAt(at);
        if (b != ViewButton.None) _tip.Hide(this);
        switch (b)
        {
            case ViewButton.Close: _of!.CloseFull(); return true;
            case ViewButton.Find: _editor?.ToggleFind(); return true;
            case ViewButton.Discard: _editor?.Discard(); _editor?.Focus(); return true;
            case ViewButton.ZoomOut or ViewButton.ZoomIn or ViewButton.ZoomReset: ClickZoom(b); break;
            default: return false;
        }
        HoverView(at);      // (at an end, or at 100%, it is no button any more)
        return true;
    }

    // The mouse over a panel that shows a view.
    private void HoverView(Point at)
    {
        var on = ViewButtonAt(at);
        if (on == _hoverView) return;
        _hoverView = on;
        _tipText = on switch
        {
            ViewButton.Close => ViewActive ? "Close preview" : "Close preview (Esc)",      // (once activated Esc goes back to the list first)
            ViewButton.Find => _editor?.Finds == true ? "Close find (Esc)" : "Find (Ctrl+F)",
            ViewButton.Discard => "Back to the text as it was opened (Ctrl+Shift+Z)",
            ViewButton.ZoomOut => ViewActive ? "Zoom out (Ctrl+−)" : "Zoom out",      // (in the list the keys have other meanings)
            ViewButton.ZoomIn => ViewActive ? "Zoom in (Ctrl++)" : "Zoom in",
            ViewButton.ZoomReset => ViewActive ? "Back to 100% (Ctrl+0)" : "Back to 100%",
            _ => "",
        };
        _tip.Hide(this); _tip.SetToolTip(this, _tipText.Length > 0 ? _tipText : null);
        Invalidate();
    }
}
