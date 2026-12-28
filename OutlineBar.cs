namespace Twin;

// The outline level buttons of a text with nested lists ("1 2 … All", as Excel's and OneNote's "show level"): which there are and which keys press them.
// A level is how many levels of items are seen; 0 is all of them. Pure. Tests: tests/MarkdownFoldsTests.cs.
internal static class OutlineBar
{
    public const int Most = 5;      // number buttons at most

    // The levels of the buttons, left to right, "All" (0) last. None while no list is nested.
    public static int[] Cells(int levels) => levels < 2 ? [] : [.. Enumerable.Range(1, Math.Min(levels - 1, Most)), 0];

    public static string Label(int level) => level == 0 ? "All" : level.ToString();

    // Alt+Shift+1…9: that many levels, Alt+Shift+0: all. Null: another key.
    public static int? LevelOf(Keys key)
    {
        if ((key & Keys.Modifiers) != (Keys.Alt | Keys.Shift)) return null;
        var k = key & Keys.KeyCode;
        return k is >= Keys.D0 and <= Keys.D9 ? k - Keys.D0 : null;
    }

    public static string Tip(int level) => level == 0 ? "Show all levels (Alt+Shift+0)" : $"Show {(level == 1 ? "1 level" : level + " levels")} (Alt+Shift+{level})";
}
