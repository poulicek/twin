namespace Twin.Tests;

// The room below paragraphs and lists in the box.
public partial class TextEditorTests
{
    // How far below the row of `word` the row of `next` begins.
    private static int Step(RichTextBox box, string word, string next) => At(box, next).Y - At(box, word).Y;

    [TestMethod] public void A_paragraph_has_room_below_and_a_hard_break_has_none() => InWindow((editor, box) =>
    {
        int plain = Step(box, "bb", "cc"), spaced = Step(box, "aa", "bb");
        Assert.IsTrue(spaced > plain, $"{plain} {spaced}");
        Assert.AreEqual(plain, Step(box, "xx", "yy"), 1, "items have none");
        Assert.AreEqual(spaced, Step(box, "yy", "ee"), 2, "the end of the list has");
        editor.EndEditing();
        Assert.AreEqual(spaced, Step(box, "aa", "bb"), 1, "while reading, too");
    }, "aa\nbb  \ncc\n- xx\n- yy\nee");

    [TestMethod] public void A_wrapped_item_has_room_below_and_loses_it_when_it_fits() => InWindow((editor, box) =>
    {
        Wait(Task.Delay(30));
        int one = Step(box, "bb", "cc"), rows = box.GetLineFromCharIndex(box.Text.IndexOf("bb", StringComparison.Ordinal));
        Assert.IsTrue(rows >= 2, "the first item wraps");
        int below = At(box, "bb").Y - At(box, "z").Y;
        Assert.IsTrue(below > one, $"{one} {below}");
        editor.Size = new Size(3000, editor.Height);
        Wait(Task.Delay(30));
        Assert.AreEqual(one, Step(box, "aa", "bb"), 1);
    }, "- aa " + string.Join(" ", Enumerable.Repeat("word", 40)) + " z\n- bb\n- cc\n- dd");

    [TestMethod] public void Enter_at_the_end_of_a_paragraph_leaves_no_room_on_the_empty_line() => InWindow((editor, box) =>
    {
        int spaced = Step(box, "aa", "bb"), plain = Step(box, "cc", "dd");
        box.Select(2, 0); box.SelectedText = "\n";
        Assert.AreEqual(2 * plain, Step(box, "aa", "bb"), 2, "two plain rows");
        box.Select(2, 1); box.SelectedText = "";
        Assert.AreEqual(spaced, Step(box, "aa", "bb"), 1);
    }, "aa\nbb\ncc  \ndd");
}
