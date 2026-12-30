using Twin;

namespace Twin.Tests;

[TestClass]
public class MarkdownSpacingTests
{
    // The numbers of the lines with room below, from 0.
    private static string Below(string text, int wrapped = -1, int foldedFrom = int.MaxValue, int foldedTo = -1) =>
        string.Join(",", MarkdownSpacing.Below(MarkdownStyle.Of(text), n => n >= foldedFrom && n <= foldedTo, n => n == wrapped)
            .Select((below, i) => below ? i : -1).Where(i => i >= 0));

    [TestMethod] public void A_paragraph_has_room_below_a_hard_break_has_none()
    {
        Assert.AreEqual("0,1", Below("a\nb\nc"));
        Assert.AreEqual("2", Below("a  \nb\\\nc\nd"));
        Assert.AreEqual("0", Below("# head\ntext"));
    }

    // else the room would come with the first letter typed there, and the text would jump
    [TestMethod] public void An_empty_line_is_a_paragraph_like_any_other() => Assert.AreEqual("0,1,2", Below("a\n\nb\nc"));

    [TestMethod] public void None_in_code_comments_and_between_quoted_lines()
    {
        Assert.AreEqual("0", Below("a\n```\nb\nc\n```\nd"));
        Assert.AreEqual("", Below("<!--\nb\n-->\nd"));
        Assert.AreEqual("1", Below("> a\n> b\nc"));
    }

    [TestMethod] public void Items_of_one_row_have_room_only_at_the_end_of_the_list()
    {
        Assert.AreEqual("2", Below("- a\n- b\n- c\ntext"));
        Assert.AreEqual("1", Below("1. a\n2. b\ntext"));
    }

    [TestMethod] public void An_item_of_more_rows_has_room_below_its_last_one()
    {
        Assert.AreEqual("1,2", Below("- a\n  more\n- b\ntext"));
        Assert.AreEqual("1,2", Below("- a\n- b\n- c\ntext", wrapped: 1));
        // a sub-item is a further row of its parent: the room is under the branch, not under each
        Assert.AreEqual("2,3", Below("- a\n  - b\n  - c\n- d\ntext"));
        Assert.AreEqual("2,3,4", Below("- a\n  - b\n    more\n  - c\n- d\ntext"));
    }

    [TestMethod] public void Lists_apart_each_have_an_end()
    {
        Assert.AreEqual("0,1,2", Below("- a\ntext\n- b\nmore"));
        Assert.AreEqual("0,1", Below("- a\n\n1. b"));
    }

    [TestMethod] public void A_table_has_room_of_its_own() => Assert.AreEqual("0", Below("a\n| b | c |\n|---|---|\n| d | e |\nf"));

    [TestMethod] public void The_plus_stands_below_a_further_line_still_without_words() =>
        Assert.AreEqual(1, MarkdownSpacing.Adds(MarkdownStyle.Of("- a\n  \ntext"), _ => false).Single().Under);

    // the room where a list or sub-list ends
    private const int End = MarkdownSpacing.Space + MarkdownSpacing.Tail;

    [TestMethod] public void Each_list_and_sub_list_has_a_plus_below_its_last_item()
    {
        static string Adds(string text) => string.Join(" ", MarkdownSpacing.Adds(MarkdownStyle.Of(text), _ => false).Select(p => $"{p.Item},{p.Under}"));
        Assert.AreEqual("1,1", Adds("- a\n- b\ntext"));
        Assert.AreEqual("1,2", Adds("- a\n  - b\n    more\ntext"), "levels that end together: one, of the item right before");
        Assert.AreEqual("2,2 3,3", Adds("- a\n  - b\n  - c\n- d\ntext"), "a sub-list in the middle of a list");
        CollectionAssert.AreEqual(new[] { MarkdownSpacing.Part, 0, End, End }, MarkdownSpacing.Rooms(MarkdownStyle.Of("- a\n  - b\n  - c\n- d"), _ => false, _ => false, editing: true));
        Assert.AreEqual("0,0 2,2", Adds("- a\n\n1. b"), "a row of its own before an empty line, too");
        var lines = MarkdownStyle.Of("- a\n- b");
        CollectionAssert.AreEqual(new[] { 0, End }, MarkdownSpacing.Rooms(lines, _ => false, _ => false, editing: true), "also at the end of the text");
        CollectionAssert.AreEqual(new[] { End, 0 }, MarkdownSpacing.Rooms(MarkdownStyle.Of("- a\ntext"), _ => false, _ => false, editing: true), "room behind it, as below a list");
        CollectionAssert.AreEqual(new[] { 0, 0 }, MarkdownSpacing.Rooms(lines, _ => false, _ => false, editing: false));
    }

    [TestMethod]
    [DataRow("- a\n- \ntext", "")]
    [DataRow("- a\n- ✅ \ntext", "")]
    [DataRow("1. a\n2. ", "")]
    [DataRow("- a\n- [ ] ", "")]
    [DataRow("- a\n  - \n- b", "2")]              // only the sub-list ends with one
    [DataRow("- a\n  - b\n- ", "1")]              // only the list does
    [DataRow("- \n- b", "1")]                     // an empty item elsewhere
    [DataRow("- a\n- \n  more\ntext", "1")]       // words in its further line
    public void A_list_that_ends_with_an_empty_item_has_no_plus_but_keeps_the_room(string text, string items)
    {
        Assert.AreEqual(items, string.Join(" ", MarkdownSpacing.Adds(MarkdownStyle.Of(text), _ => false).Select(p => p.Item)));
        if (items.Length == 0) Assert.AreEqual(End, MarkdownSpacing.Rooms(MarkdownStyle.Of(text), _ => false, _ => false, editing: true)[1]);
    }

    [TestMethod] public void Folded_lines_give_their_room_to_the_item_seen()
    {
        Assert.AreEqual("3", Below("- a\n  - b\n  - c\n- d\ntext", foldedFrom: 1, foldedTo: 2), "a folded item is one with nothing under it");
        Assert.AreEqual("0", Below("- a\n  - b\ntext", foldedFrom: 1, foldedTo: 1), "the list still ends there");
        Assert.AreEqual("1", Below("- a\n  - b\n    - c\ntext", foldedFrom: 2, foldedTo: 2), "an item with a folded sub-item is not folded");
    }
}
