namespace Twin.Tests;

[TestClass]
public class MarkdownTagsTests
{
    [TestMethod] public void The_marks_of_a_look_are_no_part_of_a_name()
    {
        foreach (var text in new[] { "**text #tag**", "~~text **#tag**~~", "- *a* **b #tag**", "**#tag**" })
            Assert.AreEqual("#tag", MarkdownTags.Of(MarkdownStyle.Of(text)[0]).Single().Name, text);
        CollectionAssert.AreEqual(new[] { "#a", "#b" }, MarkdownTags.Of(MarkdownStyle.Of("**x #a** *#b*")[0]).Select(t => t.Name).ToList());
        Assert.AreEqual("#ta", MarkdownTags.Typing(MarkdownStyle.Of("**x #tag**"), 7)?.Typed);
    }

    private static string Tags(string text) => string.Join(" ", MarkdownStyle.Of(text).SelectMany(MarkdownTags.Of).Select(t => t.Name));

    [TestMethod]
    [DataRow("words #a", "#a")]
    [DataRow("#alone", "#alone")]
    [DataRow("words #a #b  ", "#a #b")]
    [DataRow("- item #ž-1", "#ž-1")]
    [DataRow("1. item #a", "#a")]
    [DataRow("> quote #a", "#a")]
    [DataRow("- item\n  further #a", "#a")]
    [DataRow("#a in the middle", "")]
    [DataRow("word#a", "")]
    [DataRow("a # b #", "")]
    [DataRow("x ##a", "")]
    [DataRow("# Heading", "")]
    [DataRow("## Heading #a", "")]
    [DataRow("```\ncode #a\n```", "")]
    [DataRow("<!-- #a -->", "")]
    [DataRow("`code #a`", "")]
    [DataRow("[words](page.md#anchor)", "")]
    [DataRow("[words](<a #anchor>)", "")]
    [DataRow("see http://x.cz/#anchor", "")]
    [DataRow("| h #x | i |\n|---|---|\n| a #a | b #b #c |", "#x #a #b #c")]
    [DataRow("| a #a b | c |\n|---|---|", "")]
    public void Tags_stand_at_the_end_of_words(string text, string tags) => Assert.AreEqual(tags, Tags(text));

    [TestMethod] public void Every_tag_once_whatever_its_case() =>
        CollectionAssert.AreEqual(new[] { "#a", "#B", "#z" }, MarkdownTags.All(MarkdownStyle.Of("x #B\ny #a #b"), ["#z", "#A"]));

    [TestMethod]
    [DataRow("a #x|", "#x")]
    [DataRow("- a #|", "#")]
    [DataRow("a #x| #y", "#x")]
    [DataRow("| h |\n|---|\n| a #x| |", "#x")]
    [DataRow("a #x| words", "")]
    [DataRow("a #x|y", "#x")]
    [DataRow("a #|xy #z", "#")]
    [DataRow("a |#x", "")]
    [DataRow("a x#|", "")]
    [DataRow("##|", "")]
    [DataRow("# head #|", "")]
    [DataRow("```\n#x|\n```", "")]
    [DataRow("`a #x|`", "")]
    public void A_tag_is_typed_where_one_can_be(string text, string typed)
    {
        int at = text.IndexOf('|', text.Contains("\n| a") ? text.IndexOf("#x") : text.StartsWith('|') ? 1 : 0);
        Assert.AreEqual(typed, MarkdownTags.Typing(MarkdownStyle.Of(text.Remove(at, 1)), at)?.Typed ?? "");
    }

    [TestMethod] public void The_other_tags_that_begin_so_are_offered()
    {
        var lines = MarkdownStyle.Of("#home\n#Hobby\n#work\n#ho");
        CollectionAssert.AreEqual(new[] { "#Hobby", "#home" }, MarkdownTags.Offered(lines, 19, "#ho"));
        CollectionAssert.AreEqual(new string[0], MarkdownTags.Offered(lines, 0, "#home"));
    }

    [TestMethod]
    [DataRow("x #a\ny #b #|", "#a")]
    [DataRow("x #b #|\ny #a #b", "#a")]
    [DataRow("- x #a\n  more #|\n- y #b", "#b")]
    [DataRow("- x #|\n  more #a\n- y #b", "#b")]
    [DataRow("| h #a |\n|---|\n| x #b #| |", "#a")]
    public void A_tag_the_paragraph_has_is_not_offered(string text, string offered)
    {
        int at = text.IndexOf("#|", StringComparison.Ordinal);
        Assert.AreEqual(offered, string.Join(" ", MarkdownTags.Offered(MarkdownStyle.Of(text.Remove(at + 1, 1)), at, "#")));
    }

