using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Twin;

// An EPUB book as a text to be read: its chapters in reading order, turned into the Markdown the F3 view shows (headings, lists, quotes, bold, italic,
// web links). No pictures, fonts or styles of the book, and never written back. Knows nothing about drawing. Tests: tests/EpubTextTests.cs.
internal static class EpubText
{
    private const int MaxDownload = 64 << 20;      // a book of a service without seeking is copied into memory
    private const int MaxChapter = 4 << 20;        // of one chapter no more is unpacked

    public static bool Is(string path) => Path.GetExtension(path).Equals(".epub", StringComparison.OrdinalIgnoreCase);

    // Blocks: for a pool thread. As TextFile.Load: Note is said instead of the text, Cut = only the beginning.
    public static TextFile Load(string path, int limit = TextFile.PreviewBytes)
    {
        try
        {
            if (OnlinePath.Is(path))
            {
                using var from = OnlineServices.Require(path).OpenRead(path);
                var copy = new MemoryStream();
                var chunk = new byte[81920];
                for (int n; (n = from.Read(chunk)) > 0;)
                {
                    if (copy.Length + n > MaxDownload) return Instead("Too large to preview");
                    copy.Write(chunk, 0, n);
                }
                return Read(copy, limit);
            }
            path = ArchivePreview.Local(path);      // (a book inside an archive: its copy)
            if ((File.GetAttributes(path) & (FileAttributes)0x441000) == FileAttributes.Offline) return Instead("Not on this PC");
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Read(s, limit);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OnlineException) { return Instead(ex.Message); }
    }

    // `limit`: about how many characters of the beginning are taken. The stream must seek.
    public static TextFile Read(Stream s, int limit = TextFile.PreviewBytes)
    {
        try
        {
            s.Position = 0;
            using var zip = new ZipArchive(s, ZipArchiveMode.Read, leaveOpen: true);
            var root = Xml(zip, "META-INF/container.xml")?.Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile")?.Attribute("full-path")?.Value;
            var package = root == null ? null : Xml(zip, root);
            if (package == null) return Instead("Not a readable EPUB book");
            var items = package.Descendants().Where(e => e.Name.LocalName == "item")
                .GroupBy(e => (string?)e.Attribute("id") ?? "").ToDictionary(g => g.Key, g => (string?)g.First().Attribute("href") ?? "");
            var locked = Xml(zip, "META-INF/encryption.xml")?.Descendants().Where(e => e.Name.LocalName == "CipherReference")
                .Select(e => Uri.UnescapeDataString((string?)e.Attribute("URI") ?? "")).ToHashSet() ?? new();
            var text = new StringBuilder();
            bool cut = false;
            foreach (var chapter in package.Descendants().Where(e => e.Name.LocalName == "itemref"))
            {
                if (text.Length >= limit) { cut = true; break; }
                if (!items.TryGetValue((string?)chapter.Attribute("idref") ?? "", out var href) || href.Length == 0) continue;
                var name = Resolve(root!, href);
                if (locked.Contains(name)) return Instead("Protected book (DRM): it cannot be shown");
                if (Source(zip, name) is not { } source) continue;
                var part = Markdown(source);
                if (part.Length == 0) continue;
                if (text.Length > 0) text.Append("\n\n");
                text.Append(part);
            }
            if (text.Length > limit)
            {
                int end = limit;
                while (end > 0 && text[end - 1] != '\n') end--;
                if (end == 0) end = char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit;
                text.Length = end;
                cut = true;
            }
            return text.Length == 0 ? Instead("No text in this book") : new(text.ToString().TrimEnd('\n'), Encoding.UTF8, cut);
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or NotSupportedException or ArgumentException) { return Instead("Not a readable EPUB book"); }
    }

    private static TextFile Instead(string note) => new("", Encoding.UTF8, Note: note);

    // A path inside the book: `href` is relative to the file that names it, with %20 and the like.
    private static string Resolve(string from, string href)
    {
        var parts = from.Split('/').SkipLast(1).ToList();
        foreach (var p in Uri.UnescapeDataString(href.Split('#')[0]).Split('/'))
            if (p == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
            else if (p is not ("" or ".")) parts.Add(p);
        return string.Join('/', parts);
    }

    private static string? Source(ZipArchive zip, string name)
    {
        if (zip.GetEntry(name) is not { } entry) return null;
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);      // (a byte order mark says otherwise)
        var buffer = new char[(int)Math.Min(MaxChapter, entry.Length + 1)];
        return new string(buffer, 0, reader.ReadBlock(buffer));
    }

