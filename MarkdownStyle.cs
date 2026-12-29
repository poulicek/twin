using System.Text.RegularExpressions;

namespace Twin;

internal enum MdBlock { Text, Heading1, Heading2, Heading3, Bullet, Number, Quote, Code, Fence, Table, Rule, Comment, Continuation }      // Continuation: a further line of a list item

// What a stretch of a line looks like. Mark: punctuation of Markdown, not seen in the formatted text; with Stays not even on the cursor's line.
[Flags] internal enum MdLook { None = 0, Mark = 1, Bold = 2, Italic = 4, Strike = 8, Code = 16, Link = 32, Stays = 64, Bar = 128 }      // Bar: a pipe of a table, there but never seen (a line is drawn over it)

internal readonly record struct MdRun(int Start, int Length, MdLook Look);      // Start counts from the line's beginning

internal readonly record struct MdSign(int Start, int Length, int End);      // the emoji a bulleted item begins with, shown in place of the bullet; End: behind the spaces after it

// A link: all of it, the words that are seen, and where it leads. A bare address in the text is its own words.
internal readonly record struct MdHref(int Start, int Length, int Words, int WordsLength, string Address)
{
    public int End => Start + Length;
}

internal sealed record MdLine(int Start, string Text, MdBlock Block, int Depth, MdRun[] Runs, int In = 0, MdSign? Sign = null)      // In: a table inside so many list items
{
    // Lines that look alike have equal keys (where they are does not matter).
    public string Key => $"{(int)Block}:{Depth}:{In}:{Text}";
    public MdHref[] Hrefs { get; init; } = [];
    // A row of a real table. A line that only starts with "|" is MdBlock.Table too, and is shown as it is typed.
    public bool InTable => Block == MdBlock.Table && Depth > 0;
    // The first line of a list item; one of its lines of words; anything that belongs to a list, tables inside an item too.
    public bool IsItem => Block is MdBlock.Bullet or MdBlock.Number;
    public bool OfItem => IsItem || Block == MdBlock.Continuation;
    public bool InList => OfItem || In > 0;
}

// How Markdown source is shown formatted while it stays the very same text: for each line its kind and which stretches are marks, bold, italic, code or
// links. Nothing is added, removed or rewritten, so saving cannot change what was not typed. Pure; TextEditor paints it. Tests: tests/MarkdownStyleTests.cs.
internal static class MarkdownStyle
{
    public static int LineIndex(string text, int at) => text.AsSpan(0, at).Count('\n');

