using System.Text.RegularExpressions;

namespace Twin;

internal enum MdCmd { Bold, Italic, Strike, Code, Link, Heading1, Heading2, Heading3, Bullet, Number, Quote, Divider, Indent, Outdent }

// One replacement in the text and the selection after it.
internal readonly record struct MdChange(int Start, int Length, string Text, int SelStart, int SelLength);

// What the formatting commands do to Markdown source; each is one replacement (one step of undo). Also the two rules of list items, whose bullets are not
// seen: where the cursor may stand and what Backspace does there. Text has "\n" line ends. Pure. Tests: tests/MarkdownEditTests.cs.
internal static class MarkdownEdit
{
    public static MdChange? Apply(string text, int start, int length, MdCmd cmd) => cmd switch
    {
        MdCmd.Bold => Mark(text, start, length, "**"),
        MdCmd.Italic => Mark(text, start, length, "*"),
        MdCmd.Strike => Mark(text, start, length, "~~"),
        MdCmd.Code => Mark(text, start, length, "`"),
        MdCmd.Link => Link(text, start, length),
        MdCmd.Divider => Divider(text, start + length),
        _ => Block(text, start, length, cmd),
    };

    private static int LineStart(string t, int at) => at <= 0 ? 0 : t.LastIndexOf('\n', at - 1) + 1;
    private static int LineEnd(string t, int at) { int i = t.IndexOf('\n', at); return i < 0 ? t.Length : i; }

    // indent, then what makes the line a heading, an item or a quote
    private static readonly Regex Prefix = new(@"^(\s*)(#{1,6}[ \t]+|[-*+][ \t]+|\d{1,3}[.)][ \t]+|>[ \t]?)?");

    // ---- bold, italic, strikethrough, code ----
    private const string Marks = "*_~`";

    private static MdChange? Mark(string text, int start, int length, string mark)
    {
        int end = start + length, caret = start;
        if (length == 0)
        {
            while (start > 0 && char.IsLetterOrDigit(text[start - 1])) start--;
            while (end < text.Length && char.IsLetterOrDigit(text[end])) end++;
            if (start == end) return new(start, 0, mark + mark, start + mark.Length, 0);
        }
        // the words of each line, without the marks and spaces around them
        var cores = new List<(int A, int B)>();
        for (int line = LineStart(text, start); line <= end; line = LineEnd(text, line) + 1)
        {
            int stop = LineEnd(text, line);
            int a = Math.Max(start, line + Prefix.Match(text[line..stop]).Length), b = Math.Min(end, stop);
            while (a < b && (char.IsWhiteSpace(text[a]) || Marks.Contains(text[a]))) a++;
            while (b > a && (char.IsWhiteSpace(text[b - 1]) || Marks.Contains(text[b - 1]))) b--;
            if (a < b) cores.Add((a, b));
            if (stop == text.Length) break;
        }
        if (cores.Count == 0) return null;

        char c = mark[0];
        bool Same(char x) => x == c || c == '*' && x == '_';
        List<int> Around(int from, int step)      // where the marks of this kind stand next to a core (other marks are passed over)
        {
            var at = new List<int>();
            for (int i = from; i >= 0 && i < text.Length && Marks.Contains(text[i]); i += step) if (Same(text[i])) at.Add(i);
            return at;
        }
        bool On((int A, int B) k)
        {
            int n = Math.Min(Around(k.A - 1, -1).Count, Around(k.B, 1).Count);
            return mark switch { "*" => n % 2 == 1, "`" => n >= 1, _ => n >= 2 };
        }
        bool off = cores.All(On);

        var edits = new List<(int At, int Remove, string Insert)>();
        var inner = new List<(int A, int B)>();
        foreach (var k in cores)
        {
            var (a, b) = k;
            if (off) foreach (var i in Around(a - 1, -1).Take(mark.Length).Concat(Around(b, 1).Take(mark.Length))) edits.Add((i, 1, ""));
            else if (!On(k))
            {
                if (mark != "`") while (a > 0 && text[a - 1] == '`' && b < text.Length && text[b] == '`') { a--; b++; }      // (inside code nothing counts)
                edits.Add((a, 0, mark)); edits.Add((b, 0, mark));
            }
            inner.Add(k);
        }
        if (edits.Count == 0) return null;
        edits.Sort((x, y) => x.At != y.At ? x.At.CompareTo(y.At) : x.Remove.CompareTo(y.Remove));

        // where a place of the old text is afterwards (`after`: behind what was inserted there)
        int Moved(int p, bool after) => p + edits.Sum(e => e.Remove > 0 ? e.At < p ? -e.Remove : 0 : e.At < p || e.At == p && after ? e.Insert.Length : 0);
        int lo = edits[0].At, hi = edits.Max(e => e.At + e.Remove);
        var s = text[lo..hi];
        for (int i = edits.Count - 1; i >= 0; i--) s = s.Remove(edits[i].At - lo, edits[i].Remove).Insert(edits[i].At - lo, edits[i].Insert);
        int selA = Moved(inner[0].A, true), selB = Moved(inner[^1].B, false);
        if (length == 0) return new(lo, hi - lo, s, Math.Clamp(Moved(caret, true), selA, selB), 0);
        return new(lo, hi - lo, s, selA, selB - selA);
    }

