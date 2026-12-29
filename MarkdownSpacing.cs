namespace Twin;

// Which lines of the shown Markdown have a little room below: the end of a paragraph (a line that Enter ended, not a hard break of Ctrl+Enter: two spaces
// or a backslash), and of a list only the end of an item of more than one row (further lines, sub-items: below the last line of its branch; a wrapped
// line), an item's own rows before its sub-items, and the list itself. A folded item counts as one with nothing under it. Never in code or between quoted lines. An empty line is a paragraph like any other, and whether the next line is empty
// does not count: the room would come with the first letter typed there and move the text. a table has room of its own. Pure; TextEditor
// sets the room (TextEditor.Spacing). While editing, the room where a list or a sub-list ends is that of the "+" that adds an item to it. Tests: tests/MarkdownSpacingTests.cs.
internal static class MarkdownSpacing
{
    public const int Space = 9, Add = 26, Tail = 7;      // at 96 DPI and 100 %; Tail: more below the last line of a list or sub-list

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
            // (a further line of the item still without words is its own: the cursor is there, above the "+")
            while (last > item && (hidden(last) || Empty(lines[last]) && lines[last].Block != MdBlock.Continuation)) last--;
            adds[last] = item;
        }
        return adds.Select(a => new Plus(a.Value, a.Key)).ToList();
    }

    // The room below each line, at 96 DPI and 100 %. That of a "+" is its own row and, as below the last item of a list, room behind it.
    public static int[] Rooms(List<MdLine> lines, Func<int, bool> hidden, Func<int, bool> wraps, bool editing)
    {
        var rooms = Array.ConvertAll(Below(lines, hidden, wraps), below => below ? Space : 0);
        if (editing)
            foreach (var plus in Adds(lines, hidden)) rooms[plus.Under] = Add + Space;
        // where a list or sub-list ends, what follows stands further than a sub-list from its item (once, where several end together)
        var ends = Lasts(lines).Select(item =>
        {
            int last = MarkdownFolds.End(lines, item);
            while (last > item && hidden(last)) last--;
            return last;
        });
        foreach (int last in ends.Distinct())
            if (rooms[last] > 0) rooms[last] += Tail;
        return rooms;
    }

    // hidden: the line is folded away; wraps: it takes more than one row.
    public static bool[] Below(List<MdLine> lines, Func<int, bool> hidden, Func<int, bool> wraps)
    {
        var below = new bool[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (l.IsItem)
            {
                if (hidden(i)) continue;
                int end = MarkdownFolds.End(lines, i), first = i + 1, child = i + 1;
                while (first <= end && Empty(lines[first])) first++;
                // a folded item is one without anything under it
                if (first <= end && hidden(first)) end = i;
                if (end > i || wraps(i)) below[end] = true;
                // and its sub-list stands a little apart from it
                while (child <= end && !lines[child].IsItem) child++;
                if (child <= end) below[child - 1] = true;
            }
            else if (!l.InList) below[i] = l.Block is MdBlock.Heading1 or MdBlock.Heading2 or MdBlock.Heading3 or MdBlock.Rule or MdBlock.Quote || l.Block == MdBlock.Text && !HardBreak(l.Text);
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
            below[i] = next < lines.Count && !lines[i].InTable
                && !(lines[i].Block == MdBlock.Quote && lines[next].Block == MdBlock.Quote);
        }
        return below;
    }

    // The last item of each list and sub-list. Which items are one list says MarkdownLinks.
    private static IEnumerable<int> Lasts(List<MdLine> lines)
    {
        var goesOn = MarkdownLinks.Of(lines).Where(k => !k.Child).Select(k => k.From).ToHashSet();
        return Enumerable.Range(0, lines.Count).Where(i => lines[i].IsItem && !goesOn.Contains(i));
    }

    private static bool Empty(MdLine l) => l.Text.Trim().Length == 0;
    private static bool HardBreak(string line) => line.Trim().Length > 0 && (line.EndsWith("  ", StringComparison.Ordinal) || line.EndsWith('\\'));
}
