namespace Twin;

// What the foot of a text says, in Twin's view and in Twinpad: the state of the file and its length, and behind them the button that takes the changes back.
// Where there is not room for all, the length goes first, then the state is cut; the button stays as long as it fits. The host draws it and hands on its mouse. Tests: tests/FootBarTests.cs.
internal sealed class StateLine(Func<int, int> px, Func<TextEditor?> editor)
{
    public const string Action = "Discard changes", Tip = "Back to the text as it was opened (Ctrl+Shift+Z)";
    private const string Dot = "   ·   ";

    private Rectangle _state, _dot, _button;
    private bool _hover;

    public string Said { get; private set; } = "";

    public void Clear() { Said = ""; _state = _dot = _button = Rectangle.Empty; }

    public void Place(Rectangle room, Func<string, int> wide)
    {
        Clear();
        if (editor() is not { } text) return;
        int left = room.X + px(16), all = Math.Max(0, room.Right - px(8) - left), pad = px(6), w = wide(Action) + 2 * pad, dot = wide(Dot);
        bool button = text.CanDiscard && w <= all;
        int free = button ? Math.Max(0, all - w - dot) : all;
        Said = text.StatusLine;
        if (button && wide(Said) + px(2) > free) Said = text.Status;
        int said = Math.Min(wide(Said) + px(2), free);
        _state = new(left, room.Y, said, room.Height);
        if (!button) return;
        _dot = new(_state.Right, room.Y, dot, room.Height);
        _button = new(_dot.Right - pad, room.Y + px(3), w, room.Height - px(6));
    }

    public void Draw(Graphics g, Palette p, Font font)
    {
        TextRenderer.DrawText(g, Said, font, _state, p.Dim, Gfx.Cell);
        if (_button.IsEmpty) return;
        TextRenderer.DrawText(g, Dot, font, _dot, p.Dim, Gfx.Cell);
        if (_hover) Gfx.FillRound(g, p.Hover, _button, px(4));
        TextRenderer.DrawText(g, Action, font, _button, _hover ? p.Text : p.AccentText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    public bool Over(Point at) => _button.Contains(at);

    // The mouse is there. True: it looks otherwise now.
    public bool Hover(Point at) { if (Over(at) == _hover) return false; _hover = !_hover; return true; }

    // A click there. False = not on the button.
    public bool Press(Point at)
    {
        if (!Over(at)) return false;
        editor()?.Discard();
        editor()?.Focus();
        return true;
    }
}
