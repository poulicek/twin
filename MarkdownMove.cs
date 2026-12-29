namespace Twin;

// Moving a list item with all that belongs to it (further lines, sub-items, tables in it): where it may go, and the text that comes of it. The numbered lists
// it leaves and joins are numbered again and keep the number they start with; the mark keeps its kind. One replacement, one step of undo. Pure;
// TextEditor drags (TextEditor.Drag). Tests: tests/MarkdownMoveTests.cs.
internal static class MarkdownMove
{
    // A gap between two lines that are not empty and not of the moved item: `After` above it (-1: none), `Next` below it (the count of lines: none).
    // The levels the item can have there, both ends included.
    internal readonly record struct Gap(int After, int Next, int Min, int Max);

    public static List<Gap> Gaps(IReadOnlyList<MdLine> lines, int item)
    {
        var gaps = new List<Gap>();
        if (item < 0 || item >= lines.Count || !lines[item].IsItem) return gaps;
        int last = MarkdownFolds.End(lines, item), after = -1;
        var open = new List<int>();
        for (int next = 0; next <= lines.Count; next++)
        {
            MdLine? q = next < lines.Count ? lines[next] : null;
            if (q != null && (next >= item && next <= last || Blank(q.Text))) continue;
            bool list = after >= 0 && lines[after].InList, before = q != null && q.IsItem;
            // (not into an item: between it and a further line, a table or code of its own)
            if ((list || before) && (q == null || before || q.In == 0 && !(list && Indent(q.Text) >= 2)))
            {
                int min = before ? open.Count(k => Indent(lines[k].Text) < Indent(q!.Text)) : 0;
                gaps.Add(new(after, next, min, Math.Max(min, list ? open.Count : 0)));
            }
            if (q == null) break;
            Open(lines, open, next);
            after = next;
        }
        return gaps;
    }

    // The item the moved one would hang on if dropped there, for the line drawn to it: the one before it at its level, else (Parent) the one it would be
    // under. Null: it would begin a list.
    public static (int Line, bool Parent)? Before(IReadOnlyList<MdLine> lines, int item, Gap gap, int level)
    {
        int last = MarkdownFolds.End(lines, item);
        for (int n = gap.After; n >= 0; n--)
        {
            if (n >= item && n <= last || Blank(lines[n].Text)) continue;
            if (!lines[n].InList) break;
            if (!lines[n].IsItem || lines[n].Depth > level) continue;
            return lines[n].Depth == level ? (n, false) : lines[n].Depth == level - 1 ? (n, true) : null;
        }
        return null;
    }

    // Null: nothing changes. The cursor goes to the words of the moved item.
    public static MdChange? Move(string text, int item, Gap gap, int level)
    {
        var lines = MarkdownStyle.Of(text);
        if (!Gaps(lines, item).Contains(gap) || level < gap.Min || level > gap.Max) return null;
        int last = MarkdownFolds.End(lines, item);
        int indent = IndentAt(lines, item, gap, level), by = indent - Indent(lines[item].Text);

        var all = lines.Select((l, i) => (l.Text, Was: i)).ToList();
        var branch = all.GetRange(item, last - item + 1).Select(l => (Text: Shift(l.Text, by), l.Was)).ToList();
        // where it was is where it stays: only its level changes
        bool stays = gap.After < item && gap.Next > last;
        if (stays) for (int i = 0; i < branch.Count; i++) all[item + i] = branch[i];
        else
        {
            // (a list with empty lines between its items keeps them so)
            bool loose = gap.After >= 0 && lines[gap.After].InList && gap.Next < lines.Count && lines[gap.Next].IsItem && gap.Next > gap.After + 1
                && Enumerable.Range(gap.After + 1, gap.Next - gap.After - 1).All(i => Blank(lines[i].Text));
            int count = branch.Count;
            // (no two empty lines where it was)
            if ((item == 0 || Blank(lines[item - 1].Text)) && last + 1 < lines.Count && Blank(lines[last + 1].Text)) count++;
            // (at the end of the text the empty line above goes instead)
            int from = item;
            if (last + 1 == lines.Count && item > 0 && Blank(lines[item - 1].Text)) { from--; count++; }
            all.RemoveRange(from, count);
            if (loose) branch.Add(("", -1));
            int to = gap.After >= 0 && lines[gap.After].InList && !loose ? all.FindIndex(l => l.Was == gap.After) + 1 : gap.Next < lines.Count ? all.FindIndex(l => l.Was == gap.Next) : all.Count;
            all.InsertRange(to, branch);
        }
        Renumber(lines, all, item);

        var now = string.Join("\n", all.Select(l => l.Text));
        if (now == text) return null;
        var made = MarkdownStyle.Of(now);
        var moved = made[all.FindIndex(l => l.Was == item)];
        return MarkdownEdit.Change(text, now, moved.Start + MarkdownLayout.WordsAt(moved), 0);
    }

