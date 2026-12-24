using Twin;

namespace Twin.Tests;

// Markdown shown formatted while the text stays the source: what is a mark, what is bold, a heading, a list.
[TestClass]
public class MarkdownStyleTests
{
    private static MdLine One(string line) => MarkdownStyle.Of(line).Single();
    private static string Marks(MdLine l) => string.Join("|", l.Runs.Where(r => (r.Look & MdLook.Mark) != 0).OrderBy(r => r.Start).Select(r => l.Text.Substring(r.Start, r.Length)));
    private static string With(MdLine l, MdLook look) => string.Join("|", l.Runs.Where(r => r.Look == look).OrderBy(r => r.Start).Select(r => l.Text.Substring(r.Start, r.Length)));

    [TestMethod] public void Blocks_and_their_marks()
    {
        Assert.AreEqual((MdBlock.Heading2, "## "), (One("## Title").Block, Marks(One("## Title"))));
        Assert.AreEqual((MdBlock.Bullet, "  - ", 1), (One("  - two").Block, Marks(One("  - two")), MarkdownStyle.Of("- one\n  - two")[1].Depth));
        Assert.AreEqual((MdBlock.Number, ""), (One("3. three").Block, Marks(One("3. three"))));      // the number is seen
        Assert.AreEqual(MdLook.Mark | MdLook.Stays, One("  3. three").Runs.Single().Look);      // what makes its level is not
        Assert.AreEqual((MdBlock.Quote, "> "), (One("> said").Block, Marks(One("> said"))));
        Assert.AreEqual(MdBlock.Rule, One("---").Block);
        Assert.AreEqual(MdBlock.Table, One("| a |").Block);
    }

    [TestMethod]
    [DataRow("- ✅ done", "✅", "done")] [DataRow("  * ❤️  a ✅", "❤️", "a ✅")] [DataRow("- **⏳ wait** x", "⏳", "wait** x")] [DataRow("- 👍🏽no space", "👍🏽", "no space")] [DataRow("- 🟡", "🟡", "")]
    public void An_emoji_an_item_begins_with_is_its_bullet(string line, string emoji, string words)
    {
        var sign = One(line).Sign!.Value;
        Assert.AreEqual((emoji, words), (line.Substring(sign.Start, sign.Length), line[sign.End..]));
    }

    [TestMethod]
    [DataRow("- a ✅")] [DataRow("1. ✅ a")] [DataRow("✅ a")] [DataRow("- © a")] [DataRow("- ")]
    public void Other_lines_have_no_emoji_for_a_bullet(string line) => Assert.IsNull(One(line).Sign);

    [TestMethod] public void A_dash_right_before_a_word_is_a_bullet()
    {
        Assert.AreEqual((MdBlock.Bullet, "-"), (One("-milk").Block, Marks(One("-milk"))));
        Assert.AreEqual((MdBlock.Bullet, "  -", 1), (One("  -žluté").Block, Marks(One("  -žluté")), MarkdownStyle.Of("-one\n  -two")[1].Depth));
        foreach (var other in new[] { "-5 °C", "--flag", "-> there", "-", "a -b" }) Assert.AreEqual(MdBlock.Text, One(other).Block, other);
    }

    [TestMethod] public void Inline_marks_and_what_they_mark()
    {
        var l = One("a **bold** _it_ `co*de*` [words](http://x) ***both*** snake_case 2 * 3");
        Assert.AreEqual("bold", With(l, MdLook.Bold));
        Assert.AreEqual("it", With(l, MdLook.Italic));
        Assert.AreEqual("co*de*", With(l, MdLook.Code));
        Assert.AreEqual("words", With(l, MdLook.Link));
        Assert.AreEqual("both", With(l, MdLook.Bold | MdLook.Italic));
        Assert.AreEqual("**|**|_|_|`|`|[|](http://x)|***|***", Marks(l));
    }

    [TestMethod] public void Inside_a_code_block_nothing_is_marked_and_the_fences_are_marks()
    {
        var d = MarkdownStyle.Of("```\n**x**\n# y\n```\n# z");
        CollectionAssert.AreEqual(new[] { MdBlock.Fence, MdBlock.Code, MdBlock.Code, MdBlock.Fence, MdBlock.Heading1 }, d.Select(l => l.Block).ToArray());
        Assert.AreEqual(0, d[1].Runs.Length);
        Assert.AreEqual(4, d[1].Start);
    }
}
