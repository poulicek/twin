using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Twin;

// A stretch of Markdown source as what Word and the like paste formatted (HTML) and as its words alone. Of what was selected only its look comes from the
// marks around it, so a word inside **bold** stays bold. Lines of text, empty ones too, are one paragraph with line breaks:
// Word, merging formatting, gives each paragraph the spacing of its document. Nothing else makes a gap, as in the text shown.
// Pure; TextEditor puts it on the clipboard, TextPdf on a page. Tests: tests/MarkdownHtmlTests.cs.
internal static class MarkdownHtml
{
    private const string Tight = " style=\"margin:0\"";
    private const string Nothing = "<o:p>&nbsp;</o:p>";      // (as Word writes it: an empty line at a paragraph's end would be dropped)

    // What of a selection is copied. Inside one list item's line its beginning (the bullet or number) is copied only when the line is selected whole, from its
    // start and with the line break behind it (or it is the last line): a drag over the words may reach into the unseen mark, or take the line break.
    public static (int Start, int Length) Taken(string text, int start, int length)
    {
        int end = start + length;
        foreach (var l in MarkdownStyle.Of(text))
        {
            int stop = l.Start + l.Text.Length;
            if (start > stop) continue;
            if (l.Block is not (MdBlock.Bullet or MdBlock.Number) || end > stop + 1 || start <= l.Start && (end > stop || stop == text.Length && end == stop)) break;
            int from = Math.Max(start, l.Start + MarkdownLayout.WordsAt(l));
            return (from, Math.Max(0, Math.Min(end, stop) - from));
        }
        return (start, length);
    }