    // The indent that makes an item in the gap one of that level.
    private static int IndentAt(IReadOnlyList<MdLine> lines, int item, Gap gap, int level)
    {
        int last = MarkdownFolds.End(lines, item);
        var open = new List<int>();
        for (int i = 0; i <= gap.After; i++) if ((i < item || i > last) && !Blank(lines[i].Text)) Open(lines, open, i);
        bool list = gap.After >= 0 && lines[gap.After].InList;
        var next = gap.Next < lines.Count && lines[gap.Next].IsItem ? lines[gap.Next] : null;
        if (list && level < open.Count) return Indent(lines[open[level]].Text);
        if (next != null && level == gap.Min) return Indent(next.Text);
        if (!list || open.Count == 0) return 0;
        var parent = MarkdownStyle.Item.Match(lines[open[^1]].Text);
        return parent.Groups[1].Length + parent.Groups[2].Length + Math.Max(1, parent.Groups[3].Length);
    }

    // The items that are open behind line `i`, outermost first (as MarkdownStyle counts the levels).
    private static void Open(IReadOnlyList<MdLine> lines, List<int> open, int i)
    {
        var l = lines[i];
        if (l.IsItem)
        {
            while (open.Count > 0 && Indent(lines[open[^1]].Text) >= Indent(l.Text)) open.RemoveAt(open.Count - 1);
            open.Add(i);
        }
        else if (!l.InList) open.Clear();
    }

    // The numbered lists beside where the item was, and the one it is in now.
    private static void Renumber(IReadOnlyList<MdLine> lines, List<(string Text, int Was)> all, int item)
    {
        var old = lines.Select((l, i) => (l.Text, Was: i)).ToList();
        var source = Numbered(lines[item].Text) ? Group(old, item) : [];
        int start = source.Count > 0 ? Number(old[source[0]].Text) : 1;

        var touched = new HashSet<int>(source) { item };
        foreach (int step in new[] { -1, 1 }) if (Sibling(old, item, step) is var s and >= 0) touched.Add(s);
        var done = new HashSet<int>();
        foreach (int was in touched.OrderBy(w => w == item))
        {
            int at = all.FindIndex(l => l.Was == was);
            if (at < 0 || done.Contains(at) || !Numbered(all[at].Text)) continue;
            var group = Group(all, at);
            done.UnionWith(group);
            var others = group.Where(i => all[i].Was != item).ToList();
            int number;
            if (others.Count >= 2 && others.All(i => Number(all[i].Text) == 1))      // ("1. 1. 1." is left so)
            {
                foreach (int i in group) all[i] = (WithNumber(all[i].Text, 1), all[i].Was);
                continue;
            }
            else if (others.Any(i => source.Contains(all[i].Was))) number = start;
            else if (others.Count > 0) number = Number(old[others.Min(i => all[i].Was)].Text);
            // (alone: the list it was, or a new one)
            else number = source.Count == 1 && Indent(all[at].Text) == 0 ? start : 1;
            foreach (int i in group) all[i] = (WithNumber(all[i].Text, number++), all[i].Was);
        }
    }

    // The next item of the same indent, up or down (-1: the list, or the one above it, ends first).
    private static int Sibling(List<(string Text, int Was)> all, int i, int step)
    {
        int indent = Indent(all[i].Text);
        for (int k = i + step; k >= 0 && k < all.Count; k += step)
        {
            var text = all[k].Text;
            var m = MarkdownStyle.Item.Match(text);
            if (Blank(text)) continue;
            if (!m.Success) { if (Indent(text) >= 2) continue; break; }
            if (m.Groups[1].Length == indent) return k;
            if (m.Groups[1].Length < indent) break;
        }
        return -1;
    }

    // The numbered items that are one list with the one in line `i`, in order. A bullet of the same level ends it.
    private static List<int> Group(List<(string Text, int Was)> all, int i)
    {
        var group = new List<int> { i };
        for (int k = Sibling(all, i, -1); k >= 0 && Numbered(all[k].Text); k = Sibling(all, k, -1)) group.Insert(0, k);
        for (int k = Sibling(all, i, 1); k >= 0 && Numbered(all[k].Text); k = Sibling(all, k, 1)) group.Add(k);
        return group;
    }

    private static bool Numbered(string line) => MarkdownStyle.Item.Match(line) is { Success: true } m && char.IsDigit(m.Groups[2].Value[0]);
    private static int Number(string line) => int.Parse(MarkdownStyle.Item.Match(line).Groups[2].Value[..^1]);

    private static string WithNumber(string line, int number)
    {
        var mark = MarkdownStyle.Item.Match(line).Groups[2];
        return line[..mark.Index] + number + line[(mark.Index + mark.Length - 1)..];
    }

    private static string Shift(string line, int by) => Blank(line) ? line : by >= 0 ? new string(' ', by) + line : line[Math.Min(-by, Indent(line))..];
    private static int Indent(string line) => line.Length - line.TrimStart(' ', '\t').Length;
    private static bool Blank(string line) => line.Trim().Length == 0;
}
