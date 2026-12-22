using System.Drawing.Drawing2D;

namespace Twin;

// PaneView: F3 over a picture: its thumbnail over the whole panel (rules: FullView, the pictures: Thumbnails.Full). The cursor is the picture shown;
// Esc or F3 goes back, the arrows go to the neighbouring pictures. The full file is never opened or downloaded.
internal sealed partial class PaneView
{
    private bool _full;
    private readonly object _fullOwner = new();      // what this view asks Thumbnails for (dropped when it has moved on)

    private bool Takes(Entry? e) => e != null && FullView.Takes(e, _loc, PathOf(e));

    // F3. False when the cursor item is no picture (the key then does what it usually does).
    public bool ToggleFull()
    {
        if (_full) { CloseFull(); return true; }
        if (!Takes(Current)) return false;
        _full = true; _qs = ""; _tip.Hide(this); PlaceSearchBox(); Invalidate();
        return true;
    }

    public void CloseFull()
    {
        if (!_full) return;
        _full = false;
        Thumbnails.Shared.OnScreen(_fullOwner, []);
        PlaceSearchBox(); EnsureVisible(); Invalidate();
    }

    private void StepFull(int by)
    {
        int to = FullView.Step(_items, _cursor, by, Takes);
        if (to == _cursor) return;
        MoveTo(to);
        Thumbnails.Shared.Urgent(Current!, PathOf(Current!));
    }

    // While the picture is shown the arrows lead through the pictures and the other keys that would move the hidden cursor do nothing.
    private bool FullKey(Keys keyData)
    {
        if ((keyData & (Keys.Control | Keys.Alt)) != 0) return false;
        switch (keyData & Keys.KeyCode)
        {
            case Keys.Escape: if ((keyData & Keys.Shift) != 0) return false; CloseFull(); return true;
            case Keys.Up: case Keys.Left: StepFull(-1); return true;
            case Keys.Down: case Keys.Right: StepFull(1); return true;
            case Keys.PageUp: case Keys.PageDown: case Keys.Home: case Keys.End: case Keys.Insert: case Keys.Space: return true;
            default: return false;
        }
    }

    // Draws the picture instead of the panel; false = there is none to draw (also: the view closed because the cursor item is none, or a name is being typed).
    private bool DrawFull(Graphics g, Palette p)
    {
        if (!_full) return false;
        if (_edit.Visible || InBox || !Takes(Current)) { CloseFull(); return false; }
        var it = Current!; string path = PathOf(it);
        var area = new Rectangle(Px(8), Px(8), Width - Px(16), Height - _statH - Px(16));
        var room = new Rectangle(0, Height - _statH, Width, _statH);
        Gfx.Line(g, p.Stroke, Px(8), room.Y, Width - Px(8), room.Y);
        string caption = it.Width > 0 && !OnlinePath.Is(path) ? $"{it.Name}   ·   {it.Width} × {it.Height}" : it.Name;
        TextRenderer.DrawText(g, caption, _small, Rectangle.Inflate(room, -Px(12), 0), p.Dim, Gfx.Cell | TextFormatFlags.HorizontalCenter);
        if (area.Width <= 0 || area.Height <= 0) return true;

        bool local = !OnlinePath.Is(path);
        var near = new List<(Entry E, string Path)>();
        foreach (int by in new[] { 1, -1 }) if (FullView.Step(_items, _cursor, by, Takes) is var n && n != _cursor) near.Add((_items[n], PathOf(_items[n])));
        // A local picture's own size and orientation are read before its thumbnail is asked for, the neighbours' too: a thumbnail that arrives first
        // would pass for the picture's size.
        var unread = local ? near.Prepend((E: it, Path: path)).Where(t => t.E.Width == 0).ToList() : new();
        if (unread.Count > 0) _ = Thumbnails.Shared.ReadShapes(unread);
        near.RemoveAll(t => unread.Contains(t));
        var pic = local && it.Width == 0 ? null : Thumbnails.Shared.Full(_fullOwner, it, path, Math.Max(area.Width, area.Height), near);
        if (pic == null) { Gfx.Glyph(g, "\uE91B", _iconsBig, area, p.Dim); return true; }

        double k = Math.Min((double)area.Width / pic.Width, (double)area.Height / pic.Height);
        if (local && it.Width > 0) k = Math.Min(k, Math.Max(1.0, (double)it.Width / pic.Width));      // (a small picture is not blown up beyond its own size)
        int w = Math.Max(1, (int)(pic.Width * k)), h = Math.Max(1, (int)(pic.Height * k));
        var old = g.InterpolationMode; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        DrawPicture(g, pic, new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
        g.InterpolationMode = old;
        return true;
    }
}
