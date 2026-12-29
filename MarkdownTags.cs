namespace Twin;

// A tag: where it stands in its line (from the line's beginning, the "#" included) and its name (with the "#").
internal readonly record struct MdTag(int Start, int Length, string Name);

// The tags of a Markdown text: "#" and what follows without a space, at the end of a paragraph's, list item's or table cell's words; several in a row all
// count. Not in headings, code, comments, nor as part of a link. Names that differ in case only are one tag. Pure. Tests: tests/MarkdownTagsTests.cs.
internal static class MarkdownTags
{
    public static readonly StringComparer Same = StringComparer.OrdinalIgnoreCase;

    public static List<MdTag> Of(MdLine l)
    {
        var tags = new List<MdTag>();
        if (!Holds(l) || l.Text.IndexOf('#') < 0) return tags;
        for (int from = 0, to; from <= l.Text.Length; from = to + 1)
        {
            to = Cell(l, from).To;
            At(l, from, to, tags);
        }
        tags.Sort((a, b) => a.Start - b.Start);
        return tags;
    }

    // Can the line have tags? (Not a heading, code, a comment or a table's rule line.)
    private static bool Holds(MdLine l) =>
        l.Block is MdBlock.Text or MdBlock.Quote or MdBlock.Bullet or MdBlock.Number or MdBlock.Continuation || l.Block == MdBlock.Table && l.Depth != 2;

    // The table cell a place of the line is in, without its pipes; elsewhere the whole line.
    private static (int From, int To) Cell(MdLine l, int column)
    {
        int from = 0, to = l.Text.Length;
        if (l.InTable)
            foreach (var bar in l.Runs.Where(r => r.Look == MdLook.Bar))
                if (bar.Start < column) from = Math.Max(from, bar.Start + 1); else to = Math.Min(to, bar.Start);
        return (from, to);
    }

    private static int LineAt(IReadOnlyList<MdLine> lines, int at)
    {
        int n = 0;
        while (n + 1 < lines.Count && lines[n + 1].Start <= at) n++;
        return n;
    }

    // Whether a space stands before the tag with words (or another tag) before it, not just the line's marker or the cell's border.
    public static bool FollowsWords(MdLine l, MdTag t)
    {
        if (t.Start == 0 || l.Text[t.Start - 1] != ' ') return false;      // (a tab is as wide as its stop)
        int from = Cell(l, t.Start).From;
        if (l.IsItem) { from = MarkdownStyle.Item.Match(l.Text).Length; from += MarkdownStyle.Box(l.Text, from); }
        else if (l.Block == MdBlock.Quote) from = l.Runs[0].Length;      // (its marks)
        return from < t.Start && l.Text[from..t.Start].Trim().Length > 0;
    }

    // The tag the cursor at `at` is behind the "#" of or in: where it stands, how long all of it is and what of it is left of the cursor. Null: the cursor is
    // at no place for a tag (not in a word that begins with "#", or something other than tags follows on the line or in the cell).
    public static (int Start, int Length, string Typed)? Typing(IReadOnlyList<MdLine> lines, int at)
    {
        var l = lines[LineAt(lines, at)];
        if (!Holds(l)) return null;
        int column = at - l.Start;
        var (from, to) = Cell(l, column);
        int start = column, end = column;
        while (start > from && !char.IsWhiteSpace(l.Text[start - 1])) start--;
        while (end < to && !char.IsWhiteSpace(l.Text[end])) end++;
        while (start < column && Mark(l, start)) start++;
        while (end > start && Mark(l, end - 1)) end--;
        if (column > end) return null;
        if (start == column || l.Text[start] != '#' || l.Text.IndexOf('#', start + 1, end - start - 1) >= 0 || Taken(l, start, end)) return null;
        var rest = string.Concat(Enumerable.Range(end, to - end).Select(i => Mark(l, i) ? ' ' : l.Text[i])).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return rest.All(w => w.Length > 1 && w[0] == '#' && w.IndexOf('#', 1) < 0) ? (l.Start + start, end - start, l.Text[start..column]) : null;
    }

    // What is offered for it: the other tags of the text that begin so and say more, but none its paragraph (line, item or cell) has already.
    public static List<string> Offered(IReadOnlyList<MdLine> lines, int start, string typed)
    {
        var used = Used(lines, start).ToHashSet(Same);
        return All(lines).Where(t => t.Length > typed.Length && t.StartsWith(typed, StringComparison.OrdinalIgnoreCase) && !used.Contains(t)).ToList();
    }

