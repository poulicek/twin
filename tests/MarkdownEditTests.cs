using Twin;

namespace Twin.Tests;

// The formatting commands on Markdown source. In these strings [ ] is the selection, | the cursor.
[TestClass]
public class MarkdownEditTests
{
    private static (string Text, int Start, int Length) Read(string s)
    {
        int a = s.IndexOf('['), b = s.IndexOf(']');
        if (a >= 0) return (s.Remove(b, 1).Remove(a, 1), a, b - a - 1);
        int c = s.IndexOf('|'); return (s.Remove(c, 1), c, 0);
    }
    private static string Show(string t, int start, int length) => length == 0 ? t.Insert(start, "|") : t.Insert(start + length, "]").Insert(start, "[");
    private static string Done(string s, MdCmd cmd)
    {
        var (t, at, n) = Read(s);
        if (MarkdownEdit.Apply(t, at, n, cmd) is not { } c) return s;
        return Show(t.Remove(c.Start, c.Length).Insert(c.Start, c.Text), c.SelStart, c.SelLength);
    }

    [TestMethod] public void Bold_on_and_off()
    {
        Assert.AreEqual("a **[word]** b", Done("a [word] b", MdCmd.Bold));
        Assert.AreEqual("a [word] b", Done("a **[word]** b", MdCmd.Bold));
        Assert.AreEqual("a [word] b", Done("a [**word**] b", MdCmd.Bold));
        Assert.AreEqual("a **w|ord** b", Done("a w|ord b", MdCmd.Bold));      // no selection: the word
        Assert.AreEqual("a **|** b", Done("a | b", MdCmd.Bold));
    }

    [TestMethod] public void Italic_and_bold_share_the_asterisk()
    {
        Assert.AreEqual("***[x]***", Done("**[x]**", MdCmd.Italic));
        Assert.AreEqual("**[x]**", Done("***[x]***", MdCmd.Italic));
        Assert.AreEqual("*[x]*", Done("***[x]***", MdCmd.Bold));
    }

    [TestMethod] public void Strikethrough_and_code()
    {
        Assert.AreEqual("~~[x y]~~", Done("[x y]", MdCmd.Strike));
        Assert.AreEqual("**[x]**", Done("~~**[x]**~~", MdCmd.Strike));
        Assert.AreEqual("`[x]`", Done("[x]", MdCmd.Code));
    }

    [TestMethod] public void Several_lines_are_marked_one_by_one_and_keep_their_beginnings()
    {
        Assert.AreEqual("- **[one**\n\n## **two]**", Done("- [one\n\n## two]", MdCmd.Bold));
        Assert.AreEqual("- [one\n\n## two]", Done("- **[one**\n\n## **two]**", MdCmd.Bold));
    }

    [TestMethod] public void Headings_lists_and_quotes()
    {
        Assert.AreEqual("## ti|tle", Done("ti|tle", MdCmd.Heading2));
        Assert.AreEqual("ti|tle", Done("## ti|tle", MdCmd.Heading2));
        Assert.AreEqual("# ti|tle", Done("## ti|tle", MdCmd.Heading1));
        Assert.AreEqual("[- a\n- b]", Done("[a\nb]", MdCmd.Bullet));
        Assert.AreEqual("[1. a\n2. b]", Done("[- a\n- b]", MdCmd.Number));
        Assert.AreEqual("> a|", Done("a|", MdCmd.Quote));
    }

    [TestMethod] public void Indent_and_outdent()
    {
        Assert.AreEqual("  - a|", Done("- a|", MdCmd.Indent));
        Assert.AreEqual("- a|", Done("  - a|", MdCmd.Outdent));
    }

    [TestMethod] public void A_divider_stands_between_empty_lines()
    {
        Assert.AreEqual("a\n\n---\n|\nb", Done("a|\nb", MdCmd.Divider));
        Assert.AreEqual("a\n\n---\n|", Done("a\n|", MdCmd.Divider));
        Assert.AreEqual("---\n|", Done("|", MdCmd.Divider));
    }

    [TestMethod] public void A_link_waits_for_what_is_missing()
    {
        Assert.AreEqual(new MdChange(0, 5, "[words](url)", 8, 3), MarkdownEdit.Apply("words", 0, 5, MdCmd.Link));
        Assert.AreEqual(new MdChange(0, 8, "[text](http://x)", 1, 4), MarkdownEdit.Apply("http://x", 0, 8, MdCmd.Link));
    }

    [TestMethod] public void Backspace_at_the_start_of_an_item_removes_the_bullet_and_the_cursor_skips_it()
    {
        Assert.AreEqual(new MdChange(0, 2, "", 0, 0), MarkdownEdit.Backspace("- a", 2));
        Assert.AreEqual(new MdChange(0, 4, "- ", 2, 0), MarkdownEdit.Backspace("  - a", 4));      // one level out first
        Assert.IsNull(MarkdownEdit.Backspace("- ab", 3));
        Assert.AreEqual(4, MarkdownEdit.Snap("x\n- a", 2, 0));       // into the item's text
        Assert.AreEqual(1, MarkdownEdit.Snap("x\n- a", 3, 4));       // going left: to the line before
    }
}
