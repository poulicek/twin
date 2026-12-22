using Twin;

namespace Twin.Tests;

// A text as the lines that are shown.
[TestClass]
public class TextLinesTests
{
    private static TextLine Md(string text) => TextLines.Of(text, markdown: true).Single();

    [TestMethod] public void A_tab_reaches_the_next_stop_of_four() => Assert.AreEqual("ab  c   d", TextLines.Of("ab\tc\td", false).Single().Text);

    [TestMethod] public void A_text_file_keeps_its_lines_as_they_are_and_very_long_ones_are_split()
    {
        CollectionAssert.AreEqual(new[] { "# not a heading", "", "    **x**" }, TextLines.Of("# not a heading\r\n\r\n\t**x**\r\n", false).Select(l => l.Text).ToArray());
        var parts = TextLines.Of(new string('a', TextLines.Chunk + 5), false);
        CollectionAssert.AreEqual(new[] { TextLines.Chunk, 5 }, parts.Select(l => l.Text.Length).ToArray());
    }

    [TestMethod] public void Markdown_headings_lists_quotes_rules_and_code()
    {
        Assert.AreEqual(new TextLine(TextStyle.Heading2, "Title"), Md("## Title ##"));
        Assert.AreEqual(new TextLine(TextStyle.Item, "one", 0, "•"), Md("- one"));
        Assert.AreEqual(new TextLine(TextStyle.Item, "two", 1, "3."), Md("  3. two"));
        Assert.AreEqual(new TextLine(TextStyle.Item, "done", 0, "☑"), Md("* [x] done"));
        Assert.AreEqual(new TextLine(TextStyle.Quote, "said"), Md("> said"));
        Assert.AreEqual(TextStyle.Rule, Md("---").Style);
        var code = TextLines.Of("```cs\n**x** = 1;\n\n# y\n```\nafter", true);
        CollectionAssert.AreEqual(new[] { TextStyle.Code, TextStyle.Code, TextStyle.Code, TextStyle.Text }, code.Select(l => l.Style).ToArray());
        Assert.AreEqual("**x** = 1;", code[0].Text);
    }

    [TestMethod] public void Markdown_lines_of_a_paragraph_are_joined_and_inline_marks_removed()
    {
        var d = TextLines.Of("a **bold** and\n_italic_ `co*de` [link](http://x) ![pic](p.png)\n\nsnake_case 2 * 3 * 4", true);
        CollectionAssert.AreEqual(new[] { "a bold and italic co*de link pic", "", "snake_case 2 * 3 * 4" }, d.Select(l => l.Text).ToArray());
    }

    [TestMethod] public void Markdown_tables_keep_their_rows_and_comments_are_left_out()
    {
        var d = TextLines.Of("| a | b |\n|---|---|\n| 1 | 2 |\n<!-- hidden\nstill -->\nx", true);
        CollectionAssert.AreEqual(new[] { "| a | b |", "|---|---|", "| 1 | 2 |", "x" }, d.Select(l => l.Text).ToArray());
        Assert.AreEqual(TextStyle.Code, d[0].Style);
    }
}