    // The line a place of the text is in: the last one that starts at or before it (0 when there are none).
    public static int LineAt(IReadOnlyList<MdLine> lines, int at)
    {
        int low = 0, high = lines.Count - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (lines[middle].Start <= at) low = middle; else high = middle - 1;
        }
        return low;
    }

    public static int Offset(string[] lines, int i) { int at = 0; for (int k = 0; k < i; k++) at += lines[k].Length + 1; return at; }

    public static bool IsCode(MdBlock b) => b is MdBlock.Code or MdBlock.Fence or MdBlock.Comment;

    // text: with "\n" line ends
    public static List<MdLine> Of(string text)
    {
        var res = new List<MdLine>();
        string fence = "";
        bool comment = false;
        int start = 0;
        var levels = new List<int>();      // the indents of the list items that are open: a level is how many are around
        foreach (var line in text.Split('\n'))
        {
            var t = line.TrimStart();
            var runs = new List<MdRun>(); var hrefs = new List<MdHref>();
            var block = MdBlock.Text; int depth = 0, inside = 0; MdSign? sign = null;
            if (fence.Length > 0)
            {
                if (t.StartsWith(fence, StringComparison.Ordinal)) { fence = ""; block = MdBlock.Fence; runs.Add(new(0, line.Length, MdLook.Mark)); }
                else block = MdBlock.Code;
            }
            else if (comment) { block = MdBlock.Comment; comment = !t.Contains("-->"); }
            else if (t.StartsWith("<!--", StringComparison.Ordinal)) { block = MdBlock.Comment; comment = !t.Contains("-->"); }
            else if (t.StartsWith("```", StringComparison.Ordinal) || t.StartsWith("~~~", StringComparison.Ordinal)) { fence = t[..3]; block = MdBlock.Fence; runs.Add(new(0, line.Length, MdLook.Mark)); }
            else if (Heading.Match(line) is { Success: true } h)
            {
                block = h.Groups[1].Length switch { 1 => MdBlock.Heading1, 2 => MdBlock.Heading2, _ => MdBlock.Heading3 };
                runs.Add(new(0, h.Length, MdLook.Mark));
                Inline(line, h.Length, runs, hrefs);
            }
            else if (Ruler.IsMatch(t.TrimEnd())) block = MdBlock.Rule;
            else if (t.StartsWith('|')) { block = MdBlock.Table; if (line.Length - t.Length >= 2) inside = levels.Count; }
            else if (Item.Match(line) is { Success: true } i)
            {
                bool bullet = i.Groups[2].Value is "-" or "*" or "+";
                block = bullet ? MdBlock.Bullet : MdBlock.Number;
                while (levels.Count > 0 && levels[^1] >= i.Groups[1].Length) levels.RemoveAt(levels.Count - 1);
                depth = Math.Min(6, levels.Count);
                levels.Add(i.Groups[1].Length);
                // the paragraph is indented and draws the dot: what made the level is never seen
                if (bullet) runs.Add(new(0, i.Length, MdLook.Mark | MdLook.Stays));
                else if (i.Groups[1].Length > 0) runs.Add(new(0, i.Groups[1].Length, MdLook.Mark | MdLook.Stays));
                Inline(line, i.Length, runs, hrefs);
                if (bullet) sign = Sign(line, i.Length, runs);
            }
            else if (Quote.Match(line) is { Success: true } q) { block = MdBlock.Quote; runs.Add(new(0, q.Length, MdLook.Mark)); Inline(line, q.Length, runs, hrefs); }
            else if (levels.Count > 0 && line.Length - t.Length >= 2 && res.Count > 0 && res[^1].InList)
            {
                block = MdBlock.Continuation; depth = Math.Min(6, levels.Count - 1);
                runs.Add(new(0, line.Length - t.Length, MdLook.Mark | MdLook.Stays));
                Inline(line, line.Length - t.Length, runs, hrefs);
            }
            else Inline(line, 0, runs, hrefs);
            if (t.Length > 0 && inside == 0 && block is not (MdBlock.Bullet or MdBlock.Number or MdBlock.Continuation)) levels.Clear();
            res.Add(new(start, line, block, depth, runs.ToArray(), inside, sign) { Hrefs = hrefs.ToArray() });
            start += line.Length + 1;
        }
        Tables(res);
        return res;
    }

    // Rows of a real table (a rule line second) get their looks. Depth: 3 = the head row, 1 = a further row, 2 = the rule line, 0 = no table.
    private static void Tables(List<MdLine> res)
    {
        for (int i = 0; i < res.Count; i++)
        {
            // (a table begins where the lines with a pipe do)
            if (res[i].Block != MdBlock.Table || i > 0 && res[i - 1].Block == MdBlock.Table || i + 1 >= res.Count || res[i + 1].Block != MdBlock.Table || !RuleLine.IsMatch(res[i + 1].Text)) continue;
            for (int k = i; k < res.Count && res[k].Block == MdBlock.Table; k++)
            {
                var l = res[k];
                var runs = new List<MdRun>(); var hrefs = new List<MdHref>();
                if (k == i + 1) runs.Add(new(0, l.Text.Length, MdLook.Mark | MdLook.Stays));      // (Markdown wants the line; nothing is seen of it)
                else
                {
                    if (l.In > 0 && l.Text.Length > l.Text.TrimStart().Length) runs.Add(new(0, l.Text.Length - l.Text.TrimStart().Length, MdLook.Mark | MdLook.Stays));
                    Inline(l.Text, 0, runs, hrefs);
                    foreach (Match m in Bar.Matches(l.Text)) runs.Add(new(m.Index, 1, MdLook.Bar));
                }
                res[k] = l with { Depth = k == i ? 3 : k == i + 1 ? 2 : 1, Runs = runs.ToArray(), Hrefs = hrefs.ToArray() };
            }
            while (i + 1 < res.Count && res[i + 1].Block == MdBlock.Table) i++;
        }
    }

    // How long the box of a task ("[ ]", "[x]") is at that place, the space behind it included. 0: none; right before a word it is no box.
    internal static int Box(string line, int at) => TaskBox.Match(line, at, line.Length - at).Length;
    private static readonly Regex TaskBox = new(@"\G\[[ xX]\](?: |$)");

    // The emoji an item's words begin with, also inside marks (- **✅ done**).
    internal static MdSign? Sign(string line, int at, IReadOnlyList<MdRun> runs)
    {
        while (runs.FirstOrDefault(r => r.Start == at && r.Length > 0 && r.Look == MdLook.Mark) is { Length: > 0 } mark) at += mark.Length;
        var emoji = EmojiText.In(line, at, at + 1).Find(e => e.Start == at);
        if (emoji.Length == 0) return null;
        int end = at + emoji.Length;
        while (end < line.Length && line[end] == ' ') end++;
        return new(at, emoji.Length, end);
    }

    // Code first (nothing inside it counts), then links and bare addresses, then bold, italic and struck text.
    private static void Inline(string line, int from, List<MdRun> runs, List<MdHref> hrefs)
    {
        var rest = line.ToCharArray();
        Array.Fill(rest, ' ', 0, from);
        void Blank(int at, int length) => Array.Fill(rest, '\u0001', at, length);      // (taken: not looked at again, and no space beside a mark)

        foreach (Match m in CodeSpan.Matches(new string(rest)))
        {
            runs.Add(new(m.Index, 1, MdLook.Mark)); runs.Add(new(m.Index + 1, m.Length - 2, MdLook.Code)); runs.Add(new(m.Index + m.Length - 1, 1, MdLook.Mark));
            Blank(m.Index, m.Length);
        }
        foreach (Match m in Link.Matches(new string(rest)))
        {
            var words = m.Groups[1];
            runs.Add(new(m.Index, words.Index - m.Index, MdLook.Mark));
            runs.Add(new(words.Index, words.Length, MdLook.Link));
            runs.Add(new(words.Index + words.Length, m.Index + m.Length - words.Index - words.Length, MdLook.Mark));
            hrefs.Add(new(m.Index, m.Length, words.Index, words.Length, LinkTarget.Absolute(Title.Replace(m.Groups[2].Value.Trim(), "").TrimStart('<').TrimEnd('>'))));
            Blank(m.Index, words.Index - m.Index); Blank(words.Index + words.Length, m.Index + m.Length - words.Index - words.Length);
        }
        foreach (Match m in Bare.Matches(new string(rest)))
        {
            if (hrefs.Exists(h => m.Index < h.End && h.Start < m.Index + m.Length)) continue;
            var address = m.Value;
            // (what ends the sentence or closes the bracket around it is not the address's)
            while (address.Length > 0 && (".,;:!?'*_~".Contains(address[^1]) || address[^1] == ')' && address.Count(c => c == ')') > address.Count(c => c == '('))) address = address[..^1];
            if (address.EndsWith("//", StringComparison.Ordinal) || address.Length < 5) continue;
            runs.Add(new(m.Index, address.Length, MdLook.Link));
            hrefs.Add(new(m.Index, address.Length, m.Index, address.Length, LinkTarget.Absolute(address)));
            Blank(m.Index, address.Length);
        }
        for (int pass = 0; pass < 3; pass++)      // (bold around italic: found one after the other)
            foreach (Match m in Emphasis.Matches(new string(rest)))
            {
                var mark = m.Groups[1];
                var look = mark.Value switch { "~~" => MdLook.Strike, "*" or "_" => MdLook.Italic, "**" or "__" => MdLook.Bold, _ => MdLook.Bold | MdLook.Italic };
                runs.Add(new(m.Index, mark.Length, MdLook.Mark));
                runs.Add(new(m.Groups[2].Index, m.Groups[2].Length, look));
                runs.Add(new(m.Index + m.Length - mark.Length, mark.Length, MdLook.Mark));
                Blank(m.Index, mark.Length); Blank(m.Index + m.Length - mark.Length, mark.Length);
            }
    }

    // What the edit rules need to know the same way: a rule line of a table, its pipes, the beginning of a list item (indent, mark, space).
    internal static readonly Regex RuleLine = new(@"^\s*\|(\s*:?-+:?\s*\|)+\s*$");
    internal static readonly Regex Bar = new(@"(?<!\\)\|");
    private static readonly Regex Heading = new(@"^\s{0,3}(#{1,6})\s+");
    private static readonly Regex Ruler = new(@"^([-*_])(\s*\1){2,}$");
    // A "-" right before a word is a bullet, too, as people write in text files (not "-5", "--", "->"): its space (group 3) is then empty.
    internal const string Dash = @"-(?=[^\s\d\-=>|)])";
    // (a line that begins with a date, "28. 12." or "28. prosince", is no item of a numbered list)
    internal static readonly string NotDate = TextDates.LineStart;
    internal static readonly Regex Item = new(@"^(\s*)(?:([-*+]|" + NotDate + @"\d{1,3}[.)])([ \t]+)|(?<2>" + Dash + ")(?<3>))");
    private static readonly Regex Quote = new(@"^\s{0,3}>\s?(?:>\s?)*");
    private static readonly Regex CodeSpan = new(@"`[^`]+`");
    private static readonly Regex Link = new(@"!?\[([^\]]*)\]\((<[^<>]*>[^()]*|(?:[^()]|\([^()]*\))*)\)");
    private static readonly Regex Title = new(@"\s+(?:""[^""]*""|'[^']*')$");
    private static readonly Regex Bare = new(@"(?<![\w@/.])(?:https?://|www\.)[^\s<>|""`\u0001]+", RegexOptions.IgnoreCase);
    private static readonly Regex Emphasis = new(@"(?<![\w*~])(\*\*\*|\*\*|\*|___|__|_|~~)(?=\S)(.+?)(?<=\S)\1(?![\w*~])");
}