    // The tags of the paragraph the one at `start` is in, that one too.
    private static IEnumerable<string> Used(IReadOnlyList<MdLine> lines, int start)
    {
        int n = LineAt(lines, start), first = n, last = n;
        var l = lines[n];
        var (from, to) = l.InTable ? Cell(l, start - l.Start) : (0, int.MaxValue);      // (a paragraph is more than its line)
        if (!l.InTable && l.OfItem)
        {
            while (first > 0 && lines[first].Block == MdBlock.Continuation) first--;
            while (last + 1 < lines.Count && lines[last + 1].Block == MdBlock.Continuation) last++;
        }
        // (read without the word under the cursor: a lone "#" or one half typed keeps the tags before it from counting)
        int a = start - l.Start, b = a;
        while (b < l.Text.Length && !char.IsWhiteSpace(l.Text[b])) b++;
        int name = a, stop = b;
        while (name < stop && Mark(l, name)) name++;
        while (stop > name && Mark(l, stop - 1)) stop--;
        yield return l.Text[name..stop];      // (the word itself is nothing to offer)
        for (int i = first; i <= last; i++)
            foreach (var t in Of(i == n ? l with { Text = l.Text[..a] + new string(' ', b - a) + l.Text[b..] } : lines[i]))
                if (t.Start >= from && t.Start < to) yield return t.Name;
    }

    // The tags at the end of a stretch of the line, from the last one back.
    private static void At(MdLine l, int from, int to, List<MdTag> tags)
    {
        int end = to;
        while (true)
        {
            while (end > from && (char.IsWhiteSpace(l.Text[end - 1]) || Mark(l, end - 1))) end--;
            int start = end;
            while (start > from && !char.IsWhiteSpace(l.Text[start - 1])) start--;
            while (start < end && Mark(l, start)) start++;      // (the marks of a look around the tag are no part of its name)
            if (end - start < 2 || l.Text[start] != '#' || l.Text.IndexOf('#', start + 1, end - start - 1) >= 0 || Taken(l, start, end)) return;
            tags.Add(new(start, end - start, l.Text[start..end]));
            end = start;
        }
    }

    // Punctuation of Markdown.
    private static bool Mark(MdLine l, int at) => l.Runs.Any(r => (r.Look & MdLook.Mark) != 0 && at >= r.Start && at < r.Start + r.Length);

    // Part of a link or of code.
    private static bool Taken(MdLine l, int start, int end) =>
        l.Hrefs.Any(h => start < h.End && h.Start < end) || l.Runs.Any(r => r.Look == MdLook.Code && start < r.Start + r.Length + 1 && r.Start - 1 < end);

    // Every tag of the text once, by name; `more`: those that are to be there though the text has them no longer.
    public static List<string> All(IReadOnlyList<MdLine> lines, IEnumerable<string>? more = null) =>
        lines.SelectMany(Of).Select(t => t.Name).Concat(more ?? []).Distinct(Same).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
}

// The text filtered by tags: which lines are not seen. Seen are the lines with one of the chosen tags and what they need to make sense: an item with its
// further lines, the items it is under, a table's head row and rule line. It is worked out when the tags are chosen; while the text is edited lines stay as
// they were and what is new or changed is seen, so that nothing goes away under the cursor. A state of the view, never of the file. Pure; TextEditor hides
// the lines (TextEditor.Tags). Tests: tests/MarkdownTagsTests.cs.
internal sealed class MarkdownFilter
{
    private IReadOnlyList<MdLine> _lines = Array.Empty<MdLine>();
    private bool[] _hidden = Array.Empty<bool>();
    private readonly List<string> _tags = new();

    public IReadOnlyList<string> Tags => _tags;
    public bool On => _tags.Count > 0;
    public bool Chosen(string tag) => _tags.Contains(tag, MarkdownTags.Same);
    public bool Hidden(int line) => line >= 0 && line < _hidden.Length && _hidden[line];

    public void Toggle(IReadOnlyList<MdLine> lines, string tag)
    {
        if (_tags.RemoveAll(t => MarkdownTags.Same.Equals(t, tag)) == 0) _tags.Add(tag);
        Apply(lines);
    }

    public void Choose(IReadOnlyList<MdLine> lines, IEnumerable<string> tags)
    {
        var chosen = tags.ToList();
        _tags.Clear();
        _tags.AddRange(chosen);
        Apply(lines);
    }

    public void Clear() { _tags.Clear(); _hidden = []; _lines = Array.Empty<MdLine>(); }

