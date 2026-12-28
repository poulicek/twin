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
        Assert.IsTrue(Step(box, "yy", "ee") > spaced + 8, "the end of an edited list has room for the plus");
        editor.EndEditing();
        Wait(Task.Delay(30));
        Assert.AreEqual(spaced, Step(box, "yy", "ee"), 2, "the end of the list has");
        Assert.AreEqual(spaced, Step(box, "aa", "bb"), 1, "while reading, too");
    }, "aa\nbb  \ncc\n- xx\n- yy\nee");

    [TestMethod] public void A_click_on_the_plus_adds_an_item_and_puts_the_cursor_in_it() => InWindow((editor, box) =>
    {
        Wait(Task.Delay(100));
        Assert.AreEqual(2, editor.Pluses.Count);
        var (at, _) = editor.Pluses[0];
        Assert.IsTrue(at.Top > At(box, "two").Y + 15 && at.Bottom <= At(box, "text").Y, $"between the list and what follows: {at}");
        var last = editor.Pluses[1].At;
        Assert.IsTrue(last.Top > At(box, "end").Y + 15 && last.Bottom <= box.ClientSize.Height, $"at the end of the text: {last}");
        Press(box, new(at.X + at.Width / 2, at.Y + at.Height / 2));
        Assert.AreEqual("1. one\n2. two\n3. \ntext\n- end", box.Text);
        Assert.AreEqual(box.Text.IndexOf("3. ", StringComparison.Ordinal) + 3, box.SelectionStart);
        Wait(Task.Delay(100));
        last = editor.Pluses[1].At;
        Press(box, new(last.X + last.Width / 2, last.Y + last.Height / 2));
        Assert.AreEqual("1. one\n2. two\n3. \ntext\n- end\n- ", box.Text);
        Assert.AreEqual(box.TextLength, box.SelectionStart);
        editor.EndEditing();
        Wait(Task.Delay(100));
        Assert.AreEqual(0, editor.Pluses.Count, "not while reading");
    }, "1. one\n2. two\ntext\n- end");

    [TestMethod] public void A_plus_ends_every_sub_list_at_the_level_of_the_item_before() => InWindow((editor, box) =>
    {
        Wait(Task.Delay(100));
        Assert.AreEqual(2, editor.Pluses.Count);
        var (inner, last) = (editor.Pluses[0].At, editor.Pluses[1].At);
        Assert.IsTrue(inner.Bottom < At(box, "dd").Y, "in the middle of the list the room is there, and some behind it");
        Assert.AreEqual(inner.Left, last.Left, "each at the level of the item before it");
        Press(box, new(inner.X + inner.Width / 2, inner.Y + inner.Height / 2));
        Assert.AreEqual("- aa\n  - bb\n  - cc\n  - \n- dd\n  - ee\ntext", box.Text);
    }, "- aa\n  - bb\n  - cc\n- dd\n  - ee\ntext");

    [TestMethod] public void The_line_left_by_an_ended_list_is_below_the_plus() => InWindow((editor, box) =>
    {
        Wait(Task.Delay(100));
        box.Select(box.TextLength, 0);
        Press(editor, Keys.Back);
        Assert.AreEqual("- aa\n", box.Text);
        Wait(Task.Delay(100));
        int Cursor() => box.GetPositionFromCharIndex(box.SelectionStart).Y;
        Assert.IsTrue(Cursor() >= editor.Pluses.Single().At.Bottom, $"{Cursor()} {editor.Pluses.Single().At}");
        box.SelectedText = "x";
        Wait(Task.Delay(100));
        Assert.IsTrue(Cursor() >= editor.Pluses.Single().At.Bottom, $"typed: {Cursor()} {editor.Pluses.Single().At}");
    }, "- aa\n- ");

    // An empty line stands where it will stand with its first letter, and so does all below it.
    [TestMethod] public void Typing_on_an_empty_line_moves_nothing() => InWindow((editor, box) =>
    {
        var moved = new List<string>();
        foreach (var (text, at) in new[] { ("- aa\n", 5), ("- aa\n\nbb", 5), ("aa\n", 3), ("aa\n\nbb", 3), ("- aa\n  - cc\n\nbb", 12), ("# aa\n\n- b", 5) })
        {
            box.SelectAll(); box.SelectedText = text; Wait(Task.Delay(80));
            string Rows() => string.Join(",", box.Text.Split('\n').Select((_, i) => box.GetPositionFromCharIndex(box.Text.Split('\n').Take(i).Sum(l => l.Length + 1)).Y));
            box.Select(at, 0); Wait(Task.Delay(80));
            var empty = Rows();
            box.SelectedText = "x"; Wait(Task.Delay(80));
            var typed = Rows();
            box.Select(at, 1); box.SelectedText = ""; Wait(Task.Delay(80));
            if (typed != empty || Rows() != empty) moved.Add($"{text.Replace("\n", "/")}: {empty} -> {typed} -> {Rows()}");
        }
        Assert.AreEqual("", string.Join("; ", moved));
    }, "- aa\n");

    [TestMethod] public void The_lines_of_the_plus_are_alike_and_in_the_middle()
    {
        for (int size = 10; size <= 80; size++)
        {
            var (across, down) = TextEditor.PlusLines(size);
            Assert.AreEqual((across.Width, across.Height), (down.Height, down.Width), $"{size}");
            Assert.AreEqual(across.Left, size - across.Right, $"{size}"); Assert.AreEqual(down.Left, size - down.Right, $"{size}");
            Assert.AreEqual(across.Top, size - across.Bottom, $"{size}"); Assert.AreEqual(down.Top, size - down.Bottom, $"{size}");
        }
    }

    private static void Press(RichTextBox box, Point p)
    {
        nint at = p.Y << 16 | p.X & 0xFFFF;
        SendMessageW(box.Handle, 0x201, 1, at); SendMessageW(box.Handle, 0x202, 0, at);
        Wait(Task.Delay(30));
    }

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

    [TestMethod] public void Enter_at_the_end_of_a_paragraph_makes_an_empty_paragraph() => InWindow((editor, box) =>
    {
        int spaced = Step(box, "aa", "bb");
        box.Select(2, 0); box.SelectedText = "\n";
        Assert.AreEqual(2 * spaced, Step(box, "aa", "bb"), 2, "two rows, each with its room");
        box.Select(2, 1); box.SelectedText = "";
        Assert.AreEqual(spaced, Step(box, "aa", "bb"), 1);
    }, "aa\nbb\ncc  \ndd");
}
