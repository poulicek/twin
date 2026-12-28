namespace Twin;

// Where the lines of a text are after it was changed, for what belongs to a line but is not in the text: a fold, being filtered out. The lines between the
// same beginning and the same end are the same ones in another order (items moved, or that undone) when their words say so; else, as many as before, taken
// one by one (typing, levels, numbers); else those with the same words. Pure. Tests: tests/MovedLinesTests.cs.
internal static class MovedLines
{
    // For each old line which one it is now (-1: gone). `cursor`: the line the cursor is on (-1: not known), which tells where lines came in among equal ones.
    public static int[] Of(IReadOnlyList<MdLine> old, IReadOnlyList<MdLine> now, int cursor = -1)
    {
        int by = now.Count - old.Count;
        string[] was = old.Select(l => l.Text).ToArray(), texts = now.Select(l => l.Text).ToArray();
        var (head, tail) = SameEnds.Of<string>(was, texts, by > 0 && cursor >= 0 ? Math.Max(0, cursor - by + 1) : int.MaxValue);
        var to = new int[old.Count];
        for (int i = 0; i < to.Length; i++) to[i] = i < head ? i : i + by;
        var before = was[head..^tail].Select(Words).ToArray();
        var after = texts[head..^tail].Select(Words).ToArray();
        if (Reordered(before, after) is { } places) for (int i = 0; i < before.Length; i++) to[head + i] = places[i] < 0 ? -1 : head + places[i];
        else if (by != 0)
        {
            Array.Fill(to, -1, head, before.Length);
            var from = ChangedLines.Same(before, after);
            for (int i = 0; i < from.Length; i++) if (from[i] >= 0) to[head + from[i]] = head + i;
        }
        return to;
    }

    // A line without what changes when it is moved: its indent, its bullet or number, and the widths of a table.
    public static string Words(string line) => string.Concat(MarkdownStyle.Item.Replace(line, "").Where(c => !char.IsWhiteSpace(c)));

    // The same words in another order (empty lines are not minded: they come and go with an item): where each line stands. Else null.
    private static int[]? Reordered(string[] before, string[] after)
    {
        static IEnumerable<string> Some(string[] words) => words.Where(w => w.Length > 0);
        if (Some(before).SequenceEqual(Some(after)) || !Some(before).Order(StringComparer.Ordinal).SequenceEqual(Some(after).Order(StringComparer.Ordinal))) return null;
        var free = Enumerable.Range(0, after.Length).GroupBy(i => after[i]).ToDictionary(g => g.Key, g => new Queue<int>(g));
        return Array.ConvertAll(before, w => free.TryGetValue(w, out var those) && those.TryDequeue(out int at) ? at : -1);
    }
}
