using System.Text.RegularExpressions;

namespace Twin;

internal enum MdCmd { Bold, Italic, Strike, Code, Link, Heading1, Heading2, Heading3, Bullet, Number, Quote, Divider, Table, Indent, Outdent }

// One replacement in the text and the selection after it.
internal readonly record struct MdChange(int Start, int Length, string Text, int SelStart, int SelLength)
{
    public string On(string text) => text.Remove(Start, Length).Insert(Start, Text);
}

// What the formatting commands do to Markdown source; each is one replacement (one step of undo). Also the rules of list items: Enter, levels and numbers,
// and, as bullets are not seen, where the cursor may stand and what Backspace does there. Text has "\n" line ends. Pure. Tests: tests/MarkdownEditTests.cs.
internal static class MarkdownEdit
{
    // Whole items pasted on a list item become items beside it, at its depth: above it when the cursor is where its words begin, else below it and all that is
    // under it; an item without words is replaced. Null: not items, or not on an item: pasted as it is.
    public static MdChange? PasteItems(string text, int at, string pasted)
    {
        var added = pasted.TrimEnd('\n').Split('\n');
        var first = MarkdownStyle.Item.Match(added[0]);
        if (!first.Success) return null;
        int indent = added[0].Length - added[0].TrimStart().Length;
        if (added.Any(a => a.Length - a.TrimStart().Length < indent)) return null;
        var lines = MarkdownStyle.Of(text);
        int n = MarkdownStyle.LineAt(lines, at);
        while (n > 0 && lines[n].Block == MdBlock.Continuation) n--;
        if (n < 0 || !lines[n].IsItem) return null;
        var on = lines[n];
        var pad = on.Text[..(on.Text.Length - on.Text.TrimStart().Length)];
        var block = string.Join("\n", added.Select(a => pad + a[indent..]));
        int words = pad.Length + first.Length - indent;
        if (MarkdownStyle.Item.Match(on.Text).Length >= on.Text.Length) return new(on.Start, on.Text.Length, block, on.Start + words, 0);
        if (at <= on.Start + MarkdownLayout.WordsAt(on)) return new(on.Start, 0, block + "\n", on.Start + words, 0);
        var last = lines[MarkdownFolds.End(lines, n)];
        int end = last.Start + last.Text.Length;
        return new(end, 0, "\n" + block, end + 1 + words, 0);
    }

    // Null: nothing to do, or not here: code is left as it is, and in a table only the words of one cell take a mark.
    public static MdChange? Apply(string text, int start, int length, MdCmd cmd) => !Takes(text, start, length, cmd) ? null : cmd switch
    {
        MdCmd.Bold => Mark(text, start, length, "**"),
        MdCmd.Italic => Mark(text, start, length, "*"),
        MdCmd.Strike => Mark(text, start, length, "~~"),
        MdCmd.Code => Mark(text, start, length, "`"),
        MdCmd.Link => Link(text, start, length),
        MdCmd.Divider => Divider(text, start + length),
        MdCmd.Table => MarkdownTable.New(text, start + length),
        MdCmd.Indent or MdCmd.Outdent => Level(text, start, length, cmd == MdCmd.Indent),
        _ => Block(text, start, length, cmd),
    };

    private static bool Takes(string text, int start, int length, MdCmd cmd)
    {
        var lines = MarkdownStyle.Of(text);
        int a = MarkdownStyle.LineIndex(text, start), b = MarkdownStyle.LineIndex(text, start + Math.Max(0, length - 1));
        var touched = lines.GetRange(a, b - a + 1);
        if (touched.Any(l => MarkdownStyle.IsCode(l.Block))) return false;
        if (!touched.Any(l => l.InTable)) return true;
        return cmd is MdCmd.Bold or MdCmd.Italic or MdCmd.Strike or MdCmd.Code or MdCmd.Link && !MarkdownStyle.Bar.IsMatch(text.Substring(start, length)) && a == b;
    }

    private static bool InCode(string text, int at) => MarkdownStyle.IsCode(MarkdownStyle.Of(text)[MarkdownStyle.LineIndex(text, at)].Block);