    private static MdChange? Link(string text, int start, int length)
    {
        var sel = text.Substring(start, length);
        if (sel.Contains('\n')) return null;
        if (sel.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || sel.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return new(start, length, $"[text]({sel})", start + 1, 4);
        return new(start, length, $"[{sel}](url)", start + length + 3, 3);
    }

    private static MdChange Divider(string text, int at)
    {
        int line = LineStart(text, at), stop = LineEnd(text, at);
        bool empty = text[line..stop].Trim().Length == 0;
        bool above = line == 0 || text[LineStart(text, line - 1)..(line - 1)].Trim().Length == 0;      // the line before is empty
        int from = empty ? line : stop;
        var s = (empty ? above ? "" : "\n" : "\n\n") + "---\n";
        int caret = from + s.Length;
        return new(from, stop - from, s, caret, 0);
    }

    // ---- headings, lists, quotes, levels ----
    private static MdChange? Block(string text, int start, int length, MdCmd cmd)
    {
        int first = LineStart(text, start), last = LineEnd(text, length > 0 && text[start + length - 1] == '\n' ? start + length - 1 : start + length);
        var lines = text[first..last].Split('\n');
        var parts = lines.Select(l => Prefix.Match(l)).ToArray();
        bool many = lines.Length > 1;
        bool Skip(int i) => many && lines[i].Trim().Length == 0;
        bool Is(string mark) => cmd switch
        {
            MdCmd.Bullet => mark.Length > 0 && "-*+".Contains(mark[0]),
            MdCmd.Number => mark.Length > 0 && char.IsDigit(mark[0]),
            MdCmd.Quote => mark.StartsWith('>'),
            MdCmd.Heading1 => mark.TrimEnd() == "#",
            MdCmd.Heading2 => mark.TrimEnd() == "##",
            MdCmd.Heading3 => mark.TrimEnd() == "###",
            _ => false,
        };
        bool off = Enumerable.Range(0, lines.Length).Where(i => !Skip(i)).All(i => Is(parts[i].Groups[2].Value));

        var made = new string[lines.Length];
        int number = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            string indent = parts[i].Groups[1].Value, mark = parts[i].Groups[2].Value, rest = lines[i][parts[i].Length..];
            bool item = mark.Length > 0 && ("-*+".Contains(mark[0]) || char.IsDigit(mark[0]));
            if (Skip(i)) made[i] = lines[i];
            else if (cmd is MdCmd.Indent or MdCmd.Outdent)
            {
                int step = item && char.IsDigit(mark[0]) ? 3 : 2;
                made[i] = cmd == MdCmd.Indent ? new string(' ', step) + lines[i] : lines[i][Math.Min(step, indent.Length)..];
            }
            else
            {
                var now = off ? "" : cmd switch
                {
                    MdCmd.Bullet => "- ", MdCmd.Number => $"{++number}. ", MdCmd.Quote => "> ", MdCmd.Heading1 => "# ", MdCmd.Heading2 => "## ", _ => "### ",
                };
                made[i] = (cmd is MdCmd.Bullet or MdCmd.Number ? indent : "") + now + rest;
            }
        }
        var joined = string.Join("\n", made);
        if (joined == text[first..last]) return null;
        if (length > 0 || many) return new(first, last - first, joined, first, joined.Length);
        int caret = Math.Max(first, start + joined.Length - (last - first));
        return new(first, last - first, joined, caret, 0);
    }

    // ---- list items (their marks are never seen) ----
    private static readonly Regex Hidden = new(@"^(\s*[-*+][ \t]+|\s+(?=\d{1,3}[.)][ \t]))");

    // A cursor inside the unseen beginning of an item goes to its text, or, coming from there (going left), to the end of the line before.
    public static int Snap(string text, int caret, int from)
    {
        int line = LineStart(text, caret), hidden = Hidden.Match(text[line..LineEnd(text, caret)]).Length;
        if (hidden == 0 || caret >= line + hidden) return caret;
        return from == line + hidden && line > 0 ? line - 1 : line + hidden;
    }

    // Backspace at the start of an item's text: one level out, at the first level no item any more. Null: an ordinary Backspace.
    public static MdChange? Backspace(string text, int caret)
    {
        int line = LineStart(text, caret);
        var m = Prefix.Match(text[line..LineEnd(text, caret)]);
        var mark = m.Groups[2].Value;
        if (mark.Length == 0 || !"-*+".Contains(mark[0]) || caret != line + m.Length) return null;
        int indent = m.Groups[1].Length;
        var now = indent > 0 ? new string(' ', Math.Max(0, indent - 2)) + mark : "";
        return new(line, m.Length, now, line + now.Length, 0);
    }
}
