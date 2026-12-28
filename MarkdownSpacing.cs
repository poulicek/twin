namespace Twin;

// Which lines of the shown Markdown have a little room below: the end of a paragraph (a line that Enter ended, not a hard break of Ctrl+Enter: two spaces
// or a backslash), and of a list only the end of an item of more than one row (further lines, sub-items: below the last line of its branch; a wrapped
// line) and of the list itself. Never at an empty line or right before one, in code, or between quoted lines; a table has room of its own. Pure; TextEditor
// sets the room (TextEditor.Spacing). While editing, the room under each list is that of the "+" that adds an item to it. Tests: tests/MarkdownSpacingTests.cs.
internal static class MarkdownSpacing
{
    public const int Space = 5, Add = 20;      // at 96 DPI and 100 %

    // The "+" of a list: a new item like Item (its last one seen); it stands below line Under, or on the empty line Under where one follows the list.
    public readonly record struct Plus(int Item, int Under, bool OnEmpty);

    public static List<Plus> Adds(List<MdLine> lines, Func<int, bool> hidden)
    {
        var adds = new List<Plus>();
        foreach (int end in ListEnds(lines))
        {
            int last = end;
            while (last > 0 && (hidden(last) || Empty(lines[last]))) last--;
            int item = last;
            while (item > 0 && !IsItem(lines[item])) item--;
            int next = end + 1;
            while (next < lines.Count && hidden(next)) next++;
            bool empty = next < lines.Count && Empty(lines[next]);
            adds.Add(new(item, empty ? next : last, empty));
        }
        return adds;
    }

    // The room below each line, at 96 DPI and 100 %.
    public static int[] Rooms(List<MdLine> lines, Func<int, bool> hidden, Func<int, bool> wraps, bool editing)
    {
        var rooms = Array.ConvertAll(Below(lines, hidden, wraps), below => below ? Space : 0);
        if (editing) foreach (var plus in Adds(lines, hidden)) if (!plus.OnEmpty) rooms[plus.Under] = Add;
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
        foreach (int end in ListEnds(lines)) below[end] = true;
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

    // The last line of each list. Which items are one list says MarkdownLinks.
    private static IEnumerable<int> ListEnds(List<MdLine> lines)
    {
        var goesOn = MarkdownLinks.Of(lines).Where(k => !k.Child).Select(k => k.From).ToHashSet();
        return Enumerable.Range(0, lines.Count).Where(i => IsItem(lines[i]) && lines[i].Depth == 0 && !goesOn.Contains(i)).Select(i => MarkdownFolds.End(lines, i));
    }

    private static bool IsItem(MdLine l) => l.Block is MdBlock.Bullet or MdBlock.Number;
    private static bool InList(MdLine l) => IsItem(l) || l.Block == MdBlock.Continuation || l.In > 0;
    private static bool Empty(MdLine l) => l.Text.Trim().Length == 0;
    private static bool HardBreak(string line) => line.EndsWith("  ", StringComparison.Ordinal) || line.EndsWith('\\');
}