    private void Apply(IReadOnlyList<MdLine> lines)
    {
        _lines = lines;
        if (!On) { _hidden = []; return; }
        _hidden = new bool[lines.Count];
        Array.Fill(_hidden, true);
        for (int i = 0; i < lines.Count; i++)
        {
            if (!MarkdownTags.Of(lines[i]).Any(t => Chosen(t.Name))) continue;
            var l = lines[i];
            if (l.InTable)
            {
                int head = i;
                while (head > 0 && lines[head].Depth != 3) head--;
                _hidden[i] = _hidden[head] = false;
                if (head + 1 < lines.Count) _hidden[head + 1] = false;
                if (l.In > 0) Item(head);
            }
            else if (l.OfItem) Item(i);
            else _hidden[i] = false;
        }
        if (!_hidden.Contains(false)) _hidden = new bool[lines.Count];      // (nothing has the tags: all is seen)
    }


    // The item a line belongs to, and every item that one is under.
    private void Item(int line)
    {
        int n = line;
        while (n >= 0 && !_lines[n].IsItem) n--;
        if (n < 0) { _hidden[line] = false; return; }
        Unit(n);
        for (int k = n - 1, depth = _lines[n].Depth; k >= 0 && depth > 0; k--)
            if (_lines[k].IsItem && _lines[k].Depth < depth) { Unit(k); depth = _lines[k].Depth; }
    }

    private void Unit(int item)
    {
        _hidden[item] = false;
        for (int i = item + 1; i < _lines.Count && _lines[i].Block == MdBlock.Continuation; i++) _hidden[i] = false;
    }

    // One line becomes seen (the search went there).
    public bool Show(int line)
    {
        if (!Hidden(line)) return false;
        _hidden[line] = false;
        return true;
    }

    // The text has changed. `cursor`: the line the cursor is on (-1: not known), which tells where lines came in among equal ones.
    public void Follow(IReadOnlyList<MdLine> lines, int cursor = -1)
    {
        if (ReferenceEquals(lines, _lines)) return;
        var old = _lines;
        _lines = lines;
        if (!On) return;
        var now = new bool[lines.Count];
        var to = MovedLines.Of(old, lines, cursor);
        for (int i = 0; i < to.Length; i++)
            if (_hidden[i] && to[i] >= 0 && MovedLines.Words(old[i].Text) == MovedLines.Words(lines[to[i]].Text)) now[to[i]] = true;      // (another line is seen)
        _hidden = now;
    }

    // A line as far as it is the same one after a change of the list's numbers or of a table's widths.
    private static string Words(string line)
    {
        int i = 0;
        while (i < line.Length && char.IsWhiteSpace(line[i])) i++;
        int digits = i;
        while (digits < line.Length && char.IsAsciiDigit(line[digits])) digits++;
        if (digits > i && digits < line.Length && line[digits] is '.' or ')') i = digits + 1;
        return string.Concat(line.Skip(i).Where(c => !char.IsWhiteSpace(c)));
    }

    // May this change be made: is every unseen line it reaches still there after it, a line of its own?
    public static bool Keeps(string text, Func<int, bool> hidden, int start, int length, string with)
    {
        int from = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1, to = text.IndexOf('\n', start + length);
        if (to < 0) to = text.Length;
        var now = string.Concat(text.AsSpan(from, start - from), with, text.AsSpan(start + length, to - start - length)).Split('\n');
        int first = text.AsSpan(0, from).Count('\n'), at = 0, n = first;
        foreach (var line in text[from..to].Split('\n'))
        {
            if (hidden(n++))
            {
                var words = Words(line);
                while (at < now.Length && Words(now[at]) != words) at++;
                if (at++ >= now.Length) return false;
            }
        }
        return true;
    }
}

// The colour of the chip a tag stands on while the text is read: a quiet grey with a breath of the accent, on which the text stays well read (WCAG 4.5 : 1).
// Pure. Tests: tests/MarkdownTagsTests.cs.
internal static class TagChip
{
    public static Color Fill(Color paper, Color ink, Color accent, bool dark)
    {
        var grey = Mix(paper, ink, dark ? 0.11 : 0.07);
        double share = dark ? 0.14 : 0.08;
        var fill = Mix(grey, accent, share);
        while (share > 0.02 && Contrast(ink, fill) < 4.5) fill = Mix(grey, accent, share -= 0.02);
        return fill;
    }

    public static double Contrast(Color a, Color b)
    {
        static double Light(Color c)
        {
            static double Part(int v) { double s = v / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
            return 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
        }
        double x = Light(a), y = Light(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
}
