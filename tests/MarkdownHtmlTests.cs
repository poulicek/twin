using System.Text;
using Twin;

namespace Twin.Tests;

// Markdown copied formatted: HTML for Word and the like, the words alone for a plain text box.
[TestClass]
public class MarkdownHtmlTests
{
    private const string Empty = "<p><o:p>&nbsp;</o:p></p>";
    private static string Html(string md, bool signs = false) => MarkdownHtml.Of(md, 0, md.Length, signs).Html.Replace(" style=\"margin:0\"", "").Replace(" style=\"margin:0 0 0 30pt\"", "");

    // Word drops empty paragraphs and makes gaps around others: the empty lines have to be there, and nothing else may make a gap.
    // Lines are breaks in one paragraph: merging formatting, Word gives every paragraph the document's own spacing.
    [TestMethod]
    [DataRow(2, 3, "one")] [DataRow(2, 4, "one")] [DataRow(0, 5, "one")]      // the words, with the line break, dragged back into the mark
    [DataRow(0, 6, "• one")]
    public void An_item_is_copied_with_its_bullet_only_when_taken_whole(int start, int length, string plain) =>
        Assert.AreEqual(plain, MarkdownHtml.Of("- one\n- two", start, length).Plain);

    [TestMethod]
    [DataRow(2, "- x\n- a\n  - b\n- c")]
    [DataRow(3, "- a\n  - b\n- x\n- c")]
    [DataRow(8, "- a\n  - x\n  - b\n- c")]      // where the words of the sub-item begin: above it
    public void Pasted_items_go_beside_the_item(int at, string now)
    {
        const string text = "- a\n  - b\n- c";
        var c = MarkdownEdit.PasteItems(text, at, "- x\n")!.Value;
        Assert.AreEqual(now, text.Remove(c.Start, c.Length).Insert(c.Start, c.Text));
    }

    [TestMethod] public void Empty_lines_stay()
    {
        Assert.AreEqual("<p>a<br><br><br>b<br>c</p>", Html("a\n\n\nb\nc"));
        Assert.AreEqual("<h1>T</h1>" + Empty + "<ul><li>a</li></ul><p><br>b<br><o:p>&nbsp;</o:p></p><h1>c</h1>", Html("# T\n\n- a\n\nb\n\n# c"));
        Assert.AreEqual("<pre>a\n\nb</pre>", Html("```\na\n\nb\n```"));
        Assert.AreEqual("a\n\n\nb", MarkdownHtml.Of("a\n\n\nb", 0, 6).Plain);
        Assert.AreEqual("<p style=\"margin:0\">a</p>", MarkdownHtml.Of("a", 0, 1).Html);
    }

    [TestMethod] public void A_list_goes_on_with_its_number_behind_an_empty_line() =>
        Assert.AreEqual("<ol><li>a</li></ol>" + Empty + "<ol start=\"2\"><li>b</li><li>c</li></ol>", Html("1. a\n\n2. b\n3. c"));

    [TestMethod] public void Items_with_an_emoji_for_a_bullet_are_marked_only_when_asked()
    {
        Assert.AreEqual("<ul><li>✅ a</li></ul>", Html("- ✅ a"));
        Assert.AreEqual("<ul><li class=\"sign\">✅ a</li><li>b</li></ul>", Html("- ✅ a\n- b", true));
    }

    [TestMethod] public void A_line_that_only_starts_like_a_table_keeps_its_pipes()
    {
        var html = MarkdownHtml.Of("|x| = y", 0, 7).Html;
        Assert.IsFalse(html.Contains("<table"), html); StringAssert.Contains(html, "|x| = y");
    }

    [TestMethod] public void Blocks_and_looks()
    {
        Assert.AreEqual("<h2>T</h2><p><b>b</b> <i>i</i> <s>s</s> <a href=\"http://x\">l</a></p>", Html("## T\n**b** *i* ~~s~~ [l](http://x)"));
        Assert.AreEqual("<ul><li>a</li><ul><li>b</li></ul></ul><ol><li>c</li></ol>", Html("- a\n  - b\n1. c"));
        Assert.AreEqual("<hr><blockquote>q</blockquote><pre>x &lt; 1\n**y**</pre>", Html("---\n> q\n```\nx < 1\n**y**\n```"));
        Assert.AreEqual("<table border=\"1\" style=\"border-collapse:collapse\"><tr><td>k</td></tr><tr><td><b>v</b></td></tr></table>", Html("| k |\n|---|\n| **v** |"));
    }

    [TestMethod] public void A_part_of_a_line_keeps_its_look_and_no_paragraph()
    {
        var md = "a **bold** word";
        Assert.AreEqual(("<b>bold</b>", "bold"), MarkdownHtml.Of(md, md.IndexOf("bold", StringComparison.Ordinal), 4));
        Assert.AreEqual("a bold word", MarkdownHtml.Of(md, 0, md.Length).Plain);
    }

    [TestMethod] public void The_clipboard_form_says_where_the_fragment_is()
    {
        var bytes = MarkdownHtml.Clip("<p>žluť</p>");
        var s = Encoding.UTF8.GetString(bytes);
        int At(string name) => int.Parse(s.Substring(s.IndexOf(name + ":", StringComparison.Ordinal) + name.Length + 1, 10));
        Assert.AreEqual("<p>žluť</p>", Encoding.UTF8.GetString(bytes, At("StartFragment"), At("EndFragment") - At("StartFragment")));
        Assert.AreEqual(bytes.Length, At("EndHTML"));
    }
}
