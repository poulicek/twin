namespace Twin;

// What a key means in the Markdown text, when it is more than the box's own: a table first (as in OneNote), then the list, then the rest. Pure.
// Tests: tests/MarkdownKeysTests.cs.
internal static class MarkdownKeys
{
    // Where a cursor put at `at` really goes: not into the unseen beginning of a list item or between the cells of a table. `from`: where a key took it
    // from (-1: a click, or nothing), `left`: the key was Left.
    public static int Place(string text, IReadOnlyList<MdLine> lines, int at, int from = -1, bool left = false) =>
        MarkdownTable.Snap(text, MarkdownEdit.Snap(lines as List<MdLine> ?? lines.ToList(), at, left ? from : -1), from);

    // False: not taken here. True with no change: the key ends here and nothing happens. altGr: Ctrl+Alt is typing (€ is AltGr+E).
    public static bool TryPress(string text, int start, int length, Keys key, bool altGr, out MdChange? change)
    {
        bool none = length == 0, back = key == Keys.Back, del = key == Keys.Delete, tab = key is Keys.Tab or (Keys.Shift | Keys.Tab);
        bool enter = key is Keys.Enter or (Keys.Shift | Keys.Enter) or (Keys.Control | Keys.Enter);
        change = null;
        if (tab && none && (change = MarkdownTable.Tab(text, start, key != Keys.Tab)) != null) return true;
        if ((back || del || enter) && !none && (change = MarkdownTable.Clear(text, start, length)) != null) return true;
        // (a cell has one line: Shift+Enter is a new row too)
        if (enter && none && (change = MarkdownTable.Enter(text, start, key != Keys.Enter)) != null) return true;
        if ((back || del) && none && (change = MarkdownTable.Erase(text, start, back)) != null) return true;
        if (del && none && (change = MarkdownEdit.Delete(text, start)) != null) return true;
        if (none && !altGr && key is (Keys.Control | Keys.Alt | Keys.R) or (Keys.Control | Keys.Alt | Keys.E))
        {
            change = MarkdownTable.Apply(text, start, (key & Keys.KeyCode) == Keys.R ? TableCmd.ColumnRight : TableCmd.ColumnLeft);
            return true;
        }
        if (key == Keys.Enter && none && (change = MarkdownEdit.Enter(text, start)) != null) return true;
        if (key == (Keys.Shift | Keys.Enter))      // (the box would put a line break of its own kind)
        {
            change = none ? MarkdownEdit.NewLine(text, start) : new(start, length, "\n", start + 1, 0);
            return true;
        }
        if (key == (Keys.Control | Keys.Enter))
        {
            change = MarkdownEdit.Break(text, start, length);
            return true;
        }
        if (tab && OnItem(text, start, length))
        {
            change = MarkdownEdit.Apply(text, start, length, key == Keys.Tab ? MdCmd.Indent : MdCmd.Outdent);
            return true;
        }
        // (held down it ends here; the box itself would step back onto the line above)
        if (key == (Keys.Shift | Keys.Tab))
        {
            if (none) change = MarkdownEdit.Home(text, start);
            return true;
        }
        return back && none && (change = MarkdownEdit.Backspace(text, start)) != null;
    }

    // a list line under the cursor or in the selection
    public static bool OnItem(string text, int start, int length)
    {
        var lines = MarkdownStyle.Of(text);
        int a = lines.FindLastIndex(l => l.Start <= start), b = lines.FindLastIndex(l => l.Start <= start + Math.Max(0, length - 1));
        return lines.Skip(a).Take(b - a + 1).Any(l => l.Block is MdBlock.Bullet or MdBlock.Number or MdBlock.Continuation);
    }
}