    [TestMethod]
    [DataRow(0, 120, 215)] [DataRow(255, 185, 0)] [DataRow(232, 17, 35)] [DataRow(16, 124, 16)] [DataRow(255, 255, 255)] [DataRow(0, 0, 0)]
    public void Text_on_a_chip_is_well_read_whatever_the_accent(int r, int g, int b)
    {
        foreach (var (paper, ink, dark) in new[] { (Color.FromArgb(27, 27, 27), Color.FromArgb(240, 240, 240), true), (Color.White, Color.FromArgb(27, 27, 27), false) })
            Assert.IsGreaterThanOrEqualTo(4.5, TagChip.Contrast(ink, TagChip.Fill(paper, ink, Color.FromArgb(r, g, b), dark)));
    }

    [TestMethod]
    [DataRow("a #x", true)] [DataRow("- a #x", true)] [DataRow("- #x", false)] [DataRow("12. #x", false)] [DataRow("> #x", false)] [DataRow("- [ ] #x", false)]
    [DataRow("#a #x", true)] [DataRow("#x", false)] [DataRow("28. 12. #x", true)]
    [DataRow("| a \\| #x |\n|---|", true)] [DataRow("| b | #x |\n|---|---|", false)]
    public void A_space_before_a_tag_is_widened_only_after_words(string text, bool follows)
    {
        var line = MarkdownStyle.Of(text)[0];
        Assert.AreEqual(follows, MarkdownTags.FollowsWords(line, MarkdownTags.Of(line)[^1]));
    }

    // The lines that are seen.
    private static string Seen(string text, MarkdownFilter filter) => string.Join("|", text.Split('\n').Where((_, i) => !filter.Hidden(i)));

    private static (MarkdownFilter, string) Filtered(string text, params string[] tags)
    {
        var filter = new MarkdownFilter();
        filter.Choose(MarkdownStyle.Of(text), tags);
        return (filter, Seen(text, filter));
    }

    [TestMethod] public void Only_lines_with_a_chosen_tag_are_seen() =>
        Assert.AreEqual("a #x|c #Y", Filtered("# T\na #x\nb\n\nc #Y\nd #z", "#x", "#y").Item2);

    [TestMethod] public void The_items_above_a_match_are_seen_with_their_further_lines() =>
        Assert.AreEqual("- a|  more|  - c|    - d #x|      tail", Filtered("- a\n  more\n  - b\n  - c\n    - d #x\n      tail\n  - e\n- f", "#x").Item2);

    [TestMethod] public void A_table_row_is_seen_with_the_head_of_its_table() =>
        Assert.AreEqual("| h |\n|---|\n| b #x |".Replace('\n', '|'), Filtered("t\n| h |\n|---|\n| a |\n| b #x |\n| c |", "#x").Item2);

    [TestMethod] public void With_no_line_to_show_all_are_seen() => Assert.AreEqual("a|b", Filtered("a\nb", "#x").Item2);

    [TestMethod]
    [DataRow("a #x\nb\nc #x", "a #x!\nb\nc #x", 0, "a #x!|c #x")]      // changed: seen, though its tag is gone
    [DataRow("a #x\nb\nc #x", "a #x\n\nb\nc #x", 1, "a #x||c #x")]      // a new line is seen
    [DataRow("a #x\n\n\nc #x", "a #x\n\n\n\nc #x", 1, "a #x||c #x")]      // also among equal ones
    [DataRow("1. a #x\n2. b\n3. c #x", "1. a #x\n2. \n3. b\n4. c #x", 1, "1. a #x|2. |4. c #x")]      // numbers move on
    [DataRow("- a #x\n- b\n- c #x\n- d", "- c #x\n- a #x\n- b\n- d", 0, "- c #x|- a #x")]      // an item moved past an unseen one
    [DataRow("- a #x\n  - b\n- c #x\n- d", "- c #x\n- a #x\n  - b\n- d", 0, "- c #x|- a #x")]
    public void What_is_edited_stays_seen(string before, string after, int cursor, string seen)
    {
        var (filter, _) = Filtered(before, "#x");
        filter.Follow(MarkdownStyle.Of(after), cursor);
        Assert.AreEqual(seen, Seen(after, filter));
    }

    [TestMethod]
    [DataRow(1, 0, "x", true)]        // typed in a seen line
    [DataRow(4, 0, "\nnew", true)]    // a line added before a hidden one
    [DataRow(4, 1, "", false)]        // the hidden line joined to the seen one
    [DataRow(0, 5, "", true)]         // the seen line taken whole
    [DataRow(0, 12, "", false)]       // a selection over the hidden one
    [DataRow(0, 12, "a\nhidden\n", true)]
    public void A_change_keeps_the_hidden_lines(int start, int length, string with, bool kept) =>
        Assert.AreEqual(kept, MarkdownFilter.Keeps("a #x\nhidden\nb #x", i => i == 1, start, length, with));
}
