using System.Text.RegularExpressions;

namespace Twin;

internal readonly record struct SpellWord(int Start, int Length, string Text, bool Dot)      // Dot: a full stop follows, it may be an abbreviation
{
    public int End => Start + Length;
}

// Which words of a text have their spelling checked: not addresses, paths, names of files, code, abbreviations in capitals or words with a digit.
// Of Markdown neither the marks nor code. Pure; what is right is SpellCheck's. Tests: tests/SpellWordsTests.cs.
internal static class SpellWords
{
    private const char Hidden = '\u0002';      // a mark or code beside a word: the rest of the word may be behind it

    // The words between two places (those reaching over them whole). `lines`: of Markdown, null = a plain text.
    public static List<SpellWord> In(string text, int from, int to, IReadOnlyList<MdLine>? lines)
    {
        from = Math.Clamp(from, 0, text.Length); to = Math.Clamp(to, from, text.Length);
        bool Ends(char c) => lines != null ? c == '\n' : char.IsWhiteSpace(c);
        while (from > 0 && !Ends(text[from - 1])) from--;
        while (to < text.Length && !Ends(text[to])) to++;
        var part = text[from..to];
        if (lines != null) part = Words(part, from, to, lines);

        var res = new List<SpellWord>();
        foreach (Match chunk in Chunk.Matches(part))
        {
            if (Technical.IsMatch(chunk.Value)) continue;
            foreach (Match w in Word.Matches(chunk.Value))
            {
                if (w.Length < 2 || Capitals.IsMatch(w.Value)) continue;
                int at = chunk.Index + w.Index, end = at + w.Length;
                if (at > 0 && Beside(part[at - 1]) || end < part.Length && (char.IsDigit(part[end]) || part[end] == '_') || Goes(part, at - 1, -1) || Goes(part, end, 1)) continue;
                res.Add(new(from + at, w.Length, w.Value, end < part.Length && part[end] == '.'));
            }
        }
        return res;
    }

    // The few words around one: they tell its language, also in a text that changes it from sentence to sentence.
    public static List<SpellWord> Near(List<SpellWord> words, SpellWord word) =>
        words.Where(w => w.End < word.Start).TakeLast(3).Concat(words.Where(w => w.Start > word.End).Take(3)).ToList();

    private static bool Beside(char c) => char.IsDigit(c) || c is '_' or '#' or '$' or '%';

    // Does the word go on behind a mark (**W**ord)?
    private static bool Goes(string s, int at, int step)
    {
        if (at < 0 || at >= s.Length || s[at] != Hidden) return false;
        while (at >= 0 && at < s.Length && s[at] == Hidden) at += step;
        return at >= 0 && at < s.Length && char.IsLetterOrDigit(s[at]);
    }

    // The same text with everything blanked that is not words of it.
    private static string Words(string part, int from, int to, IReadOnlyList<MdLine> lines)
    {
        var s = part.ToCharArray();
        void Blank(int start, int length, char with)
        {
            int a = Math.Max(0, start - from), b = Math.Min(s.Length, start + length - from);
            if (b > a) Array.Fill(s, with, a, b - a);
        }
        foreach (var l in lines)
        {
            if (l.Start + l.Text.Length < from) continue;
            if (l.Start > to) break;
            if (MarkdownStyle.IsCode(l.Block) || l.Block == MdBlock.Rule) { Blank(l.Start, l.Text.Length, ' '); continue; }
            foreach (Match m in Html.Matches(l.Text)) Blank(l.Start + m.Index, m.Length, ' ');
            foreach (var r in l.Runs)
                if (r.Look == MdLook.Bar || (r.Look & MdLook.Stays) != 0) Blank(l.Start + r.Start, r.Length, ' ');
                else if ((r.Look & (MdLook.Mark | MdLook.Code)) != 0) Blank(l.Start + r.Start, r.Length, Hidden);
        }
        return new string(s);
    }

    private static readonly Regex Chunk = new(@"\S+");
    private static readonly Regex Technical = new(@"://|www\.|@\w|\\\w|\w\.\w|^[^\w/]?~?/\w|/.*/|=|^--\w|\w_\w");
    private static readonly Regex Word = new(@"\p{L}[\p{L}\p{M}]*(?:['’-]\p{L}[\p{L}\p{M}]*)*");
    private static readonly Regex Capitals = new(@"[\p{L}\p{M}]\p{Lu}");      // ZIP, PDFs, GitHub
    private static readonly Regex Html = new(@"</?[A-Za-z][^>]*>|&#?\w+;");
}

// Which stretches of a shown text are underlined as misspelt, kept while the text changes. Letters typed into or beside an underlined word take its line
// over, and pasted or undone text may bring one: `Follow` notes these to be cleaned by the next `Set`. Pure. Tests: tests/SpellWordsTests.cs.
internal sealed class SpellMarks
{
    private string _text;
    private readonly List<(int Start, int End)> _stale = new();
    public List<(int Start, int End)> Marked { get; private set; } = new();

    public SpellMarks(string text) => _text = text;

    public void Follow(string now)
    {
        if (now == _text) return;
        int head = 0, tail = 0, least = Math.Min(now.Length, _text.Length);
        while (head < least && now[head] == _text[head]) head++;
        while (tail < least - head && now[^(tail + 1)] == _text[^(tail + 1)]) tail++;
        int oldEnd = _text.Length - tail, newEnd = now.Length - tail, by = now.Length - _text.Length;
        bool several = newEnd - head > 1;
        // a character typed beside an equal one: it may be either of them
        if (oldEnd == head) for (int ins = newEnd - head; head > 0 && now[head - 1] == now[head - 1 + ins]; ) head--;
        var touched = new List<(int, int)>();
        List<(int, int)> Move(List<(int Start, int End)> all)
        {
            var res = new List<(int, int)>();
            foreach (var (a, b) in all)
                if (b < head) res.Add((a, b));
                else if (a > oldEnd) res.Add((a + by, b + by));
                else touched.Add((Math.Min(a, head), Math.Max(b + by, newEnd)));
            return res;
        }
        Marked = Move(Marked);
        var stale = Move(_stale);
        if (several) touched.Add((head, newEnd));
        _stale.Clear(); _stale.AddRange(stale); _stale.AddRange(touched.Where(t => t.Item2 > t.Item1));
        _text = now;
    }

    // Between `from` and `to` exactly `wrong` are misspelt. What has to lose its line, then what has to get one.
    public (List<(int Start, int End)> Clean, List<(int Start, int End)> Underline) Set(int from, int to, IEnumerable<(int Start, int End)> wrong)
    {
        var want = wrong.ToHashSet();
        var clean = _stale.Concat(Marked.Where(m => m.End > from && m.Start < to && !want.Contains(m))).ToList();
        _stale.Clear();
        var kept = Marked.Where(m => !clean.Contains(m)).ToList();
        var line = want.Where(w => !kept.Contains(w)).Concat(kept.Where(k => clean.Any(c => c.Start < k.End && c.End > k.Start))).Order().ToList();
        Marked = kept.Union(want).Order().ToList();
        return (clean, line);
    }
}
