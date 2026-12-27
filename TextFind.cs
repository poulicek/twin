namespace Twin;

// Finding and replacing in the shown text: where the words are, which hit comes next, and what a replacement changes. In Markdown (`lines` given) the text is
// its source, but what is never seen (a list item's beginning, the grid and the rule line of a table) is neither found nor changed. Text has "\n" line ends.
// Pure; the bar is TextEditor.Find. Tests: tests/TextFindTests.cs.
internal static class TextFind
{
    // Where `what` starts, in order; hits do not overlap.
    public static List<int> All(string text, string what, bool matchCase, List<MdLine>? lines = null)
    {
        var res = new List<int>();
        if (what.Length == 0) return res;
        var how = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        int line = 0;
        for (int at = text.IndexOf(what, how); at >= 0;)
        {
            while (lines != null && line + 1 < lines.Count && lines[line + 1].Start <= at) line++;
            bool seen = lines == null || Seen(lines[line], at - lines[line].Start, what);
            if (seen) res.Add(at);
            at += seen ? what.Length : 1;
            at = at < text.Length ? text.IndexOf(what, at, how) : -1;
        }
        return res;
    }

    // What a content search's pattern finds: per line, its literal text and the matches of the expression; hits do not overlap.
    public static List<(int At, int Length)> Matches(string text, string what, System.Text.RegularExpressions.Regex pattern, List<MdLine>? lines = null)
    {
        var res = new List<(int At, int Length)>();
        int start = 0, line = 0;
        foreach (var row in text.Split('\n'))
        {
            var found = All(row, what, false).Select(at => (At: at, what.Length)).ToList();
            try { found.AddRange(pattern.Matches(row).Where(m => m.Length > 0).Select(m => (At: m.Index, m.Length))); }
            catch (System.Text.RegularExpressions.RegexMatchTimeoutException) { }
            int end = 0;
            while (lines != null && line + 1 < lines.Count && lines[line + 1].Start <= start) line++;
            foreach (var (at, length) in found.OrderBy(h => h.At).ThenByDescending(h => h.Length))
            {
                if (at < end || lines != null && !Seen(lines[line], start + at - lines[line].Start, row.Substring(at, length))) continue;
                res.Add((start + at, length));
                end = at + length;
            }
            start += row.Length + 1;
        }
        return res;
    }

    private static bool Seen(MdLine l, int at, string what) =>
        !(l.InTable && what.Contains('\t')) && !l.Runs.Any(r => (r.Look & (MdLook.Stays | MdLook.Bar)) != 0 && r.Start < at + what.Length && at < r.Start + r.Length);


    // The number of the first hit at or after `from`, or of the last one before it; past the end it goes on at the other one. -1 = there are none.
    public static int Next(List<int> hits, int from, bool back)
    {
        if (hits.Count == 0) return -1;
        int i = hits.BinarySearch(from);
        if (i < 0) i = ~i;
        return back ? (i + hits.Count - 1) % hits.Count : i % hits.Count;
    }

    // The given hits (some of All's) replaced, as one change; the cursor behind the last one. Null: nothing to do.
    public static MdChange? Replace(string text, List<int> hits, int length, string with, List<MdLine>? lines = null)
    {
        if (hits.Count == 0) return null;
        int start = hits[0], done = start, line = 0;
        var now = new System.Text.StringBuilder();
        foreach (int at in hits)
        {
            while (lines != null && line + 1 < lines.Count && lines[line + 1].Start <= at) line++;
            now.Append(text, done, at - done).Append(lines != null && lines[line].InTable ? Cell(with) : with);
            done = at + length;
        }
        return new(start, done - start, now.ToString(), start + now.Length, 0);
    }

    // Words that go into a cell must not make another one.
    private static string Cell(string words) => MarkdownStyle.Bar.Replace(words.Replace('\t', ' '), "\\|");
}
