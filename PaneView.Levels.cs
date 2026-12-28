namespace Twin;

// PaneView: the outline level buttons at the foot of a text with nested lists, left of the zoom (which there are: OutlineBar; what they do: TextEditor.ShowLevel).
// Pressed and held they are dragged across, the lists following the pointer; the wheel over them steps a level a notch.
internal sealed partial class PaneView
{
    private readonly List<(Rectangle At, int Level)> _levelCells = new();
    private int _hoverLevel = -1;
    private bool _levelDrag;      // the button went down on them and is held
    private int _levelTurned;     // what of the wheel's turning is no step yet

    private int LevelAt(Point at) => _levelCells.FindIndex(c => c.At.Contains(at)) is var i and >= 0 ? _levelCells[i].Level : -1;

    // Returns the room left for the rest. Not drawn where the state of the file would have no room beside it.
    private Rectangle DrawLevels(Graphics g, Palette p, Rectangle room)
    {
        _levelCells.Clear();
        var levels = OutlineBar.Cells(_editor?.OutlineLevels ?? 0);
        if (levels.Length == 0) return room;
        int Wide(int level) => Math.Max(room.Height - Px(6), TextRenderer.MeasureText(g, OutlineBar.Label(level), _small, Size.Empty, TextFormatFlags.NoPadding).Width + 2 * Px(6));
        int width = levels.Sum(Wide), x = room.Right - Px(10) - width;
        if (x - room.X < Px(150)) return room;
        var all = new Rectangle(x, room.Y + Px(3), width, room.Height - Px(6));
        foreach (int level in levels)
        {
            var at = new Rectangle(x, all.Y, Wide(level), all.Height);
            x = at.Right;
            _levelCells.Add((at, level));
            bool shown = _editor!.ShownLevel == level, hover = _hoverView == ViewButton.Level && _hoverLevel == level;
            if (shown) Gfx.FillRound(g, Theme.Blend(p.Back, p.Accent, 0.22), at, Px(4));
            else if (hover) Gfx.FillRound(g, p.Hover, at, Px(4));
            TextRenderer.DrawText(g, OutlineBar.Label(level), _small, at, shown ? p.AccentText : hover ? p.Text : p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        Gfx.StrokeRound(g, p.Stroke, all, Px(4));
        return Rectangle.FromLTRB(room.X, room.Y, all.X - Px(4), room.Bottom);
    }

    private void ClickLevel(Point at)
    {
        int level = LevelAt(at);
        if (!ViewActive) _of!.EnterView();
        _levelDrag = Capture = true;
        Show(level);
    }

    private void DragLevels(Point at)
    {
        if (_levelCells.Count == 0) return;
        int level = _levelCells[OutlineBar.Under(_levelCells.ConvertAll(c => c.At.Right), at.X)].Level;
        (_hoverView, _hoverLevel) = (ViewButton.Level, level);
        if (level != _editor?.ShownLevel) Show(level);
        Invalidate();
    }

    private void Show(int level)
    {
        _editor?.ShowLevel(level);
        Invalidate();
    }

    private bool OverLevels(Point at) => _levelCells.Count > 0 && Rectangle.Union(_levelCells[0].At, _levelCells[^1].At).Contains(at);

    // The wheel turned over the buttons (the delta as Windows gives it: up, or right when turned sideways, positive): true, the text neither scrolls nor zooms.
    private bool LevelWheel(Point at, int delta, bool sideways = false)
    {
        if (!OverLevels(at)) return false;
        if (ViewZoom.Turned(ref _levelTurned, delta) is var steps and not 0 && OutlineBar.Step(_levelCells.Select(c => c.Level).ToArray(), _editor?.ShownLevel ?? 0, OutlineBar.ByWheel(steps, sideways)) is { } level) Show(level);
        return true;
    }

    // (WinForms tells nothing of a wheel turned sideways)
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x20E /* WM_MOUSEHWHEEL */)
        {
            long l = m.LParam.ToInt64();
            if (LevelWheel(PointToClient(new Point((short)l, (short)(l >> 16))), (short)((long)m.WParam >> 16), sideways: true)) { m.Result = 1; return; }
        }
        base.WndProc(ref m);
    }
}
