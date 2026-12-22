using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Twin;

internal enum TextStyle { Text, Heading1, Heading2, Heading3, Item, Quote, Code, Rule }

// One line as it is drawn (and wrapped): a list item has its mark and depth.
internal readonly record struct TextLine(TextStyle Style, string Text, int Indent = 0, string Mark = "");

// What is shown of a file. Cut: only its beginning. Note: said instead of the lines (empty, not text, cannot be read).
internal sealed record TextDoc(IReadOnlyList<TextLine> Lines, bool Cut = false, string Note = "");

// F3 on a text or Markdown file: which files are read for it, their bytes as text, the text as the lines that are drawn. Markdown is shown in its
// structure (headings, lists, quotes, code) without the inline marks; it is not a full renderer. Pure but for the stream; PaneView.Text draws it.
// Tests: tests/TextPreviewTests.cs.
internal static class TextPreview
{
    public const int MaxBytes = 256 * 1024, MaxLines = 2000, Chunk = 2000;      // (GDI draws a very long line badly: it is split)
    private const FileAttributes Away = FileAttributes.Offline | (FileAttributes)0x440000;      // a file that is not on this disk: reading it would fetch it

    public static bool IsMarkdown(Entry e) => e.Ext.Equals("md", StringComparison.OrdinalIgnoreCase) || e.Ext.Equals("markdown", StringComparison.OrdinalIgnoreCase);

    public static bool Offers(Entry e, string path) =>
        (e.Ext.Equals("txt", StringComparison.OrdinalIgnoreCase) || IsMarkdown(e)) && !OnlinePath.Is(path) && (e.Attr & Away) == 0;

    // Blocks: for a pool thread.
    public static TextDoc Load(string path, bool markdown)
    {
        try
        {
            if ((File.GetAttributes(path) & Away) != 0) return new([], Note: "Not on this PC");      // (the listing may be older than the file)
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Read(s, markdown);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new([], Note: ex.Message); }
    }

    public static TextDoc Read(Stream s, bool markdown)
    {
        var bytes = new byte[MaxBytes + 1];
        int n = s.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        bool cut = n > MaxBytes;
        if (cut) n = MaxBytes;
        if (Decode(bytes.AsSpan(0, n), cut) is not { } text) return new([], Note: "Not a text file");
        var lines = Parse(text, markdown);
        if (lines.Count > MaxLines) { lines.RemoveRange(MaxLines, lines.Count - MaxLines); cut = true; }
        return new(lines, cut, lines.Count == 0 ? "Empty file" : "");
    }

    // By the byte order mark; without one UTF-8, else the ANSI code page of Windows. null = binary. Of a cut file the last, halved character is left out.
    private static string? Decode(ReadOnlySpan<byte> bytes, bool cut)
    {
        if (bytes.StartsWith("\uFEFF"u8)) return Text(Encoding.UTF8, bytes[3..], cut);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Text(Encoding.Unicode, bytes[2..], cut);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Text(Encoding.BigEndianUnicode, bytes[2..], cut);
        if (bytes.Contains((byte)0)) return null;
        try { return Text(new UTF8Encoding(false, true), bytes, cut); }
        catch (DecoderFallbackException) { return Text(CodePagesEncodingProvider.Instance.GetEncoding(CultureInfo.CurrentCulture.TextInfo.ANSICodePage) ?? Encoding.Latin1, bytes, cut); }
    }

    private static string Text(Encoding enc, ReadOnlySpan<byte> bytes, bool cut)
    {
        var chars = new char[enc.GetMaxCharCount(bytes.Length)];
        return new string(chars, 0, enc.GetDecoder().GetChars(bytes, chars, flush: !cut));
    }