    private static int LineStart(string t, int at) => at <= 0 ? 0 : t.LastIndexOf('\n', at - 1) + 1;
    private static int LineEnd(string t, int at) { int i = t.IndexOf('\n', at); return i < 0 ? t.Length : i; }

    // indent, then what makes the line a heading, an item or a quote
    private static readonly Regex Prefix = new(@"^(\s*)(#{1,6}[ \t]+|[-*+][ \t]+|" + MarkdownStyle.Dash + @"|" + MarkdownStyle.NotDate + @"\d{1,3}[.)][ \t]+|>[ \t]?)?");

    // ---- bold, italic, strikethrough, code ----
    // A stretch with a look: its words From..To, with its marks Open..Close.
    private sealed record Span(int Open, int From, int To, int Close);

    private const string Marks = "*_~`";

    private static MdChange? Mark(string text, int start, int length, string mark)
    {
        int end = start + length, caret = start;
        if (length == 0)
        {
            while (start > 0 && char.IsLetterOrDigit(text[start - 1])) start--;
            while (end < text.Length && char.IsLetterOrDigit(text[end])) end++;
            // (no word here: a pair of marks to type into, unless the look is on here already)
            if (start == end) return Has(text, start, mark) ? null : new(start, 0, mark + mark, start + mark.Length, 0);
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

        // What has this look already: the stretches as they are shown, with where their marks stand.
        var look = LookOf(mark);
        var lines = MarkdownStyle.Of(text);
        List<Span> Spans(int a)
        {
            var l = lines[MarkdownStyle.LineIndex(text, a)];
            var found = new List<Span>();
            foreach (var r in l.Runs.Where(r => (r.Look & look) != 0))
            {
                int from = l.Start + r.Start, to = from + r.Length;
                int open = l.Runs.Where(m => m.Look == MdLook.Mark && l.Start + m.Start + m.Length == from).Select(m => m.Length).FirstOrDefault();
                if (open > 0) found.Add(new(from - open, from, to, to + open));
            }
            return found;
        }
        // nothing but marks and spaces between two places
        bool Blank(int from, int to) { for (int i = from; i < to; i++) if (!char.IsWhiteSpace(text[i]) && !Marks.Contains(text[i])) return false; return true; }

        var parts = cores.Select(k =>
        {
            var spans = Spans(k.A);
            // (inside a word the marks are no look to Markdown, but they were put by this command)
            if (!spans.Exists(s => s.From < k.B && s.To > k.A) && On(k)) spans.Add(new(k.A - mark.Length, k.A, k.B, k.B + mark.Length));
            var around = spans.Find(s => s.From <= k.A && s.To >= k.B);
            var within = spans.Where(s => s.From < k.B && s.To > k.A).ToList();
            bool whole = around != null
                ? Blank(around.From, k.A) && Blank(k.B, around.To)
                : within.Count > 0 && within.All(s => s.From >= k.A && s.To <= k.B) && Enumerable.Range(k.A, k.B - k.A).All(i =>
                    char.IsWhiteSpace(text[i]) || Marks.Contains(text[i]) || within.Exists(s => i >= s.From && i < s.To));
            return (Core: k, Spans: spans, Around: around, Within: within, Whole: whole);
        }).ToList();
        bool off = parts.All(p => p.Whole);

        var edits = new List<(int At, int Remove, string Insert)>();
        var inner = new List<(int A, int B)>();
        void Unmark(Span s) { for (int i = 0; i < mark.Length; i++) { edits.Add((s.From - 1 - i, 1, "")); edits.Add((s.To + i, 1, "")); } }
        foreach (var p in parts)
        {
            var (a, b) = p.Core;
            inner.Add(p.Core);
            if (off)
            {
                if (p.Around != null) Unmark(p.Around); else p.Within.ForEach(Unmark);
                continue;
            }
            if (p.Around != null) continue;      // (the look around it holds: never one inside itself)
            // what has the look and lies in the words, overlaps them or stands right beside them becomes one with them
            var joined = p.Spans.Where(s => s.Open < b && s.Close > a || s.Close <= a && string.IsNullOrWhiteSpace(text[s.Close..a]) || s.Open >= b && string.IsNullOrWhiteSpace(text[b..s.Open])).ToList();
            int left = joined.Select(s => s.Open).Append(a).Min(), right = joined.Select(s => s.Close).Append(b).Max();
            if (mark != "`") while (left > 0 && text[left - 1] == '`' && right < text.Length && text[right] == '`') { left--; right++; }      // (inside code nothing counts)
            joined.ForEach(Unmark);
            edits.Add((left, 0, mark)); edits.Add((right, 0, mark));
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

    private static MdLook LookOf(string mark) => mark switch { "**" => MdLook.Bold, "*" => MdLook.Italic, "~~" => MdLook.Strike, _ => MdLook.Code };

    // Is the place inside a stretch with this look?
    private static bool Has(string text, int at, string mark)
    {
        var l = MarkdownStyle.Of(text)[MarkdownStyle.LineIndex(text, at)];
        return l.Runs.Any(r => (r.Look & LookOf(mark)) != 0 && at - l.Start > r.Start && at - l.Start < r.Start + r.Length);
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
        // right under words "---" makes them a heading for other readers of Markdown: "***" is a divider anywhere
        bool words = !empty || line > 0 && text[LineStart(text, line - 1)..(line - 1)].Trim().Length > 0;
        int from = empty ? line : stop;
        // no empty lines around it; at the end of the text a line for the cursor follows
        var s = (empty ? "" : "\n") + (words ? "***" : "---") + (stop == text.Length ? "\n" : "");
        int caret = from + s.Length + (stop == text.Length ? 0 : 1);
        return new(from, stop - from, s, caret, 0);
    }

    // ---- headings, lists, quotes, levels ----
    // The item at the cursor, moved under the one before it if that is one of the other kind at the same indent. Null: it is not.
    private static MdChange? Under(string text, int caret)
    {
        var lines = text.Split('\n');
        int i = MarkdownStyle.LineIndex(text, caret);
        var mine = Item.Match(lines[i]);
        if (!mine.Success) return null;
        var kinds = MarkdownStyle.Of(text);
        for (int k = i - 1; k >= 0 && OfList(kinds[k]); k--)
        {
            var m = Item.Match(lines[k]);
            if (!kinds[k].IsItem || m.Groups[1].Length > mine.Groups[1].Length) continue;
            return m.Groups[1].Length == mine.Groups[1].Length && Ordered(m.Groups[2].Value) != Ordered(mine.Groups[2].Value) ? Level(text, caret, 0, deeper: true) : null;
        }
        return null;
    }

    private static bool Ordered(string mark) => char.IsDigit(mark[0]);

    // A list mark just typed (the cursor behind its space) on an item of the other kind, or right below one: a sub-list starts. Null: nothing of the sort.
    public static MdChange? Nest(string text, int caret)
    {
        var lines = text.Split('\n');
        int i = MarkdownStyle.LineIndex(text, caret), line = MarkdownStyle.Offset(lines, i);
        var m = Typed.Match(lines[i]);
        if (!m.Success || caret != line + lines[i].Length || InCode(text, caret)) return null;
        var all = text;
        if (m.Groups[2].Success)      // typed behind the mark that Enter had made: it takes that one's place
        {
            if (Ordered(m.Groups[2].Value) == Ordered(m.Groups[3].Value)) return null;
            all = text[..line] + m.Groups[1].Value + m.Groups[3].Value + " " + text[caret..];
        }
        int at = caret - (text.Length - all.Length);
        if (Under(all, at) is { } c) return Change(text, c.On(all), c.SelStart, 0);
        return all == text ? null : Change(text, all, at, 0);
    }

    private static readonly Regex Typed = new(@"^(\s*)(?:([-*+]|\d{1,3}[.)])[ \t]+(?:\[[ xX]\] )?)?([-*+]|\d{1,3}[.)])[ \t]+$");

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
        int number = 0;      // the first one is 0: it goes on from the item above (Renumbered)
        bool first0 = true;
        for (int i = 0; i < lines.Length; i++)
        {
            string indent = parts[i].Groups[1].Value, mark = parts[i].Groups[2].Value, rest = lines[i][parts[i].Length..];
            if (Skip(i)) made[i] = lines[i];
            else
            {
                var now = off ? "" : cmd switch
                {
                    MdCmd.Bullet => "- ", MdCmd.Number => first0 ? "0. " : $"{++number + 1}. ", MdCmd.Quote => "> ", MdCmd.Heading1 => "# ", MdCmd.Heading2 => "## ", _ => "### ",
                };
                made[i] = (cmd is MdCmd.Bullet or MdCmd.Number ? indent : "") + now + rest;
                first0 = false;
            }
        }
        var joined = string.Join("\n", made);
        if (joined == text[first..last]) return null;
        var all = text[..first] + joined + text[last..];
        if (cmd == MdCmd.Number) all = Renumbered(all, first);
        int end = first + joined.Length + (all.Length - (text.Length - (last - first) + joined.Length));
        if (length > 0 || many) return Change(text, all, first, end - first);
        int caret = Math.Max(first, start + end - last);
        return Change(text, all, caret, 0);
    }

    // Only what differs is replaced, so that nothing else is selected or styled anew.
    internal static MdChange Change(string old, string now, int selStart, int selLength)
    {
        var (head, tail) = SameEnds.Of(old, now);
        return new(head, old.Length - head - tail, now[head..^tail], selStart, selLength);
    }

    // Where the cursor goes when an undo or a redo made `now` of `old`: it stays at the words it was at; was it on none of the changed lines, it goes
    // behind the change.
    public static int CursorAfter(string old, string now, int at)
    {
        var c = Change(old, now, 0, 0);
        int end = c.Start + c.Length, behind = c.Start + c.Text.Length;
        if (c.Length == 0 && c.Text.Length == 0) return at;
        if (at >= end) return old.IndexOf('\n', end, at - end) < 0 ? at + behind - end : behind;
        if (at <= c.Start) return old.IndexOf('\n', at, c.Start - at) < 0 ? at : behind;
        // within the change: the same line of it, with the same words behind the cursor (marks among them may have come or gone)
        static int LineEnd(string t, int from) => t.IndexOf('\n', from) is var e and >= 0 ? e : t.Length;
        int line = LineStart(now, c.Start);
        for (int i = old.AsSpan(c.Start, at - c.Start).Count('\n'); i > 0; i--)
        {
            line = LineEnd(now, line) + 1;
            if (line > behind) return behind;
        }
        string rest = old[at..LineEnd(old, at)], words = now[line..LineEnd(now, line)];
        if (words.EndsWith(rest, StringComparison.Ordinal)) return line + words.Length - rest.Length;
        int left = rest.Count(char.IsLetterOrDigit), to = words.Length;
        while (to > 0 && left > 0) if (char.IsLetterOrDigit(words[--to])) left--;
        return line + to;
    }

    // ---- list items ----
    private static Regex Item => MarkdownStyle.Item;

    private static readonly Regex Numbered = new(@"^(\s*)\d{1,3}(?=[.)][ \t])");

    internal static int Indent(string line) => line.Length - line.TrimStart(' ', '\t').Length;

    // the item a line belongs to: itself, or the one it continues (-1: none)
    private static int Owner(string[] lines, int i)
    {
        for (int k = i; k >= 0; k--)
        {
            if (Item.IsMatch(lines[k])) return k;
            if (Indent(lines[k]) < 2) break;
        }
        return -1;
    }

    // Can the line stand in a list: empty, an item, or indented as what belongs to one (code, too)?
    private static bool OfList(MdLine l) => l.Text.Trim().Length == 0 || l.IsItem || Indent(l.Text) >= 2;

    // Tab / Shift+Tab: an item (with what belongs under it) goes under the item before it, or back beside its parent. Markdown nests at the column where
    // the parent's text starts, which is why the step depends on the parent: 2 under a bullet, 3 under "1. ". Lists of both kinds nest in each other.
    private static MdChange? Level(string text, int start, int length, bool deeper)
    {
        var lines = text.Split('\n');
        int a = MarkdownStyle.LineIndex(text, start), b = MarkdownStyle.LineIndex(text, start + Math.Max(0, length - 1));
        int first = Owner(lines, a);
        if (first < 0) return null;
        int indent = Indent(lines[first]), now = -1;
        var kinds = MarkdownStyle.Of(text);
        for (int k = first - 1; k >= 0 && OfList(kinds[k]); k--)
        {
            if (!kinds[k].IsItem) continue;
            var m = Item.Match(lines[k]);
            int other = m.Groups[1].Length;
            if (deeper && other <= indent) { if (other == indent || other > indent - 1) now = other + m.Groups[2].Length + Math.Max(1, m.Groups[3].Length); break; }
            if (!deeper && other < indent) { now = other; break; }
        }
        if (!deeper && now < 0 && indent > 0) now = 0;
        if (!deeper && indent == 0)      // out of the list: the bullet or number goes
        {
            int begin = MarkdownStyle.Offset(lines, first), length1 = Item.Match(lines[first]).Length;
            var plain = text.Remove(begin, length1);
            return Change(text, plain, length == 0 ? begin : Math.Max(begin, start - length1), 0);      // (a bare cursor goes to the start)
        }
        if (now < 0 || now == indent) return null;
        int by = now - indent, last = Math.Max(b, first);
        while (last + 1 < lines.Length && lines[last + 1].Trim().Length > 0 && Indent(lines[last + 1]) > indent) last++;      // (its sub-items move along)
        int caretLine = a, column = start - MarkdownStyle.Offset(lines, a);
        for (int k = first; k <= last; k++)
            if (lines[k].Trim().Length > 0) lines[k] = by > 0 ? new string(' ', by) + lines[k] : lines[k][Math.Min(-by, Indent(lines[k]))..];
        lines[first] = Numbered.Replace(lines[first], "${1}0", 1);
        var all = Renumbered(string.Join("\n", lines), MarkdownStyle.Offset(lines, first));
        var made = all.Split('\n');
        if (length > 0 && a != b)
        {
            int from = MarkdownStyle.Offset(made, a);
            return Change(text, all, from, MarkdownStyle.Offset(made, b) + made[b].Length - from);
        }
        int caret = MarkdownStyle.Offset(made, caretLine) + Math.Clamp(column + by, 0, made[caretLine].Length);
        return Change(text, all, caret, length);
    }

    // The numbers of the list around `at` in order again: each one more than the sibling before it, a new sub-list from 1. A list that repeats one number
    // ("1. 1. 1.") is left so. 0 is an item that has just come here.
    private static string Renumbered(string text, int at)
    {
        var lines = text.Split('\n');
        var kinds = MarkdownStyle.Of(text);
        bool Part(int k) => OfList(kinds[k]);
        int i = MarkdownStyle.LineIndex(text, at), from = i;
        while (from > 0 && Part(from - 1)) from--;
        var open = new List<(int Indent, int Was, int Now)>();      // Was < 0: a bullet
        for (int k = from; k < lines.Length && (k <= i || Part(k)); k++)
        {
            var m = Item.Match(lines[k]);
            if (!kinds[k].IsItem) continue;
            int indent = m.Groups[1].Length;
            while (open.Count > 0 && open[^1].Indent > indent) open.RemoveAt(open.Count - 1);
            (int Indent, int Was, int Now)? before = open.Count > 0 && open[^1].Indent == indent ? open[^1] : null;
            if (before != null) open.RemoveAt(open.Count - 1);
            var mark = m.Groups[2].Value;
            if (!char.IsDigit(mark[0])) { open.Add((indent, -1, -1)); continue; }
            int was = int.Parse(mark[..^1]);
            int now = before is { Was: >= 0 } p ? was == 1 && p.Was == 1 ? p.Now : p.Now + 1 : open.Count > 0 ? 1 : Math.Max(1, was);
            open.Add((indent, was, now));
            if (now != was) lines[k] = m.Groups[1].Value + now + lines[k][(indent + mark.Length - 1)..];
        }
        return string.Join("\n", lines);
    }

    // Enter in a list: the next item (one with a "[ ]" box gets an empty one, an emoji in place of the bullet comes again, after a done task the square of an open one), from an empty one too. Null: an ordinary Enter.
    public static MdChange? Enter(string text, int caret)
    {
        var lines = text.Split('\n');
        int i = MarkdownStyle.LineIndex(text, caret), owner = Owner(lines, i);
        if (owner < 0 || InCode(text, caret)) return null;
        var m = Item.Match(lines[owner]);
        int line = MarkdownStyle.Offset(lines, i), box = MarkdownStyle.Box(lines[owner], m.Length);
        if (owner == i && caret < line + m.Length) return null;
        // (of the spaces behind the emoji only those before the cursor: the others come along)
        int column = owner == i ? caret - line : int.MaxValue;
        var emoji = MarkdownStyle.Of(text)[owner].Sign is { } sign && column >= sign.Start + sign.Length ? TaskMarks.Next(lines[owner][sign.Start..Math.Min(sign.End, column)], sign.Length) : "";
        // behind an item that has sub-items the new one is the first of them
        if (owner == i && caret == line + lines[i].Length && i + 1 < lines.Length && Item.Match(lines[i + 1]) is { Success: true } child && child.Groups[1].Length > m.Groups[1].Length)
            (m, box) = (child, 0);
        var begin = m.Groups[1].Value + Next(lines, owner, m) + (box > 0 ? "[ ] " : Ordered(m.Groups[2].Value) ? "" : emoji);
        var all = text[..caret] + "\n" + begin + text[caret..];
        var done = Renumbered(all, caret + 1);
        int at = caret + 1 + begin.Length;
        return Change(text, done, at, 0);
    }

    // The mark of an item that comes after or under the one in line `owner`, written as `like` is; a number is still to be put in order (0), but in a list of ones.
    private static string Next(string[] lines, int owner, Match like)
    {
        var mark = like.Groups[2].Value;
        if (Ordered(mark))
        {
            bool Ones(int k) => k >= 0 && k < lines.Length && Item.Match(lines[k]) is { Success: true } o && o.Groups[1].Value == like.Groups[1].Value && o.Groups[2].Value.StartsWith("1", StringComparison.Ordinal) && o.Groups[2].Length == 2;
            mark = (Ones(owner) && (Ones(owner - 1) || Ones(owner + 1)) ? "1" : "0") + mark[^1..];
        }
        return mark + (like.Groups[3].Length > 0 ? like.Groups[3].Value : " ");
    }

    // A new item for the one at the cursor, wherever in it that is: the next of its level, behind all that is under it, or the last one `under` it.
    // Null: no item there.
    public static MdChange? NewItem(string text, int caret, bool under)
    {
        var lines = text.Split('\n');
        int owner = Owner(lines, MarkdownStyle.LineIndex(text, caret));
        if (owner < 0 || InCode(text, caret)) return null;
        var kinds = MarkdownStyle.Of(text);
        var m = Item.Match(lines[owner]);
        string indent = m.Groups[1].Value, own = "";
        if (!under) own = MarkdownStyle.Box(lines[owner], m.Length) > 0 ? "[ ] " : kinds[owner].Sign is { } sign ? TaskMarks.Next(lines[owner].Substring(sign.Start, sign.Length), sign.Length) + " " : "";
        else if (MarkdownFolds.Child(kinds, owner) is var child and >= 0) (m, owner, indent) = (Item.Match(lines[child]), child, Item.Match(lines[child]).Groups[1].Value);
        else indent += new string(' ', m.Groups[2].Length + Math.Max(1, m.Groups[3].Length));
        int item = Owner(lines, MarkdownStyle.LineIndex(text, caret)), last = MarkdownFolds.End(kinds, item);
        int at = MarkdownStyle.Offset(lines, last) + lines[last].Length;
        var begin = indent + Next(lines, owner, m) + own;
        return Change(text, Renumbered(text[..at] + "\n" + begin + text[at..], at + 1), at + 1 + begin.Length, 0);
    }

    // The item at the cursor taken out, if it is still empty (but for an emoji or a "[ ]" box) and nothing is under it: what a new item made, taken back.
    // The cursor goes to the end of the line before. Null: not such an item.
    public static MdChange? Remove(string text, int caret)
    {
        var lines = text.Split('\n').ToList();
        int i = MarkdownStyle.LineIndex(text, caret);
        var m = Item.Match(lines[i]);
        if (!m.Success || InCode(text, caret)) return null;
        var kinds = MarkdownStyle.Of(text);
        var words = lines[i][(kinds[i].Sign?.End ?? m.Length + MarkdownStyle.Box(lines[i], m.Length))..];
        if (words.Trim().Length > 0 || MarkdownFolds.End(kinds, i) > i) return null;
        var mark = m.Groups[2].Value;
        // (the first of its level: the next one takes its number)
        bool first = true;
        for (int k = i - 1; k >= 0 && kinds[k].OfItem; k--)
            if (Item.Match(lines[k]) is { Success: true } o && o.Groups[1].Length <= m.Groups[1].Length) { first = o.Groups[1].Length < m.Groups[1].Length; break; }
        if (first && Ordered(mark) && i + 1 < lines.Count && Item.Match(lines[i + 1]) is { Success: true } next && next.Groups[1].Value == m.Groups[1].Value && Ordered(next.Groups[2].Value))
            lines[i + 1] = next.Groups[1].Value + mark[..^1] + lines[i + 1][(next.Groups[1].Length + next.Groups[2].Length - 1)..];
        lines.RemoveAt(i);
        var all = string.Join("\n", lines);
        int at = i == 0 ? 0 : MarkdownStyle.Offset(lines.ToArray(), i) - 1;
        if (all.Length > 0) all = Renumbered(all, Math.Min(all.Length, i < lines.Count && Item.IsMatch(lines[i]) ? at + (i == 0 ? 0 : 1) : at));
        if (i == 0) at = lines.Count > 0 && Item.Match(all.Split('\n')[0]) is { Success: true } top ? top.Length : 0;
        return Change(text, all, at, 0);
    }

    // Shift+Enter: a new line without a new item; in a list it stays under the item's text.
    public static MdChange NewLine(string text, int caret)
    {
        var lines = text.Split('\n');
        int owner = Owner(lines, MarkdownStyle.LineIndex(text, caret));
        var s = "\n" + (owner < 0 ? "" : new string(' ', Math.Max(2, Item.Match(lines[owner]).Length)));
        return new(caret, 0, s, caret + s.Length, 0);
    }

    // Ctrl+Enter: a new line without room below it (a hard break of Markdown: two spaces at the end). In a list it is a further line of the item, as
    // Shift+Enter makes it; in code, a heading or a quote and where nothing is before the cursor a plain line end.
    public static MdChange Break(string text, int start, int length)
    {
        var lines = text.Split('\n');
        int i = MarkdownStyle.LineIndex(text, start);
        if (length == 0 && Owner(lines, i) >= 0) return NewLine(text, start);
        int from = start, to = start + length;
        var block = MarkdownStyle.Of(text)[i].Block;
        var s = "\n";
        if (block == MdBlock.Text && text[LineStart(text, start)..start].Trim().Length > 0)
        {
            while (text[from - 1] is ' ' or '\t') from--;
            while (to < text.Length && text[to] == ' ') to++;
            s = text[from - 1] == '\\' ? "\n" : "  \n";
        }
        return new(from, to - from, s, from + s.Length, 0);
    }

    // A cursor inside the unseen beginning of a list line, or before the emoji that stands for its bullet, goes to its text, or, coming from there (going left), to the end of the line before.
    public static int Snap(List<MdLine> lines, int caret, int from)
    {
        var l = lines[MarkdownStyle.LineAt(lines, caret)];
        if (l.Block == MdBlock.Table && l.Depth == 2) return caret;      // (the table's business)
        int hidden = l.Runs.FirstOrDefault(r => r.Start == 0 && (r.Look & MdLook.Stays) != 0).Length;
        // (not over a "[ ]" box: that can be typed into)
        if (hidden > 0 && l.Sign is { } sign && MarkdownStyle.Box(l.Text, hidden) == 0) hidden = sign.End;
        if (hidden == 0 || caret >= l.Start + hidden) return caret;
        return from == l.Start + hidden && l.Start > 0 ? l.Start - 1 : l.Start + hidden;
    }

    // Shift+Tab where there is no list left: the cursor to the start of the line, and no indent before it.
    public static MdChange Home(string text, int caret)
    {
        var lines = text.Split('\n');
        int i = MarkdownStyle.LineIndex(text, caret), line = MarkdownStyle.Offset(lines, i);
        return new(line, lines[i].Length - lines[i].TrimStart().Length, "", line, 0);
    }

    // The item of the cursor's line made plain text: no indent, bullet or number, nor the emoji that stood for the bullet. Null: it is no item.
    public static MdChange? Plain(string text, int caret)
    {
        var lines = text.Split('\n');
        int i = MarkdownStyle.LineIndex(text, caret), line = MarkdownStyle.Offset(lines, i);
        var m = Item.Match(lines[i]);
        if (!m.Success || InCode(text, caret)) return null;
        var now = lines[i][m.Length..];
        if (MarkdownStyle.Of(text)[i].Sign is { } sign) now = now.Remove(sign.Start - m.Length, sign.End - sign.Start);
        return Change(text, text[..line] + now + text[(line + lines[i].Length)..], line, 0);
    }

    // Backspace at the start of an item's words (behind an emoji, too): a level back, at the first level out of the list. Of a further line of an item:
    // joined to the line before. Null: an ordinary Backspace.
    public static MdChange? Backspace(string text, int caret)
    {
        var lines = text.Split('\n');
        int i = MarkdownStyle.LineIndex(text, caret), line = MarkdownStyle.Offset(lines, i);
        var m = Item.Match(lines[i]);
        if (InCode(text, caret)) return null;
        if (!m.Success)
            return i > 0 && Owner(lines, i) >= 0 && caret == line + Indent(lines[i]) && caret > line ? new(line - 1, caret - line + 1, "", line - 1, 0) : null;
        if (caret != line + m.Length && !(MarkdownStyle.Of(text)[i].Sign is { } sign && caret == line + sign.End)) return null;
        return m.Groups[1].Length > 0 && Level(text, caret, 0, deeper: false) is { } back ? back : Plain(text, caret);
    }

    // Delete at the end of a line before a list line: its words come up, not its indent and bullet, nor the emoji that stood for the bullet. Null: an ordinary Delete.
    public static MdChange? Delete(string text, int caret)
    {
        var lines = text.Split('\n');
        int i = MarkdownStyle.LineIndex(text, caret), line = MarkdownStyle.Offset(lines, i);
        if (caret != line + lines[i].Length || i + 1 >= lines.Length || InCode(text, caret) || InCode(text, caret + 1)) return null;
        var m = Item.Match(lines[i + 1]);
        if (!m.Success && !(Owner(lines, i + 1) >= 0 && Indent(lines[i + 1]) >= 2)) return null;
        // an empty line goes as a whole: the list line keeps its bullet
        if (lines[i].Trim().Length == 0) return Change(text, text[..line] + text[(caret + 1)..], line + (m.Success ? m.Length : Indent(lines[i + 1])), 0);
        int begin = m.Success ? m.Length : Indent(lines[i + 1]);
        var words = lines[i + 1][begin..];
        if (MarkdownStyle.Of(text)[i + 1].Sign is { } sign) words = words.Remove(sign.Start - begin, sign.End - sign.Start);
        var all = text[..caret] + words + text[(caret + 1 + lines[i + 1].Length)..];
        return Change(text, Renumbered(all, caret), caret, 0);
    }
}
