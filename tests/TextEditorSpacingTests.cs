using static Twin.Tests.UiThread;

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
        Assert.AreEqual(spaced + MarkdownSpacing.Tail * box.DeviceDpi / 96, Step(box, "yy", "ee"), 2, "the plus has no row of its own");
        box.Select(2, 0); box.SelectedText = "\n";
        Assert.AreEqual(2 * spaced, Step(box, "aa", "bb"), 2, "Enter at the end: two rows, each with its room");
        box.Select(2, 1); box.SelectedText = "";
        Assert.AreEqual(spaced, Step(box, "aa", "bb"), 1);
        editor.EndEditing();
        Settle();
        Assert.AreEqual(spaced + MarkdownSpacing.Tail * box.DeviceDpi / 96, Step(box, "yy", "ee"), 2, "the end of the list has more");
        Assert.AreEqual(spaced, Step(box, "aa", "bb"), 1, "while reading, too");
    }, "aa\nbb  \ncc\n- xx\n- yy\nee");

    [TestMethod] public void A_click_on_the_plus_adds_an_item_and_puts_the_cursor_in_it() => InWindow((editor, box) =>
    {
        Settle();
        Assert.AreEqual(2, editor.Pluses.Count);
        var (at, _) = editor.Pluses[0];
        Assert.IsTrue(at.Top > At(box, "two").Y + 15 && at.Bottom <= At(box, "text").Y, $"between the list and what follows: {at}");
        var last = editor.Pluses[1].At;
        Assert.IsTrue(last.Top > At(box, "end").Y + 15 && last.Bottom <= box.ClientSize.Height, $"at the end of the text: {last}");
        UiThread.Click(box, new(at.X + at.Width / 2, at.Y + at.Height / 2));
        Assert.AreEqual("1. one\n2. two\n3. \ntext\n- end", box.Text);
        Assert.AreEqual(box.Text.IndexOf("3. ", StringComparison.Ordinal) + 3, box.SelectionStart);
        Settle();
        Control? Button() => editor.Controls.Cast<Control>().FirstOrDefault(c => c.GetType().Name == "EmojiButton" && c.Visible);
        Assert.IsNotNull(Button());
        Assert.AreEqual(0, editor.Pluses.Count, "none beside the button of the empty item");
        Assert.IsFalse(box.Controls.Cast<Control>().Any(c => c.GetType().Name == "PlusMark" && c.Visible));
        int below = At(box, "text").Y;
        Type(box, 'x');
        Assert.IsNull(Button());
        Assert.AreEqual(2, editor.Pluses.Count, "back with its first letter");
        Assert.AreEqual(below, At(box, "text").Y, "and nothing moves");
        last = editor.Pluses[1].At;
        UiThread.Click(box, new(last.X + last.Width / 2, last.Y + last.Height / 2));
        Assert.AreEqual("1. one\n2. two\n3. x\ntext\n- end\n- ", box.Text);
        Assert.AreEqual(box.TextLength, box.SelectionStart);
        editor.EndEditing();
        Settle();
        Assert.AreEqual(0, editor.Pluses.Count, "not while reading");
    }, "1. one\n2. two\ntext\n- end");

    [TestMethod] public void A_plus_ends_every_sub_list_at_the_level_of_the_item_before() => InWindow((editor, box) =>
    {
        Settle();
        Assert.AreEqual(2, editor.Pluses.Count);
        var (inner, last) = (editor.Pluses[0].At, editor.Pluses[1].At);
        Assert.IsTrue(inner.Bottom <= At(box, "dd").Y, "above the next line");
        Assert.AreEqual(inner.Left, last.Left, "each at the level of the item before it");
        UiThread.Click(box, new(inner.X + inner.Width / 2, inner.Y + inner.Height / 2));
        Assert.AreEqual("- aa\n  - bb\n  - cc\n  - \n- dd\n  - ee\ntext", box.Text);
    }, "- aa\n  - bb\n  - cc\n- dd\n  - ee\ntext");

    [TestMethod] public void The_line_left_by_an_ended_list_is_below_the_plus() => InWindow((editor, box) =>
    {
        Settle();
        box.Select(box.TextLength, 0);
        Press(editor, Keys.Back);
        Assert.AreEqual("- aa\n", box.Text);
        Settle();
        int Cursor() => box.GetPositionFromCharIndex(box.SelectionStart).Y;
        Assert.IsTrue(Cursor() >= editor.Pluses.Single().At.Bottom, $"{Cursor()} {editor.Pluses.Single().At}");
        box.SelectedText = "x";
        Settle();
        Assert.IsTrue(Cursor() >= editor.Pluses.Single().At.Bottom, $"typed: {Cursor()} {editor.Pluses.Single().At}");
    }, "- aa\n- ");

    // An empty line stands where it will stand with its first letter, and so does all below it.
    [TestMethod] public void Typing_on_an_empty_line_moves_nothing() => InWindow((editor, box) =>
    {
        var moved = new List<string>();
        foreach (var (text, at) in new[] { ("- aa\n", 5), ("- aa\n\nbb", 5), ("aa\n", 3), ("aa\n\nbb", 3), ("- aa\n  - cc\n\nbb", 12), ("# aa\n\n- b", 5) })
        {
            box.SelectAll(); box.SelectedText = text; Settle();
            string Rows() => string.Join(",", box.Text.Split('\n').Select((_, i) => box.GetPositionFromCharIndex(box.Text.Split('\n').Take(i).Sum(l => l.Length + 1)).Y));
            box.Select(at, 0); Settle();
            var empty = Rows();
            box.SelectedText = "x"; Settle();
            var typed = Rows();
            box.Select(at, 1); box.SelectedText = ""; Settle();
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

    // the frame, the dot and the plus round one middle: each button reads the same from either side
    [TestMethod] public void The_buttons_of_a_mark_and_of_a_plus_are_centred() => InWindow((editor, box) =>
    {
        // (never both at once)
        List<Control> Now() => editor.Controls.Cast<Control>().Concat(box.Controls.Cast<Control>()).Where(c => c.Visible && c.GetType().Name is "EmojiButton" or "PlusMark").ToList();
        editor.BeginEdit(); box.Select(box.TextLength, 0); Settle();
        var buttons = Now().FindAll(c => c.Visible);
        box.Select(2, 0); Settle();
        buttons.AddRange(Now().FindAll(c => c.Visible));
        Assert.AreEqual("EmojiButton", buttons[^1].GetType().Name);
        Assert.IsTrue(buttons.Any(b => b.GetType().Name == "EmojiButton") && buttons.Any(b => b.GetType().Name == "PlusMark"), string.Join(",", buttons.Select(b => b.GetType().Name)));
        Assert.AreEqual(1, buttons.Select(b => b.Size).Distinct().Count());
        foreach (var button in buttons)
        {
            using var picture = new Bitmap(button.Width, button.Height);
            button.DrawToBitmap(picture, new(Point.Empty, button.Size));
            for (int x = 0; x < picture.Width; x++)
                for (int y = 0; y < picture.Height; y++)
                {
                    int here = picture.GetPixel(x, y).G;
                    Assert.AreEqual(here, picture.GetPixel(picture.Width - 1 - x, y).G, 24, $"{button.GetType().Name} {x},{y} across of {picture.Width}");
                    Assert.AreEqual(here, picture.GetPixel(x, picture.Height - 1 - y).G, 24, $"{button.GetType().Name} {x},{y} down of {picture.Width}");
                }
        }
    }, "- \n  - b\n- c\nend");

    [TestMethod] public void A_wrapped_item_has_room_below_and_loses_it_when_it_fits() => InWindow((editor, box) =>
    {
        Settle();
        int one = Step(box, "bb", "cc"), rows = box.GetLineFromCharIndex(box.Text.IndexOf("bb", StringComparison.Ordinal));
        Assert.IsTrue(rows >= 2, "the first item wraps");
        int below = At(box, "bb").Y - At(box, "z").Y;
        Assert.IsTrue(below > one, $"{one} {below}");
        editor.Size = new Size(3000, editor.Height);
        Settle();
        Assert.AreEqual(one, Step(box, "aa", "bb"), 1);
    }, "- aa " + string.Join(" ", Enumerable.Repeat("word", 40)) + " z\n- bb\n- cc\n- dd");
}