    // XHTML names characters (&nbsp;) by its DTD, which is not read: they are put in first.
    private static XDocument Parse(string source)
    {
        source = Named.Replace(source, m => m.Groups[1].Value is "amp" or "lt" or "gt" or "quot" or "apos" ? m.Value : WebUtility.HtmlDecode(m.Value).Replace("&", "&amp;"));
        using var reader = XmlReader.Create(new StringReader(source), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static XDocument? Xml(ZipArchive zip, string name) => Source(zip, name) is { } s ? Parse(s) : null;

    // One chapter. One that is not well formed is shown as its bare words.
    private static string Markdown(string source)
    {
        var w = new Writer();
        try
        {
            var page = Parse(source);
            if (page.Root is { } html) Walk(html.Elements().FirstOrDefault(e => e.Name.LocalName == "body") ?? html, w);
        }
        catch (XmlException)
        {
            foreach (var line in Tag.Replace(Hidden.Replace(source, ""), "\n").Split('\n')) { w.Words(WebUtility.HtmlDecode(line)); w.Break(); }
        }
        return w.Done();
    }

    private static void Walk(XElement element, Writer w)
    {
        foreach (var node in element.Nodes())
        {
            if (node is XText t) { w.Words(t.Value); continue; }
            if (node is not XElement e) continue;
            var name = e.Name.LocalName.ToLowerInvariant();
            switch (name)
            {
                case "script" or "style" or "head" or "svg": break;
                case "br": w.Break(); break;
                case "hr": w.Block(); w.Raw("---"); w.Block(); break;
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    w.Block(); w.Begin(new string('#', Math.Min(3, name[1] - '0')) + " "); Walk(e, w); w.Block(); break;
                case "ul" or "ol":
                    if (w.Lists++ == 0) w.Block(); else w.Break();
                    int number = 0;
                    foreach (var li in e.Elements().Where(c => c.Name.LocalName == "li"))
                    {
                        w.Break();
                        w.Begin(new string(' ', 3 * (w.Lists - 1)) + (name == "ol" ? $"{++number}. " : "- "));
                        Walk(li, w);
                    }
                    if (--w.Lists == 0) w.Block(); else w.Break();
                    break;
                case "pre":
                    w.Block(); w.Raw("```\n" + e.Value.Replace("\r", "").Trim('\n') + "\n```"); w.Block(); break;
                case "blockquote": w.Block(); w.Quotes++; Walk(e, w); w.Quotes--; w.Block(); break;
                case "em" or "i": w.Marked("*", () => Walk(e, w)); break;
                case "strong" or "b": w.Marked("**", () => Walk(e, w)); break;
                case "a" when (string?)e.Attribute("href") is { } href && Web.IsMatch(href):
                    w.Marked("[", () => Walk(e, w), "](" + href.Replace(" ", "%20").Replace("(", "%28").Replace(")", "%29") + ")"); break;
                case "td" or "th": if (e.ElementsBeforeSelf().Any()) w.Words(" · "); Walk(e, w); break;
                case "tr": w.Break(); Walk(e, w); w.Break(); break;
                case "p" when w.Lists > 0: Walk(e, w); w.Words(" "); break;
                case "p" or "div" or "section" or "article" or "table" or "figure" or "figcaption" or "header" or "footer" or "aside" or "nav" or "dt" or "dd":
                    w.Block(); Walk(e, w); w.Block(); break;
                default: Walk(e, w); break;
            }
        }
    }

    // Lines of Markdown as they come from the pieces of a page: spaces run together, an empty line between blocks.
    private sealed class Writer
    {
        private readonly StringBuilder _all = new(), _line = new();
        private string _prefix = "";
        private bool _gap;
        public int Lists, Quotes;

        public void Begin(string prefix) => _prefix = prefix;

        public void Words(string text)
        {
            foreach (char c in text)
                if (c is ' ' or '\t' or '\r' or '\n') { if (_line.Length > 0 && _line[^1] != ' ') _line.Append(' '); }
                else if (c != '\u00AD') _line.Append(c);      // (soft hyphens: they would break up words to be found)
        }

        // Marks go right around the words; with no words, or words of several lines, there are none.
        public void Marked(string open, Action words, string? close = null)
        {
            int from = _line.Length, lines = _all.Length;
            words();
            if (_all.Length != lines || _line.Length <= from) return;
            int end = _line.Length;
            while (from < end && _line[from] == ' ') from++;
            while (end > from && _line[end - 1] == ' ') end--;
            if (end == from) return;
            _line.Insert(end, close ?? open);
            _line.Insert(from, open);
        }

        public void Break()
        {
            var s = _line.ToString().Trim();
            _line.Clear();
            if (s.Length == 0) return;
            Raw((Quotes > 0 ? "> " : "") + _prefix + s);
            _prefix = "";
        }

        public void Block()
        {
            Break();
            if (Lists == 0) _gap = true;
        }

        public void Raw(string line)
        {
            if (_all.Length > 0) _all.Append(_gap ? "\n\n" : "\n");
            _gap = false;
            _all.Append(line);
        }

        public string Done() { Break(); return _all.ToString(); }
    }

    private static readonly Regex Named = new(@"&([a-zA-Z][a-zA-Z0-9]*);");
    private static readonly Regex Web = new(@"^(https?://|mailto:)", RegexOptions.IgnoreCase);
    private static readonly Regex Hidden = new(@"<(head|style|script)\b.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
    private static readonly Regex Tag = new(@"<[^>]*>");
}
