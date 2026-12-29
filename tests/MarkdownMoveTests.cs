using Twin;

namespace Twin.Tests;

// A list item moved with its branch. `after` and `next` name a line by its words; "" is the start or the end of the text.
[TestClass]
public class MarkdownMoveTests
{
    [TestMethod] public void The_item_a_dropped_one_would_hang_on()
    {
        var lines = MarkdownStyle.Of("- a\n  - b\n- c\ntext\n- d");
        var end = MarkdownMove.Gaps(lines, 4).Single(g => g.After == 2);
        Assert.AreEqual((2, false), MarkdownMove.Before(lines, 4, end, 0));
        Assert.AreEqual((2, true), MarkdownMove.Before(lines, 4, end, 1));
        var inside = MarkdownMove.Gaps(lines, 4).Single(g => g.After == 1);
        Assert.AreEqual((1, false), MarkdownMove.Before(lines, 4, inside, 1));
        Assert.AreEqual((0, false), MarkdownMove.Before(lines, 4, inside, 0), "over what is deeper");
        Assert.IsNull(MarkdownMove.Before(lines, 4, MarkdownMove.Gaps(lines, 4).Single(g => g.After == -1), 0), "it would begin the list");
    }

    private static int Line(List<MdLine> lines, string word, int none) => word.Length == 0 ? none : lines.FindIndex(l => l.Text.EndsWith(word, StringComparison.Ordinal));

    private static MarkdownMove.Gap Gap(List<MdLine> lines, string item, string after, string next) =>
        MarkdownMove.Gaps(lines, Line(lines, item, -1)).Single(g => g.After == Line(lines, after, -1) && g.Next == Line(lines, next, lines.Count));

    private static string Move(string text, string item, string after, string next, int level)
    {
        var lines = MarkdownStyle.Of(text);
        if (MarkdownMove.Move(text, Line(lines, item, -1), Gap(lines, item, after, next), level) is not { } c) return text;
        return text.Remove(c.Start, c.Length).Insert(c.Start, c.Text);
    }

    [TestMethod] public void The_levels_of_a_gap()
    {
        var lines = MarkdownStyle.Of("- a\n  - b\n    more\n- c\n\ntext\n- x");
        (int, int) Levels(string after, string next) { var g = Gap(lines, "x", after, next); return (g.Min, g.Max); }
        Assert.AreEqual((0, 0), Levels("", "a"));
        Assert.AreEqual((1, 1), Levels("a", "b"), "before its first sub-item: a sub-item too");
        Assert.AreEqual((0, 2), Levels("more", "c"));
        Assert.AreEqual((0, 1), Levels("c", "text"));
        Assert.IsFalse(MarkdownMove.Gaps(lines, 6).Any(g => g.Next == 2), "not between an item and its further line");
        Assert.IsFalse(MarkdownMove.Gaps(lines, 0).Any(g => g.Next is 1 or 2), "not into itself");
    }

    [TestMethod] public void An_item_moves_with_all_that_is_under_it()
    {
        const string Text = "- a\n  more\n  - b\n\n    | t |\n    |---|\n- c\n  - d\nend";
        Assert.AreEqual("- c\n  - d\n- a\n  more\n  - b\n\n    | t |\n    |---|\nend", Move(Text, "a", "d", "end", 0));
        Assert.AreEqual("- c\n  - d\n  - a\n    more\n    - b\n\n      | t |\n      |---|\nend", Move(Text, "a", "d", "end", 1));
        Assert.AreEqual("- c\n  - a\n    more\n    - b\n\n      | t |\n      |---|\n  - d\nend", Move(Text, "a", "c", "d", 1));
    }

    [TestMethod] public void The_level_alone_changes_in_place()
    {
        Assert.AreEqual("- a\n  - b\n    - c", Move("- a\n- b\n  - c", "b", "a", "", 1));
        Assert.AreEqual("- a\n- b\n\n- c", Move("- a\n  - b\n\n- c", "b", "a", "c", 0));
        Assert.AreEqual("- a\n- b", Move("- a\n- b", "b", "a", "", 0), "nothing");
        Assert.AreEqual("1. a\n   - b", Move("1. a\n- b", "b", "a", "", 1), "under a number: three in");
    }

    [TestMethod] public void The_mark_keeps_its_kind()
    {
        Assert.AreEqual("1. a\n- x\n2. b", Move("1. a\n2. b\n- x", "x", "a", "b", 0));
        Assert.AreEqual("- ✅ x\n- a", Move("- a\n- ✅ x", "✅ x", "", "a", 0));
    }

    [TestMethod] public void Numbers_are_put_in_order_and_the_list_keeps_its_start()
    {
        Assert.AreEqual("5. c\n6. a\n7. b", Move("5. a\n6. b\n7. c", "c", "", "a", 0));
        Assert.AreEqual("5. b\n6. c\n7. a", Move("5. a\n6. b\n7. c", "a", "c", "", 0));
        Assert.AreEqual("3. a\n4. b\n   1. c\n5. d", Move("3. a\n4. c\n5. b\n6. d", "c", "b", "d", 1));
    }

    [TestMethod] public void Both_lists_are_numbered_again()
    {
        Assert.AreEqual("1. a\n2. c\n\ntext\n\n4. x\n5. b\n6. y", Move("1. a\n2. b\n3. c\n\ntext\n\n4. x\n5. y", "b", "x", "y", 0));
        Assert.AreEqual("1. b\n\ntext\n\n4. a\n5. x", Move("1. a\n2. b\n\ntext\n\n4. x", "a", "text", "x", 0));
    }

    [TestMethod] public void A_list_of_ones_stays_so() => Assert.AreEqual("1. c\n1. a\n1. b", Move("1. a\n1. b\n1. c", "c", "", "a", 0));

    [TestMethod] public void A_loose_list_stays_loose() => Assert.AreEqual("- a\n\n- c\n\n- b", Move("- a\n\n- b\n\n- c", "c", "a", "b", 0));

    [TestMethod] public void The_cursor_goes_to_the_moved_words()
    {
        var lines = MarkdownStyle.Of("- a\n- bb");
        var c = MarkdownMove.Move("- a\n- bb", 1, Gap(lines, "bb", "", "a"), 0)!.Value;
        Assert.AreEqual(2, c.SelStart);
    }
}
