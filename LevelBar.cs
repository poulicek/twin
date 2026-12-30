namespace Twin;

// The outline level buttons at the foot of a text with nested lists, in Twin's view and in Twinpad: where they lie, how they look and what the mouse does with them (which there are:
// OutlineBar; what they do: TextEditor.ShowLevel). Pressed and held they are dragged across, the lists following the pointer; the wheel over them steps a level a notch.
// The host places and draws them, and hands on its mouse. Tests: tests/LevelBarTests.cs.
internal sealed class LevelBar(Func<int, int> px, Func<TextEditor?> editor)
{
    private readonly List<(Rectangle At, int Level)> _cells = new();
    private int _hover = -1;
    private int _turned;      // what of the wheel's turning is no step yet

    public bool Dragged { get; private set; }      // the button went down on them and is held
    private int Shown => editor()?.ShownLevel ?? 0;

    public void Clear() => _cells.Clear();

    // Returns the room left of them for the rest. None where the state of the file would have no room beside them.
    public Rectangle Place(Rectangle room, Func<string, int> wide)
    {
        _cells.Clear();
        var levels = OutlineBar.Cells(editor()?.OutlineLevels ?? 0);
        if (levels.Length == 0) return room;
        int Wide(int level) => Math.Max(room.Height - px(6), wide(OutlineBar.Label(level)) + 2 * px(6));
        int x = room.Right - px(10) - levels.Sum(Wide);
        if (x - room.X < px(150)) return room;
        int left = x;
        foreach (int level in levels)
        {
            var at = new Rectangle(x, room.Y + px(3), Wide(level), room.Height - px(6));
            x = at.Right;
            _cells.Add((at, level));
        }
        return Rectangle.FromLTRB(room.X, room.Y, left - px(4), room.Bottom);
    }

    // A level indicator, grey and quiet: the levels seen are filled from the left, those folded away are one fainter stretch to the right.
    public void Draw(Graphics g, Palette p, Font font)
    {
        if (_cells.Count == 0) return;
        var all = Rectangle.Union(_cells[0].At, _cells[^1].At);
        int shown = Shown, filled = OutlineBar.Filled(Levels, shown);
        Color seen = Theme.Blend(p.Back, p.Text, 0.11), folded = Theme.Blend(p.Back, p.Text, 0.035), here = Theme.Blend(p.Back, p.Text, 0.22);
        if (shown >= 0) Gfx.FillRound(g, folded, all, px(4));
        for (int i = 0; i < _cells.Count; i++)
        {
            var (at, level) = _cells[i];
            bool on = i < filled, current = level == shown, hover = level == _hover;
            var fill = current ? here : on ? seen : shown >= 0 ? folded : p.Back;
            if (hover) fill = Theme.Blend(fill, p.Text, 0.1);
            if (hover || on)
            {
                var state = g.Save();
                g.SetClip(at, System.Drawing.Drawing2D.CombineMode.Intersect);
                Gfx.FillRound(g, fill, all, px(4));      // (the corners of the whole control, cut to this segment)
                g.Restore(state);
            }
            TextRenderer.DrawText(g, OutlineBar.Label(level), font, at, current || hover ? p.Text : on || shown < 0 ? p.Dim : Theme.Blend(p.Dim, p.Back, 0.25), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        Gfx.StrokeRound(g, p.Stroke, all, px(4));
    }

    private int[] Levels => _cells.Select(c => c.Level).ToArray();
    private int At(Point at) => _cells.FindIndex(c => c.At.Contains(at)) is var i and >= 0 ? _cells[i].Level : -1;
    public bool Over(Point at) => At(at) >= 0;
    public string Tip(Point at) => At(at) is var level and >= 0 ? OutlineBar.Tip(level) : "";

    // The mouse is there. True: they look otherwise now.
    public bool Hover(Point at) => Light(At(at));
    private bool Light(int level) { if (level == _hover) return false; _hover = level; return true; }

    // The button goes down there. False = not on them.
    public bool Press(Point at)
    {
        if (At(at) is not (var level and >= 0)) return false;
        Dragged = true;
        editor()?.ShowLevel(level);
        return true;
    }

    public void Release() => Dragged = false;

    public void Drag(Point at)
    {
        if (_cells.Count == 0) return;
        int level = _cells[OutlineBar.Under(_cells.ConvertAll(c => c.At.Right), at.X)].Level;
        Light(level);
        if (level != Shown) editor()?.ShowLevel(level);
    }

    // The wheel turned over them (the delta as Windows gives it: up, or right when turned sideways, positive): true, the text neither scrolls nor zooms.
    public bool Wheel(Point at, int delta, bool sideways = false)
    {
        if (!Over(at)) return false;
        if (ViewZoom.Turned(ref _turned, delta) is var steps and not 0 && OutlineBar.Step(Levels, Shown, OutlineBar.ByWheel(steps, sideways)) is { } level) editor()?.ShowLevel(level);
        return true;
    }

    // A message of the host's window: the wheel turned sideways over them (WinForms tells nothing of it). True: dealt with.
    public bool Sideways(Control host, ref Message m)
    {
        if (m.Msg != 0x20E /* WM_MOUSEHWHEEL */) return false;
        long l = m.LParam.ToInt64();
        if (!Wheel(host.PointToClient(new Point((short)l, (short)(l >> 16))), (short)((long)m.WParam >> 16), sideways: true)) return false;
        m.Result = 1;
        return true;
    }
}
