namespace Twin;

// Which lines of the shown Markdown have a little room below: the end of a paragraph (a line that Enter ended, not a hard break of Ctrl+Enter: two spaces
// or a backslash), and of a list only the end of an item of more than one row (further lines, sub-items: below the last line of its branch; a wrapped
// line) and of the list itself. Never at an empty line or right before one, in code, or between quoted lines; a table has room of its own. Pure; TextEditor
// sets the room (TextEditor.Spacing). While editing, the room where a list or a sub-list ends is that of the "+" that adds an item to it. Tests: tests/MarkdownSpacingTests.cs.
internal static class MarkdownSpacing
{
    public const int Space = 8, Add = 24;      // at 96 DPI and 100 %

    // The "+" where a list or sub-list ends: a new item beside Item; it stands below line Under. Where several levels end together there is one, of the
    // item right before it.
    public readonly record struct Plus(int Item, int Under);

    // In the order of the lines they stand below.
    public static List<Plus> Adds(List<MdLine> lines, Func<int, bool> hidden)
    {
        var adds = new SortedDictionary<int, int>();      // the line -> the item (the later one is the nearer)
        foreach (int item in Lasts(lines))
        {
            if (hidden(item)) continue;
            int last = MarkdownFolds.End(lines, item);
            while (last > item && (hidden(last) || Empty(lines[last]))) last--;
            adds[last] = item;
        }
        return adds.Select(a => new Plus(a.Value, a.Key)).ToList();
    }

    // The room below each line, at 96 DPI and 100 %. That of a "+" is its own row and, as below the last item of a list, room behind it (none before an
    // empty line).
    public static int[] Rooms(List<MdLine> lines, Func<int, bool> hidden, Func<int, bool> wraps, bool editing)
    {
        var rooms = Array.ConvertAll(Below(lines, hidden, wraps), below => below ? Space : 0);
        if (editing)
            foreach (var plus in Adds(lines, hidden))
            {
                int next = plus.Under + 1;
                while (next < lines.Count && hidden(next)) next++;
                rooms[plus.Under] = Add + (next < lines.Count && !Empty(lines[next]) ? Space : 0);
            }
        return rooms;
    }

    // hidden: the line is folded away; wraps: it takes more than one row.
    public static bool[] Below(List<MdLine> lines, Func<int, bool> hidden, Func<int, bool> wraps)
    {
        var below = new bool[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (IsItem(l))
            {
                int end = MarkdownFolds.End(lines, i);
                bool more = end > i || wraps(i);
                if (more) below[end] = true;
            }
            else if (!InList(l)) below[i] = l.Block is MdBlock.Heading1 or MdBlock.Heading2 or MdBlock.Heading3 or MdBlock.Rule or MdBlock.Quote || l.Block == MdBlock.Text && !HardBreak(l.Text);
        }
        foreach (int item in Lasts(lines)) if (lines[item].Depth == 0) below[MarkdownFolds.End(lines, item)] = true;
        // what is folded away gives its room to the last line seen before it
        for (int i = lines.Count - 1; i > 0; i--)
            if (hidden(i)) { below[i - 1] |= below[i]; below[i] = false; }
        for (int i = 0; i < lines.Count; i++)
        {
            if (!below[i]) continue;
            int next = i + 1;
            while (next < lines.Count && hidden(next)) next++;
            below[i] = next < lines.Count && !Empty(lines[i]) && !Empty(lines[next]) && !lines[i].InTable
                && !(lines[i].Block == MdBlock.Quote && lines[next].Block == MdBlock.Quote);
        }
        return below;
    }

    // The last item of each list and sub-list. Which items are one list says MarkdownLinks.
    private static IEnumerable<int> Lasts(List<MdLine> lines)
    {
        var goesOn = MarkdownLinks.Of(lines).Where(k => !k.Child).Select(k => k.From).ToHashSet();
        return Enumerable.Range(0, lines.Count).Where(i => IsItem(lines[i]) && !goesOn.Contains(i));
    }

    private static bool IsItem(MdLine l) => l.Block is MdBlock.Bullet or MdBlock.Number;
    private static bool InList(MdLine l) => IsItem(l) || l.Block == MdBlock.Continuation || l.In > 0;
    private static bool Empty(MdLine l) => l.Text.Trim().Length == 0;
    private static bool HardBreak(string line) => line.EndsWith("  ", StringComparison.Ordinal) || line.EndsWith('\\');
}