    // signs: an item that begins with an emoji is marked (class "sign"), to be drawn without a bullet
    public static (string Html, string Plain) Of(string text, int start, int length, bool signs = false)
    {
        (start, length) = Taken(text, start, length);
        int end = start + length;
        var all = MarkdownStyle.Of(text);
        var lines = all.Where(l => l.Start + l.Text.Length >= start && l.Start < end).ToList();
        if (lines.Count == 0) return ("", "");
        var html = new StringBuilder();
        var plain = new List<string>();
        // a part of one line, or an item's words without its beginning (nor the line break after it): the words only, no paragraph, heading or list around them
        if (lines.Count == 1 && (length < Words(lines[0], 0, lines[0].Text.Length).Length
            || lines[0].Block is MdBlock.Bullet or MdBlock.Number && start > lines[0].Start && end <= lines[0].Start + lines[0].Text.Length))
        {
            var l = lines[0];
            int a = start - l.Start, b = Math.Min(l.Text.Length, end - l.Start);
            return (Inline(l, a, b), Words(l, a, b));
        }

        var lists = new Stack<string>();
        string open = "";      // "p", "blockquote", "pre" or "table"
        bool empty = false;    // the last line of the open "p" is an empty one
        void Close()
        {
            if (open == "p" && empty) html.Append(Nothing);
            if (open.Length > 0) html.Append($"</{open}>");
            open = "";
        }
        void Lists(int levels, string tag, int first = 1)
        {
            while (lists.Count > levels || lists.Count == levels && levels > 0 && lists.Peek() != tag) html.Append($"</{lists.Pop()}>");
            while (lists.Count < levels) { lists.Push(tag); html.Append($"<{tag}{(first != 1 && lists.Count == levels ? $" start=\"{first}\"" : "")}{Tight}>"); }
        }
        foreach (var l in lines)
        {
            int a = Math.Clamp(start - l.Start, 0, l.Text.Length), b = Math.Clamp(end - l.Start, 0, l.Text.Length);
            bool item = l.Block is MdBlock.Bullet or MdBlock.Number or MdBlock.Continuation;
            if (!item) Lists(0, "");
            var words = Words(l, a, b);
            if (l.Block is MdBlock.Fence or MdBlock.Comment) { if (l.Block == MdBlock.Fence) Close(); continue; }
            plain.Add(l.Block switch { MdBlock.Bullet => new string(' ', 2 * l.Depth) + "• " + words, MdBlock.Number => new string(' ', 2 * l.Depth) + words.TrimStart(), _ => words });
            switch (l.Block)
            {
                case MdBlock.Heading1 or MdBlock.Heading2 or MdBlock.Heading3:
                    Close(); int n = l.Block - MdBlock.Heading1 + 1; html.Append($"<h{n}{Tight}>{Inline(l, a, b)}</h{n}>"); break;
                case MdBlock.Bullet or MdBlock.Number:
                    var mark = l.Block == MdBlock.Number ? NumberMark.Match(l.Text) : Match.Empty;
                    int number = mark.Length;      // (the list numbers itself, from its first number on)
                    Close(); Lists(l.Depth + 1, l.Block == MdBlock.Bullet ? "ul" : "ol", mark.Success ? int.Parse(mark.Groups[1].Value) : 1);
                    html.Append($"<li{(signs && l.Sign != null ? " class=\"sign\"" : "")}{Tight}>{Inline(l, Math.Max(a, number), Math.Max(b, number))}</li>"); break;
                case MdBlock.Continuation when html.Length >= 5 && html.ToString(html.Length - 5, 5) == "</li>":
                    html.Length -= 5; html.Append($"<br>{Inline(l, a, b)}</li>"); break;
                case MdBlock.Rule: Close(); html.Append("<hr>"); break;
                case MdBlock.Code:
                    if (open != "pre") { Close(); html.Append($"<pre{Tight}>"); open = "pre"; } else html.Append('\n');
                    html.Append(Encode(words)); break;
                case MdBlock.Table when l.InTable:
                    if (open != "table") { Close(); html.Append("<table border=\"1\" style=\"border-collapse:collapse\">"); open = "table"; }
                    if (l.Depth == 2) break;      // (the rule line)
                    html.Append("<tr>");
                    foreach (var (from, to) in Cells(l)) html.Append($"<td>{Inline(l, from, to).Replace("\\|", "|")}</td>");
                    html.Append("</tr>"); break;
                case MdBlock.Quote:
                    if (open != "blockquote") { Close(); html.Append("<blockquote style=\"margin:0 0 0 30pt\">"); open = "blockquote"; } else html.Append("<br>");
                    html.Append(Inline(l, a, b)); break;
                default:
                    if (open != "p") { Close(); html.Append($"<p{Tight}>"); open = "p"; } else html.Append("<br>");
                    empty = l.Text.Trim().Length == 0;
                    if (!empty) html.Append(Inline(l, a, b));
                    break;
            }
        }
        Lists(0, "");
        Close();
        return (html.ToString(), string.Join("\n", plain));
    }

    // The stretch as Markdown source that means what is seen of it: words selected whole keep their marks (bold, code, a link with its
    // address), a part of them comes without. A line whose marks are seen (`seen`, or of one link `open`) is taken as it is selected.
    public static string Source(string text, int start, int length, Func<int, bool> seen, Func<int, MdHref, bool> open)
    {
        (start, length) = Taken(text, start, length);
        var lines = MarkdownStyle.Of(text);
        var parts = new List<string>();
        for (int n = 0; n < lines.Count; n++)
        {
            var l = lines[n];
            if (l.Start > start + length || l.Start + l.Text.Length < start) continue;
            int a = Math.Max(0, start - l.Start), b = Math.Min(l.Text.Length, start + length - l.Start);
            if (seen(n) || a == 0 && b == l.Text.Length) { parts.Add(l.Text[a..b]); continue; }
            var looks = Looks(l);
            var take = new bool[l.Text.Length];
            Array.Fill(take, true, a, b - a);
            // (a mark, the words, a mark: MarkdownStyle puts them down one after the other; what is inside of others comes after them)
            for (int i = 0; i + 2 < l.Runs.Length; i++)
            {
                var (from, words, to) = (l.Runs[i], l.Runs[i + 1], l.Runs[i + 2]);
                if (from.Look != MdLook.Mark || to.Look != MdLook.Mark || (words.Look & MdLook.Mark) != 0 || from.Start + from.Length != words.Start || words.Start + words.Length != to.Start) continue;
                if (l.Hrefs.Any(h => h.Start == from.Start && open(n, h))) continue;
                bool whole = words.Length > 0 && Enumerable.Range(words.Start, words.Length).All(k => k >= a && k < b || (looks[k] & MdLook.Mark) != 0);      // (of what is seen)
                Array.Fill(take, whole, from.Start, from.Length);
                Array.Fill(take, whole, to.Start, to.Length);
            }
            parts.Add(string.Concat(l.Text.Where((_, i) => take[i])));
        }
        return string.Join("\n", parts);
    }

    private static readonly Regex NumberMark = new(@"^\s*(\d{1,3})[.)]\s+");

    // Between the pipes of a row, without the spaces around the words.
    private static IEnumerable<(int From, int To)> Cells(MdLine l)
    {
        var bars = MarkdownStyle.Bar.Matches(l.Text).Select(m => m.Index).ToList();
        if (l.Text[(bars[^1] + 1)..].Trim().Length > 0) bars.Add(l.Text.Length);
        for (int i = 0; i + 1 < bars.Count; i++)
        {
            int from = bars[i] + 1, to = bars[i + 1];
            while (from < to && char.IsWhiteSpace(l.Text[from])) from++;
            while (to > from && char.IsWhiteSpace(l.Text[to - 1])) to--;
            yield return (from, to);
        }
    }

    private static string Encode(string s) => WebUtility.HtmlEncode(s);

    private static MdLook[] Looks(MdLine l)
    {
        var looks = new MdLook[l.Text.Length];
        foreach (var r in l.Runs) for (int i = r.Start; i < r.Start + r.Length; i++) looks[i] |= r.Look;
        return looks;
    }

    // the characters that are seen
    private static string Words(MdLine l, int a, int b)
    {
        var looks = Looks(l);
        return new string(Enumerable.Range(a, Math.Max(0, b - a)).Where(i => (looks[i] & MdLook.Mark) == 0).Select(i => l.Text[i]).ToArray());
    }

    private static string Inline(MdLine l, int a, int b)
    {
        var looks = Looks(l);
        var res = new StringBuilder();
        var part = new StringBuilder();
        var look = MdLook.None; var href = "";
        void Flush()
        {
            if (part.Length == 0) return;
            var s = Encode(part.ToString()); part.Clear();
            if ((look & MdLook.Code) != 0) s = $"<code style=\"font-family:Consolas\">{s}</code>";
            if ((look & MdLook.Strike) != 0) s = $"<s>{s}</s>";
            if ((look & MdLook.Italic) != 0) s = $"<i>{s}</i>";
            if ((look & MdLook.Bold) != 0) s = $"<b>{s}</b>";
            if ((look & MdLook.Link) != 0 && href.Length > 0) s = $"<a href=\"{Encode(href)}\">{s}</a>";
            res.Append(s);
        }
        for (int i = a; i < b; i++)
        {
            if ((looks[i] & MdLook.Mark) != 0) continue;
            var to = (looks[i] & MdLook.Link) != 0 ? l.Hrefs.FirstOrDefault(h => i >= h.Words && i < h.Words + h.WordsLength).Address ?? "" : "";
            if (looks[i] != look || to != href) { Flush(); look = looks[i]; href = to; }
            part.Append(l.Text[i]);
        }
        Flush();
        return res.ToString();
    }

    // The bytes of the "HTML Format" clipboard format: a header with the places (in bytes) of the whole and of the fragment.
    public static byte[] Clip(string fragment)
    {
        const string header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        const string before = "<html xmlns:o=\"urn:schemas-microsoft-com:office:office\"><head><meta charset=\"utf-8\"></head><body><!--StartFragment-->", after = "<!--EndFragment--></body></html>";
        int head = string.Format(header, 0, 0, 0, 0).Length, from = head + before.Length, to = from + Encoding.UTF8.GetByteCount(fragment);
        return Encoding.UTF8.GetBytes(string.Format(header, head, to + after.Length, from, to) + before + fragment + after);
    }
}