    public static List<TextLine> Parse(string text, bool markdown)
    {
        var src = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ").Split('\n').ToList();
        if (src.Count > 0 && src[^1].Length == 0) src.RemoveAt(src.Count - 1);      // (the end of the last line is not an empty one)
        var res = new List<TextLine>();
        if (!markdown) { foreach (var l in src) Add(res, TextStyle.Text, l); return res; }

        string fence = "";
        bool comment = false;
        string? para = null;      // the paragraph, quote or list item being gathered
        TextLine open = default;
        void Flush()
        {
            if (para == null) return;
            Add(res, open.Style, Inline(para), open.Indent, open.Mark); para = null;
        }
        void Begin(TextStyle style, string first, int indent = 0, string mark = "") { Flush(); open = new(style, "", indent, mark); para = first; }

        foreach (var line in src)
        {
            var t = line.Trim();
            if (fence.Length > 0)
            {
                if (t.StartsWith(fence, StringComparison.Ordinal)) fence = "";
                else Add(res, TextStyle.Code, line);
                continue;
            }
            if (comment) { comment = !t.Contains("-->"); continue; }
            if (t.StartsWith("<!--", StringComparison.Ordinal)) { Flush(); comment = !t.Contains("-->"); continue; }
            if (t.StartsWith("```", StringComparison.Ordinal) || t.StartsWith("~~~", StringComparison.Ordinal)) { Flush(); fence = t[..3]; continue; }
            if (t.Length == 0) { Flush(); if (res.Count > 0 && res[^1] != new TextLine(TextStyle.Text, "")) res.Add(new(TextStyle.Text, "")); continue; }
            if (Heading.Match(t) is { Success: true } h)
            {
                Flush();
                Add(res, h.Groups[1].Length switch { 1 => TextStyle.Heading1, 2 => TextStyle.Heading2, _ => TextStyle.Heading3 }, Inline(h.Groups[2].Value));
                continue;
            }
            if (Ruler.IsMatch(t)) { Flush(); res.Add(new(TextStyle.Rule, "")); continue; }
            if (t[0] == '|') { Flush(); Add(res, TextStyle.Code, t); continue; }      // a table: its rows as written, in the fixed-width font
            if (Item.Match(line) is { Success: true } i)
            {
                var (mark, rest) = (i.Groups[2].Value is "-" or "*" or "+" ? "•" : i.Groups[2].Value, i.Groups[3].Value);
                if (Task.Match(rest) is { Success: true } task) (mark, rest) = (task.Groups[1].Value == " " ? "☐" : "☑", rest[task.Length..]);
                Begin(TextStyle.Item, rest, Math.Min(6, (i.Groups[1].Length + 1) / 2), mark);
                continue;
            }
            if (t[0] == '>')
            {
                var q = t.TrimStart('>', ' ');
                if (para != null && open.Style == TextStyle.Quote && q.Length > 0) para += " " + q; else Begin(TextStyle.Quote, q);
                continue;
            }
            if (para != null) para += " " + t; else Begin(TextStyle.Text, t);
        }
        Flush();
        while (res.Count > 0 && res[^1] == new TextLine(TextStyle.Text, "")) res.RemoveAt(res.Count - 1);
        return res;
    }

    private static void Add(List<TextLine> res, TextStyle style, string text, int indent = 0, string mark = "")
    {
        for (int at = 0; ; at += Chunk, mark = "")
        {
            if (text.Length - at <= Chunk) { res.Add(new(style, text[at..], indent, mark)); return; }
            res.Add(new(style, text.Substring(at, Chunk), indent, mark));
        }
    }

    // Links and pictures as their words, then the marks of bold, italic and struck text; what is in `code` stays as it is.
    private static string Inline(string s)
    {
        var parts = s.Split('`');
        for (int i = 0; i < parts.Length; i += 2)
            parts[i] = Emphasis.Replace(Link.Replace(parts[i], "$1"), "$2");
        return string.Concat(parts);
    }

    private static readonly Regex Heading = new(@"^(#{1,6})\s+(.*?)(?:\s+#+)?$");
    private static readonly Regex Ruler = new(@"^([-*_])(\s*\1){2,}$");
    private static readonly Regex Item = new(@"^(\s*)([-*+]|\d{1,3}[.)])\s+(.*)$");
    private static readonly Regex Task = new(@"^\[([ xX])\]\s+");
    private static readonly Regex Link = new(@"!?\[([^\]]*)\]\([^)]*\)");
    private static readonly Regex Emphasis = new(@"(?<![\w*~])(\*\*\*|\*\*|\*|___|__|_|~~)(?=\S)(.+?)(?<=\S)\1(?![\w*~])");
}
