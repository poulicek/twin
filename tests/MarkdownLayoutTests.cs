namespace Twin.Tests;

[TestClass]
public sealed class MarkdownLayoutTests
{
    [TestMethod]
    public void Words_of_list_lines_begin_by_their_level()
    {
        var lines = MarkdownStyle.Of("- a\n  - b\n> q\nplain");
        CollectionAssert.AreEqual(new[] { 32, 60, 14, 0 }, lines.Select(MarkdownLayout.Indent).ToArray());
    }

    [TestMethod]
    public void The_row_under_the_first_one_is_past_the_rule_line()
    {
        var lines = MarkdownStyle.Of("| a |\n|---|\n| 1 |\n| 2 |\nafter");
        Assert.AreEqual(2, MarkdownLayout.RowUnder(lines, 0));
        Assert.AreEqual(3, MarkdownLayout.RowUnder(lines, 2));
        Assert.IsFalse(MarkdownLayout.EndsTable(lines, 3));
        Assert.IsTrue(MarkdownLayout.EndsTable(lines, 4));
        Assert.IsTrue(MarkdownLayout.EndsTable(lines, 5));
    }

    [TestMethod]
    public void A_number_is_measured_from_its_beginning_a_bullet_from_its_words()
    {
        var lines = MarkdownStyle.Of("  1. one\n- two");
        Assert.AreEqual(2, MarkdownLayout.MarkAt(lines[0]));
        Assert.AreEqual(5, MarkdownLayout.WordsAt(lines[0]));
        Assert.AreEqual(2, MarkdownLayout.MarkAt(lines[1]));
    }
}
