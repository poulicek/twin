using System.Drawing.Drawing2D;

namespace Twin;

// PaneView: F3 over a file with a thumbnail, or a text or Markdown file: it, large, over the other panel, so the list with the cursor stays in sight; with one panel over this one
// (rules: FullView, the pictures: Thumbnails.Full, the text: TextView, a child control). The cursor is the picture shown; Esc, F3 or the × goes back, the arrows go from one such file to the next,
// over the others. For a thumbnail the file is never opened or downloaded; a text is read, and can be edited (PaneView.TextEdit).
internal sealed partial class PaneView
{
    public Func<PaneView?>? Across;      // the other panel when both are shown (set by the window)
    private PaneView? _viewer;           // the panel that shows the picture under this panel's cursor (the other one, or this one); null = closed
    private PaneView? _of;               // the panel whose picture this one shows; null = none
    private string _viewed = "";         // what the viewer was last asked to draw
    private Rectangle _rClose;
    private bool _hoverClose;
    private readonly object _fullOwner = new();      // what this view asks Thumbnails for (dropped when it has moved on)

    private TextView? _text;              // the text shown here in the picture's place (made at the first one)

    private FullKind KindOf(Entry? e) => e == null ? FullKind.None : FullView.KindOf(e, _loc, PathOf(e));
    private bool Takes(Entry? e) => KindOf(e) != FullKind.None;
    private TextView? ShownText => _text is { Visible: true } t ? t : null;

