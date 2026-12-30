namespace Twin;

// The zoom at the right end of the foot of a view, in Twin and in Twinpad: smaller, the size (a click: 100%), larger. A part that would change nothing is no button.
// `now`: the size in percent. The host draws them and hands on its mouse. Rules: ViewZoom. Tests: tests/FootBarTests.cs.
internal sealed class ZoomBar(Func<int, int> px, Func<int> now)
{
    private const TextFormatFlags Middle = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
    private enum Part { None, Out, Size, In }

    private Rectangle _out, _size, _in;
    private Part _hover;

    public void Clear() => _out = _size = _in = Rectangle.Empty;

    // Returns the room left of them for the rest.
    public Rectangle Place(Rectangle room, Func<string, int> wide)
    {
        int top = room.Y + px(3), h = room.Height - px(6), w = wide($"{ViewZoom.Most}%") + 2 * px(6);
        _in = new(room.Right - px(8) - h, top, h, h);
        _size = new(_in.X - w, top, w, h);
        _out = new(_size.X - h, top, h, h);
        return Rectangle.FromLTRB(room.X, room.Y, _out.X, room.Bottom);
    }

    // Dimmed while the view is not the active one.
    public void Draw(Graphics g, Palette p, Font font, Font icons, bool active)
    {
        if (_in.IsEmpty) return;
        var off = Theme.Blend(p.Dim, p.Back, 0.55);      // (as Back with nowhere to go)
        Color Of(Part part, Rectangle r, Color idle, Color not)
        {
            if (Makes(part) == null) return not;
            if (_hover != part) return active ? idle : p.Dim;
            Gfx.FillRound(g, p.Hover, r, px(4));
            return p.Text;
        }
        Gfx.Glyph(g, "\uE738", icons, _out, Of(Part.Out, _out, p.Text, off));
        TextRenderer.DrawText(g, $"{now()}%", font, _size, Of(Part.Size, _size, p.AccentText, p.Dim), Middle);
        Gfx.Glyph(g, "\uE710", icons, _in, Of(Part.In, _in, p.Text, off));
    }

    // The size a part makes; null = no other than there is.
    private int? Makes(Part part)
    {
        int is_ = now(), to = part switch { Part.Out => ViewZoom.Step(is_, -1), Part.In => ViewZoom.Step(is_, 1), Part.Size => ViewZoom.Normal, _ => is_ };
        return to == is_ ? null : to;
    }

    private Part At(Point at) => (_out.Contains(at) ? Part.Out : _size.Contains(at) ? Part.Size : _in.Contains(at) ? Part.In : Part.None) is var part && Makes(part) != null ? part : Part.None;

    // The size a click there makes; null = no button.
    public int? Press(Point at) => Makes(At(at));

    // The mouse is there. True: they look otherwise now.
    public bool Hover(Point at) { var part = At(at); if (part == _hover) return false; _hover = part; return true; }

    // `keys`: the keys of the zoom work now, they are said.
    public string Tip(Point at, bool keys) => At(at) switch
    {
        Part.Out => keys ? "Zoom out (Ctrl+−)" : "Zoom out",
        Part.In => keys ? "Zoom in (Ctrl++)" : "Zoom in",
        Part.Size => keys ? "Back to 100% (Ctrl+0)" : "Back to 100%",
        _ => "",
    };
}
