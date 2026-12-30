namespace Twin;

// Which lines of the shown Markdown have a little room below: the end of a paragraph (a line that Enter ended, not a hard break of Ctrl+Enter: two spaces
// or a backslash), and of a list only the end of an item of more than one row (further lines, sub-items: below the last line of its branch; a wrapped
// line), and the list itself; less between an item and its sub-list (Rooms). A folded item counts as one with nothing under it. Never in code or between quoted lines. An empty line is a paragraph like any other, and whether the next line is empty
// does not count: the room would come with the first letter typed there and move the text. a table has room of its own. Pure; TextEditor
// sets the room (TextEditor.Spacing). While editing, the room where a list or a sub-list ends holds the "+" that adds an item to it. Tests: tests/MarkdownSpacingTests.cs.
internal static class MarkdownSpacing
{
    public const int Space = 9, Part = 5, Tail = 7;      // at 96 DPI and 100 %; Part: between an item and its sub-list; Tail: more below the last line of a list or sub-list

    // The "+" where a list or sub-list ends: a new item beside Item; it stands below line Under. Where several levels end together there is one, of the
    // item right before it.
    public readonly record struct Plus(int Item, int Under);

    // In the order of the lines they stand below. None where the last item is still without words: that one is to be filled first.
    public static List<Plus> Adds(List<MdLine> lines, Func<int, bool> hidden)
        => Ends(lines, hidden).FindAll(p => !EmojiMarks.Wordless(lines[p.Item]) || Enumerable.Range(p.Item + 1, p.Under - p.Item).Any(i => !Empty(lines[i])));

    private static List<Plus> Ends(List<MdLine> lines, Func<int, bool> hidden)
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

    // The room below each line, at 96 DPI and 100 %. A "+" has no row of its own: it stands in the room at the end of its list, which is there for it even where there would be none, and also while an empty item has none (its first letter moves nothing).
    public static int[] Rooms(List<MdLine> lines, Func<int, bool> hidden, Func<int, bool> wraps, bool editing)
    {
        var rooms = Array.ConvertAll(Below(lines, hidden, wraps), below => below ? Space : 0);
        // where a list or sub-list ends, the room is higher (once, where several end together)
        var ends = Lasts(lines).Select(item =>
        {
            int last = MarkdownFolds.End(lines, item);
            while (last > item && hidden(last)) last--;
            return last;
        });
        foreach (int last in ends.Distinct())
            if (rooms[last] > 0) rooms[last] += Tail;
        if (editing)
            foreach (var plus in Ends(lines, hidden)) rooms[plus.Under] = Math.Max(rooms[plus.Under], Space + Tail);
        // a sub-list stands a little apart from its item
        for (int i = 0; i < lines.Count; i++)
        {
            if (!lines[i].IsItem || hidden(i)) continue;
            int end = MarkdownFolds.End(lines, i), child = i + 1;
            while (child <= end && !lines[child].IsItem) child++;
            if (child <= end && !hidden(child) && !lines[child - 1].InTable && rooms[child - 1] == 0) rooms[child - 1] = Part;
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
            if (l.IsItem)
            {
                if (hidden(i)) continue;
                int end = MarkdownFolds.End(lines, i), first = i + 1;
                while (first <= end && Empty(lines[first])) first++;
                // a folded item is one without anything under it
                if (first <= end && hidden(first)) end = i;
                if (end > i || wraps(i)) below[end] = true;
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