    private TextView MakeText()
    {
        var t = new TextView { Visible = false };
        t.Loaded += Invalidate;      // (the line count under it)
        t.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) _of?.EditText(); };
        Controls.Add(t);
        return t;
    }

    private void HideText() { if (_text == null) return; _text.Visible = false; _text.Clear(); }

    // F3. False when the cursor item has no thumbnail to show (the key then does what it usually does).
    public bool ToggleFull()
    {
        if (_viewer != null) { CloseFull(); return true; }
        if (!Takes(Current)) return false;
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
        _ = v.EndEdit(); v.HideText();
        v._tip.Hide(v); v._tipText = "";
        v.PlaceSearchBox(); v.Invalidate(); Invalidate();
    }

    // Whenever this panel is drawn: the view in the other one follows the cursor, and closes when there is no picture under it.
    private void SyncFull()
    {
        if (_viewer is not { } v) return;
        if (!Takes(Current) || v == this && (_edit.Visible || InBox)) { CloseFull(); return; }
        var it = Current!;
        if (v._editing.Length > 0 && v._editing != PathOf(it)) _ = v.EndEdit();      // (the cursor went on)
        string now = PathOf(it) + "|" + it.Time.Ticks + "|" + it.Size;
        if (v != this && now != _viewed) { _viewed = now; v.Invalidate(); }
    }

    // Shown in the other panel: taking that panel over (Tab, its own navigation) or hiding it ends the view.
    private void LeaveViewer() { if (_of != this) _of?.CloseFull(); }
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (!Visible) { LeaveViewer(); CloseFull(); } }

    private void StepFull(int by)
    {
        int to = FullView.Step(_items, _cursor, by, Takes);
        if (to == _cursor) return;
        MoveTo(to);
        if (KindOf(Current) == FullKind.Picture) Thumbnails.Shared.Urgent(Current!, PathOf(Current!));
    }

    // While the picture is shown the arrows lead through the pictures; over this panel the other keys that would move the hidden cursor do nothing.
    private bool FullKey(Keys keyData)
    {
        if ((keyData & (Keys.Control | Keys.Alt)) != 0) return false;
        switch (keyData & Keys.KeyCode)
        {
            case Keys.Escape: if ((keyData & Keys.Shift) != 0) return false; CloseFull(); return true;
            case Keys.Up: case Keys.Left: StepFull(-1); return true;
            case Keys.Down: case Keys.Right: StepFull(1); return true;
            // A shown text is scrolled by the page keys; Home and End only where the list they would move in is covered.
            case Keys.PageUp: case Keys.PageDown:
                if (_viewer!.ShownText is not { } text) return _viewer == this;
                text.Page((keyData & Keys.KeyCode) == Keys.PageUp ? -1 : 1); return true;
            case Keys.Home: case Keys.End:
                if (_viewer == this) ShownText?.ToEnd((keyData & Keys.KeyCode) == Keys.End);
                return _viewer == this;
            case Keys.Insert: case Keys.Space: return _viewer == this;
            default: return false;
        }
    }

    // Draws the picture of the panel `_of` instead of this panel; false = there is none to draw.
    private bool DrawFull(Graphics g, Palette p)
    {
        if (_of is not { } src) return false;
        if (!src.Takes(src.Current)) { src.CloseFull(); return false; }
        var it = src.Current!; string path = src.PathOf(it);
        var area = new Rectangle(Px(8), Px(8), Width - Px(16), Height - _statH - Px(16));
        var room = new Rectangle(0, Height - _statH, Width, _statH);
        Gfx.Line(g, p.Stroke, Px(8), room.Y, Width - Px(8), room.Y);
        if (src.KindOf(it) == FullKind.Text)
        {
            Thumbnails.Shared.OnScreen(_fullOwner, []);
            var t = _text ??= MakeText();
            var at = new Rectangle(Px(8), Px(8), Math.Max(0, Width - Px(22) - _btn), Math.Max(0, room.Y - Px(12)));      // (left of the ×)
            if (_editing == path)
            {
                _editor!.Bounds = at;
                DrawTextFoot(g, p, room, $"{it.Name}   ·   {_editor.Status}", _editor.Changed ? "Discard changes (Ctrl+Shift+Z)" : "");
            }
            else
            {
                t.Bounds = at; t.Visible = true;
                _ = t.Open(path, it.Time.Ticks + "|" + it.Size);
                DrawTextFoot(g, p, room, t.Info.Length > 0 ? $"{it.Name}   ·   {t.Info}" : it.Name, "Edit");
            }
            DrawClose(g, p);
            return true;
        }
        _ = EndEdit(); HideText(); _rAction = Rectangle.Empty;
        bool local = !OnlinePath.Is(path), media = Media.Is(it), sized = local && media && it.Width > 0;      // (a document has no size in pixels)
        string caption = sized ? $"{it.Name}   ·   {it.Width} × {it.Height}" : it.Name;
        TextRenderer.DrawText(g, caption, _small, Rectangle.Inflate(room, -Px(12), 0), p.Dim, Gfx.Cell | TextFormatFlags.HorizontalCenter);
        if (area.Width <= 0 || area.Height <= 0) return true;

        var near = new List<(Entry E, string Path)>();
        foreach (int by in new[] { 1, -1 }) if (FullView.Step(src._items, src._cursor, by, src.Takes) is var n && n != src._cursor) near.Add((src._items[n], src.PathOf(src._items[n])));
        near.RemoveAll(t => src.KindOf(t.E) == FullKind.Text);      // (a text has no picture to have ready)
        // A local picture's own size and orientation are read before its thumbnail is asked for, the neighbours' too: a thumbnail that arrives first
        // would pass for the picture's size.
        var unread = local ? near.Prepend((E: it, Path: path)).Where(t => t.E.Width == 0 && Media.Is(t.E)).ToList() : new();
        if (unread.Count > 0) _ = Thumbnails.Shared.ReadShapes(unread);
        near.RemoveAll(t => unread.Contains(t));
        var pic = local && media && it.Width == 0 ? null : Thumbnails.Shared.Full(_fullOwner, it, path, Math.Max(area.Width, area.Height), near);
        if (pic == null)
        {
            if (Thumbnails.Shared.Missing(it, path, Math.Max(area.Width, area.Height))) TextRenderer.DrawText(g, "No thumbnail", _font, area, p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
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

    // The × in the top right corner, over the picture.
    private void DrawClose(Graphics g, Palette p)
    {
        _rClose = new Rectangle(Width - Px(10) - _btn, Px(10), _btn, _btn);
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
