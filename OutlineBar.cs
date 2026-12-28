namespace Twin;

// The outline level buttons of a text with nested lists ("1 2 … All", as Excel's and OneNote's "show level"): which there are and which keys press them.
// A level is how many levels of items are seen; 0 is all of them. The buttons are also dragged across and turned by the wheel, like drawing a curtain:
// dragged or turned sideways, right is more seen; the wheel turned down (towards the user) is more, up less. Pure. Tests: tests/MarkdownFoldsTests.cs.
internal static class OutlineBar
{
    public const int Most = 5;      // number buttons at most

    // The levels of the buttons, left to right, "All" (0) last. None while no list is nested.
    public static int[] Cells(int levels) => levels < 2 ? [] : [.. Enumerable.Range(1, Math.Min(levels - 1, Most)), 0];

    public static string Label(int level) => level == 0 ? "All" : level.ToString();

    // The button at x, of buttons given left to right by their right edges; past either end the one there.
    public static int Under(IReadOnlyList<int> rights, int x) => Math.Max(0, rights.TakeWhile((r, i) => x >= r && i < rights.Count - 1).Count());

    // Buttons to the right for so many notches: upwards goes left (to fewer levels), sideways as it is turned.
    public static int ByWheel(int notches, bool sideways) => sideways ? notches : -notches;

    // The level so many buttons further right (negative: left) of what is shown, stopping at the ends; null: nothing to change. shown: 0 = all; what has
    // no button (-1: folded by hand) is taken to stand at "All", from which a turn to the right shows all.
    public static int? Step(int[] cells, int shown, int by)
    {
        if (cells.Length == 0 || by == 0) return null;
        int at = Array.IndexOf(cells, shown);
        int to = cells[Math.Clamp((at < 0 ? cells.Length - 1 : at) + by, 0, cells.Length - 1)];
        return to == shown ? null : to;
    }

    // How many buttons from the left are filled: those of the levels that are seen ("All": every one). None after folding by hand.
    public static int Filled(int[] cells, int shown) => shown == 0 ? cells.Length : shown < 0 ? 0 : Math.Min(shown, cells.Length - 1);

    // Alt+Shift+1…9: that many levels, Alt+Shift+0: all. Null: another key.
    public static int? LevelOf(Keys key)
    {
        if ((key & Keys.Modifiers) != (Keys.Alt | Keys.Shift)) return null;
        var k = key & Keys.KeyCode;
        return k is >= Keys.D0 and <= Keys.D9 ? k - Keys.D0 : null;
    }

    public static string Tip(int level) => level == 0 ? "Show all levels (Alt+Shift+0)" : $"Show {(level == 1 ? "1 level" : level + " levels")} (Alt+Shift+{level})";
}
