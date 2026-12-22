using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Twin.Tests;

// The edit rules ask what a line is (MarkdownStyle) before they touch it.
[TestClass]
public class MarkdownRulesTests
{
    private const string Table = "| a\t| b\t|\n|---|---|\n| 1\t| 2\t|";

    [TestMethod]
    public void Block_commands_leave_a_table_whole()
    {
        foreach (var cmd in new[] { MdCmd.Heading1, MdCmd.Bullet, MdCmd.Number, MdCmd.Quote, MdCmd.Divider, MdCmd.Table, MdCmd.Indent, MdCmd.Outdent })
            Assert.IsNull(MarkdownEdit.Apply(Table, 2, 0, cmd), cmd.ToString());
    }

    [TestMethod]
    public void A_mark_stays_within_one_cell()
    {
        Assert.IsNull(MarkdownEdit.Apply(Table, 2, 5, MdCmd.Bold));
        Assert.IsNull(MarkdownEdit.Apply(Table, 2, 5, MdCmd.Link));
        Assert.IsNotNull(MarkdownEdit.Apply(Table, 2, 1, MdCmd.Bold));
    }

    [TestMethod]
    public void Nothing_is_formatted_in_code()
    {
        const string code = "```\n- 80\n```";
        foreach (MdCmd cmd in Enum.GetValues<MdCmd>()) Assert.IsNull(MarkdownEdit.Apply(code, 8, 0, cmd), cmd.ToString());
        Assert.IsNull(MarkdownEdit.Enter(code, 8));
        Assert.IsNull(MarkdownEdit.Backspace(code, 6));
        Assert.IsNull(MarkdownEdit.Delete("```\nx\n- 80\n```", 5));
        Assert.IsNull(MarkdownEdit.Nest("```\n- 1. ", 9));
    }

    [TestMethod]
    public void Renumbering_leaves_code_alone()
    {
        const string text = "1. a\n  ```\n  5. b\n  ```";
        var c = MarkdownEdit.Enter(text, 4)!.Value;
        StringAssert.Contains(text.Remove(c.Start, c.Length).Insert(c.Start, c.Text), "  5. b");
    }

    [TestMethod]
    public void A_table_in_a_code_block_is_no_table()
    {
        const string code = "~~~\n|a|b|\n|---|---|\n~~~";
        Assert.AreEqual(code, MarkdownTable.ToView(code));
        Assert.IsNull(MarkdownTable.Align(code, 6));
    }

    [TestMethod]
    public void Tables_that_look_alike_keep_their_own_source()
    {
        const string source = "| a |\n|---|\n| 1 |\n\n|a|\n|---|\n|1|";
        var known = new Dictionary<string, List<string>>();
        var view = MarkdownTable.ToView(source, known);
        Assert.AreEqual(source, MarkdownTable.ToSource(view, known));
    }

    [TestMethod]
    public void Copied_tables_keep_empty_rows_and_escaped_pipes()
    {
        var html = MarkdownHtml.Of("| a \\| b | c |\n|---|---|\n| - | - |", 0, 33).Html;
        Assert.AreEqual("<table border=\"1\" style=\"border-collapse:collapse\"><tr><td>a | b</td><td>c</td></tr><tr><td>-</td><td>-</td></tr></table>", html);
    }
}
