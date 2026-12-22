using System.Text;
using Twin;

namespace Twin.Tests;

// Markdown copied formatted: HTML for Word and the like, the words alone for a plain text box.
[TestClass]
public class MarkdownHtmlTests
{
    private static string Html(string md) => MarkdownHtml.Of(md, 0, md.Length).Html;

    [TestMethod] public void Blocks_and_looks()
    {
        Assert.AreEqual("<h2>T</h2><p><b>b</b> <i>i</i> <s>s</s> <a href=\"http://x\">l</a></p>", Html("## T\n**b** *i* ~~s~~ [l](http://x)"));
        Assert.AreEqual("<ul><li>a</li><ul><li>b</li></ul></ul><ol><li>c</li></ol>", Html("- a\n  - b\n1. c"));
        Assert.AreEqual("<hr><blockquote>q</blockquote><pre>x &lt; 1\n**y**</pre>", Html("---\n> q\n```\nx < 1\n**y**\n```"));
        Assert.AreEqual("<table border=\"1\" style=\"border-collapse:collapse\"><tr><th>k</th></tr><tr><td><b>v</b></td></tr></table>", Html("| k |\n|---|\n| **v** |"));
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
