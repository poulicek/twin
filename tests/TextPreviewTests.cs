using System.Text;
using Twin;

namespace Twin.Tests;

// F3 on a text or Markdown file: which files are read for it, how their bytes become text and the text the lines that are drawn.
[TestClass]
public class TextPreviewTests
{
    private static Entry E(string name, FileAttributes attr = FileAttributes.Normal) { var e = new Entry { Attr = attr }; e.Rename(name); return e; }

    private static TextDoc Read(byte[] bytes, bool markdown = false) { using var s = new MemoryStream(bytes); return TextPreview.Read(s, markdown); }
    private static string[] Texts(TextDoc d) => d.Lines.Select(l => l.Text).ToArray();
    private static TextLine Md(string text) => TextPreview.Parse(text, markdown: true).Single();

    [TestMethod] public void Text_and_markdown_files_on_this_disk_only()
    {
        Assert.IsTrue(TextPreview.Offers(E("a.txt"), @"C:\p\a.txt"));
        Assert.IsTrue(TextPreview.Offers(E("README.MD"), @"C:\p\README.MD"));
        Assert.IsTrue(TextPreview.Offers(E("a.markdown"), @"C:\p\a.markdown"));
        Assert.IsFalse(TextPreview.Offers(E("a.docx"), @"C:\p\a.docx"));
        Assert.IsFalse(TextPreview.Offers(E("a.txt"), @"onedrive:\p\a.txt"));                                      // would have to be downloaded
        Assert.IsFalse(TextPreview.Offers(E("a.txt", FileAttributes.Offline), @"C:\p\a.txt"));
        Assert.IsFalse(TextPreview.Offers(E("a.txt", (FileAttributes)0x400000), @"C:\p\a.txt"));                   // online only: reading it would fetch it
    }

    [TestMethod] public void Utf8_with_or_without_a_mark_utf16_and_the_ansi_code_page()
    {
        CollectionAssert.AreEqual(new[] { "žluťoučký" }, Texts(Read(Encoding.UTF8.GetBytes("žluťoučký"))));
        CollectionAssert.AreEqual(new[] { "žluťoučký" }, Texts(Read(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("žluťoučký")).ToArray())));
        CollectionAssert.AreEqual(new[] { "žluťoučký" }, Texts(Read(Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("žluťoučký")).ToArray())));
        Assert.AreEqual(1, Read(new byte[] { (byte)'a', 0xE8, (byte)'b' }).Lines.Count);      // not UTF-8: read with the ANSI code page, not refused
        Assert.IsFalse(Read(new byte[] { (byte)'a', 0xE8, (byte)'b' }).Lines[0].Text.Contains('\uFFFD'));
    }

    [TestMethod] public void A_file_with_zero_bytes_is_not_text_and_an_empty_one_says_so()
    {
        Assert.AreEqual("Not a text file", Read(new byte[] { 1, 0, 2, 0, 0 }).Note);
        Assert.AreEqual("Empty file", Read(Array.Empty<byte>()).Note);
    }

    [TestMethod] public void Only_the_beginning_of_a_large_file_is_read_without_splitting_a_character()
    {
        var bytes = Encoding.UTF8.GetBytes("x" + new string('ž', TextPreview.MaxBytes));      // the limit falls inside a ž
        var d = Read(bytes);
        Assert.IsTrue(d.Cut);
        Assert.IsTrue(d.Lines.All(l => l.Text.All(c => c is 'x' or 'ž')));
        Assert.IsTrue(Read(Encoding.UTF8.GetBytes(string.Join('\n', Enumerable.Range(0, TextPreview.MaxLines + 10)))).Cut);
        Assert.IsFalse(Read(Encoding.UTF8.GetBytes("a\nb\n")).Cut);
    }

    [TestMethod] public void A_text_file_keeps_its_lines_as_they_are_and_very_long_ones_are_split()
    {
        CollectionAssert.AreEqual(new[] { "# not a heading", "", "    **x**" }, TextPreview.Parse("# not a heading\r\n\r\n\t**x**\r\n", false).Select(l => l.Text).ToArray());
        var parts = TextPreview.Parse(new string('a', TextPreview.Chunk + 5), false);
        CollectionAssert.AreEqual(new[] { TextPreview.Chunk, 5 }, parts.Select(l => l.Text.Length).ToArray());
    }

    [TestMethod] public void Markdown_headings_lists_quotes_rules_and_code()
    {
        Assert.AreEqual(new TextLine(TextStyle.Heading2, "Title"), Md("## Title ##"));
        Assert.AreEqual(new TextLine(TextStyle.Item, "one", 0, "•"), Md("- one"));
        Assert.AreEqual(new TextLine(TextStyle.Item, "two", 1, "3."), Md("  3. two"));
        Assert.AreEqual(new TextLine(TextStyle.Item, "done", 0, "☑"), Md("* [x] done"));
        Assert.AreEqual(new TextLine(TextStyle.Quote, "said"), Md("> said"));
        Assert.AreEqual(TextStyle.Rule, Md("---").Style);
        var code = TextPreview.Parse("```cs\n**x** = 1;\n\n# y\n```\nafter", true);
        CollectionAssert.AreEqual(new[] { TextStyle.Code, TextStyle.Code, TextStyle.Code, TextStyle.Text }, code.Select(l => l.Style).ToArray());
        Assert.AreEqual("**x** = 1;", code[0].Text);
    }

    [TestMethod] public void Markdown_lines_of_a_paragraph_are_joined_and_inline_marks_removed()
    {
        var d = TextPreview.Parse("a **bold** and\n_italic_ `co*de` [link](http://x) ![pic](p.png)\n\nsnake_case 2 * 3 * 4", true);
        CollectionAssert.AreEqual(new[] { "a bold and italic co*de link pic", "", "snake_case 2 * 3 * 4" }, d.Select(l => l.Text).ToArray());
    }

    [TestMethod] public void Markdown_tables_keep_their_rows_and_comments_are_left_out()
    {
        var d = TextPreview.Parse("| a | b |\n|---|---|\n| 1 | 2 |\n<!-- hidden\nstill -->\nx", true);
        CollectionAssert.AreEqual(new[] { "| a | b |", "|---|---|", "| 1 | 2 |", "x" }, d.Select(l => l.Text).ToArray());
        Assert.AreEqual(TextStyle.Code, d[0].Style);
    }
}
