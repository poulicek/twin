namespace Twin.Tests;

[TestClass]
public class MarkdownSeenTests
{
    //                           0    1        2      3    4        5
    private const string Text = "- a\n  - b #x\n  - c\n- d\n- e #x\n- f";

    private static MarkdownSeen On(string text, string how)
    {
        var seen = new MarkdownSeen();
        seen.Follow(MarkdownStyle.Of(text), () => -1);
        if (how == "folded") seen.Fold(f => f.Toggle(0));
        else if (how.StartsWith('#')) seen.Toggle(how);
        return seen;
    }

    // `at`: where the line is shown; `on` and `back`: where a cursor goes from it, "<" to the beginning of a line, ">" to its end, "" nowhere
    [TestMethod]
    [DataRow(Text, "all", 2, 2, "", "")]
    [DataRow(Text, "folded", 0, 0, "", "")]
    [DataRow(Text, "folded", 1, 0, "<3", ">0")]
    [DataRow(Text, "folded", 2, 0, "<3", ">0")]
    [DataRow("- a\n\n  - b", "folded", 2, 0, ">0", ">0")]      // at the item, not at the empty line between them; nothing is seen behind it
    [DataRow(Text, "#x", 1, 1, "", "")]
    [DataRow(Text, "#x", 2, 1, "<4", ">1")]
    [DataRow(Text, "#x", 3, 1, "<4", ">1")]
    [DataRow(Text, "#x", 5, 4, ">4", ">4")]      // nothing is seen behind it
    [DataRow("a\nb #x", "#x", 0, -1, "<1", "<1")]      // nor before it
    public void An_unseen_line_has_a_seen_one_in_its_place(string text, string how, int line, int at, string on, string back)
    {
        var seen = On(text, how);
        Assert.AreEqual(at, seen.At(line));
        string Out(bool forward) => seen.Out(line, forward) is var (n, begin) ? (begin ? "<" : ">") + n : "";
        Assert.AreEqual((on, back), (Out(true), Out(false)));
        Assert.AreEqual(on != "", seen.Show(line)); Assert.IsFalse(seen.Hidden(line), "shown");
    }

    [TestMethod] public void The_next_seen_line_is_the_line_itself_or_the_end_of_the_text()
    {
        var seen = On(Text, "folded");
        Assert.AreEqual((0, 3, 6), (seen.Next(0), seen.Next(1), seen.Next(6)));
        Assert.AreEqual(6, On(Text, "#x").Next(5));
    }

    private static string Seen(MarkdownSeen seen) => string.Join(" ", Enumerable.Range(0, 6).Where(i => !seen.Hidden(i)));

    [TestMethod] public void A_filter_lays_the_folds_aside_and_keeps_them()
    {
        var seen = On(Text, "folded");
        seen.Toggle("#x");
        Assert.AreEqual("0 1 4", Seen(seen)); Assert.IsFalse(seen.Folded(0) || seen.CanFold(0) || seen.AnyFolded);
        seen.Fold(f => f.All(false));
        // both go with the text
        seen.Follow(MarkdownStyle.Of("- new\n" + Text), () => 0);
        Assert.AreEqual("0 1 2 5", Seen(seen));
        Assert.IsFalse(seen.Keeps(Text, 0, Text.Length, ""));
        seen.ClearFilter();
        Assert.AreEqual("0 1 4 5", Seen(seen)); Assert.IsTrue(seen.Folded(1));
        Assert.IsTrue(seen.Keeps(Text, 0, Text.Length, ""), "folded lines go with their item");
    }

    [TestMethod] public void A_text_read_again_keeps_its_folds_and_the_tags_it_still_has()
    {
        var seen = On(Text, "folded");
        seen.Toggle("#x"); seen.Toggle("#gone");
        seen.Reopened(MarkdownStyle.Of(Text + "\n- g #x"));
        CollectionAssert.AreEqual(new[] { "#x" }, seen.Tags.ToList());
        seen.Reopened(MarkdownStyle.Of("- a\n  - b\n- d"));
        Assert.IsFalse(seen.Filtered); Assert.AreEqual("0 2 3 4 5", Seen(seen));
    }
}
