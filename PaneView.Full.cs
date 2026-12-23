using System.Drawing.Drawing2D;

namespace Twin;

// PaneView: F3 over a file with a thumbnail, or a text or Markdown file: it, large, over the other panel, so the list with the cursor stays in sight; with one panel over this one
// (rules: FullView, the pictures: Thumbnails.Full, the text: PaneView.TextEdit). The cursor is the picture shown; Esc, F3 or the × goes back, the arrows and the other keys of the list go
// from item to item as usual; a folder or a file with nothing to show leaves the view empty. For a thumbnail the file is never opened or downloaded; a text is read, and can be edited (PaneView.TextEdit).
internal sealed partial class PaneView
{
    public Func<PaneView?>? Across;      // the other panel when both are shown (set by the window)
    private PaneView? _viewer;           // the panel that shows the picture under this panel's cursor (the other one, or this one); null = closed
    private PaneView? _of;               // the panel whose picture this one shows; null = none
    private string _viewed = "";         // what the viewer was last asked to draw
    private Rectangle _rClose;
    private bool _hoverClose;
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
        _viewer = null; v._of = null; v._hoverClose = false;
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
        BeginInvoke(v.Follow);      // (files are opened and saved after the paint, not inside it)
        if (v != this) v.Invalidate();
    }

    // The viewer takes on the item under the cursor of the panel it shows: a text goes into the editor, anything else ends the one there.
    private void Follow()
    {
        if (_of is not { } src || src.Current is not { } it) return;
        if (src.KindOf(it) == FullKind.Text) ShowText(src.PathOf(it), StampOf(it));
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
        var area = new Rectangle(Px(8), Px(8), Width - Px(16), Height - _statH - Px(16));
        var room = new Rectangle(0, Height - _statH, Width, _statH);
        Gfx.Line(g, p.Stroke, Px(8), room.Y, Width - Px(8), room.Y);
        PlaceClose(room);
        var kind = src.KindOf(it);
        if (kind == FullKind.Text)
        {
            Thumbnails.Shared.OnScreen(_fullOwner, []);
            if (_editor != null) _editor.Bounds = TextBounds;
            DrawTextFoot(g, p, room, $"{it.Name}   ·   {_editor?.Status}", _editor?.Changed == true ? "Discard changes (Ctrl+Shift+Z)" : "");
            DrawClose(g, p);
            return true;
        }
        _rDiscard = Rectangle.Empty;
        bool local = !OnlinePath.Is(path), media = Media.Is(it), sized = local && media && it.Width > 0;      // (a document has no size in pixels)
        string caption = sized ? $"{it.Name}   ·   {it.Width} × {it.Height}" : it.Name;
        TextRenderer.DrawText(g, caption, _small, Rectangle.FromLTRB(Px(12), room.Y, _rClose.Left - Px(6), room.Bottom), p.Dim, Gfx.Cell);
        if (area.Width <= 0 || area.Height <= 0) return true;
        if (kind == FullKind.Empty)      // (nothing is asked for: the file may be one that reading would fetch)
        {
            Thumbnails.Shared.OnScreen(_fullOwner, []);
            DrawNothing(g, p, area);
            DrawClose(g, p); return true;
        }

        var near = new List<(Entry E, string Path)>();
        foreach (int n in new[] { src._cursor + 1, src._cursor - 1 }) if (n >= 0 && n < src._items.Count) near.Add((src._items[n], src.PathOf(src._items[n])));
        near.RemoveAll(t => src.KindOf(t.E) != FullKind.Picture);      // (only a picture is to be had ready)
        // A local picture's own size and orientation are read before its thumbnail is asked for, the neighbours' too: a thumbnail that arrives first
        // would pass for the picture's size.
        var unread = local ? near.Prepend((E: it, Path: path)).Where(t => t.E.Width == 0 && Media.Is(t.E)).ToList() : new();
        if (unread.Count > 0) _ = Thumbnails.Shared.ReadShapes(unread);
        near.RemoveAll(t => unread.Contains(t));
        var pic = local && media && it.Width == 0 ? null : Thumbnails.Shared.Full(_fullOwner, it, path, Math.Max(area.Width, area.Height), near);
        if (pic == null)
        {
            if (Thumbnails.Shared.Missing(it, path, Math.Max(area.Width, area.Height))) DrawNothing(g, p, area);
            else Gfx.Glyph(g, "\uE91B", _iconsBig, area, p.Dim);
            DrawClose(g, p); return true;
        }

        double k = Math.Min((double)area.Width / pic.Width, (double)area.Height / pic.Height);
        if (sized) k = Math.Min(k, Math.Max(1.0, (double)it.Width / pic.Width));      // (a small picture is not blown up beyond its own size)
        int w = Math.Max(1, (int)(pic.Width * k)), h = Math.Max(1, (int)(pic.Height * k));
        var old = g.InterpolationMode; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        DrawPicture(g, pic, new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
        g.InterpolationMode = old;
        DrawClose(g, p);
        return true;
    }

    private void DrawNothing(Graphics g, Palette p, Rectangle area) => TextRenderer.DrawText(g, "No thumbnail", _font, area, p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

    // The × at the right end of the status line, out of the way of the picture and of a text's scroll bar.
    private void PlaceClose(Rectangle room) => _rClose = new Rectangle(room.Right - Px(8) - (room.Height - Px(6)), room.Y + Px(3), room.Height - Px(6), room.Height - Px(6));

    private void DrawClose(Graphics g, Palette p)
    {
        Gfx.FillRound(g, _hoverClose ? Theme.Blend(p.Dialog, p.Text, 0.18) : Theme.Blend(p.Dialog, p.Text, 0.06), _rClose, Px(6));
        Gfx.StrokeRound(g, Theme.Blend(p.Stroke, p.Text, 0.14), _rClose, Px(6));
        Gfx.Glyph(g, "\uE8BB", _iconsSmall, _rClose, p.Text);
    }

    // The mouse over a panel that shows a picture.
    private void HoverClose(Point at)
    {
        bool on = _rClose.Contains(at);
        if (on == _hoverClose) return;
        _hoverClose = on; _tipText = on ? "Close (Esc)" : "";
        _tip.Hide(this); _tip.SetToolTip(this, on ? _tipText : null);
        Invalidate();
    }
}
