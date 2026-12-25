using Twin;

namespace Twin.Tests;

// Where the text view stands: the wheel, the thumb and what must not move it. The harness is in TextEditorTests.cs.
public partial class TextEditorTests
{
    [TestMethod] public void Zoom_leaves_the_top_line_in_place() => OnItsThread((editor, _) =>
    {
        editor.Size = new(500, 300);
        for (int i = 0; i < 10; i++) editor.Page(1);
        int Top() => editor.Input.GetLineFromCharIndex(editor.Input.GetCharIndexFromPosition(new(1, 1)));
        int top = Top();
        Assert.IsTrue(top > 20);
        editor.ZoomTo(150);
        Assert.IsTrue(Math.Abs(Top() - top) <= 1, $"{top} -> {Top()}");
        editor.ZoomTo(100);
        Assert.IsTrue(Math.Abs(Top() - top) <= 1, $"{top} -> {Top()}");
    }, string.Concat(Enumerable.Range(1, 500).Select(i => $"line {i}\n")));

    // The wheel moves the text at once, and no further than its ends.
    [TestMethod] public void The_wheel_scrolls_at_once_from_end_to_end() => OnItsThread((editor, _) =>
    {
        editor.Size = new Size(400, 300);
        Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);      // (no window is shown)
        editor.PerformLayout();
        var box = editor.Input;
        int Top() => box.GetPositionFromCharIndex(0).Y;
        int Bottom() => box.GetPositionFromCharIndex(box.TextLength).Y;
        var start = Top();
        editor.Wheel(-120);
        Assert.IsTrue(Top() < start - 20, "one notch moves at once");
        for (int i = 0; i < 2000; i++) editor.Wheel(-120);
        Assert.IsTrue(Bottom() > 0 && Bottom() < box.ClientSize.Height, $"the last line stays in sight: {Bottom()}");
        for (int i = 0; i < 2000; i++) editor.Wheel(120);
        Assert.AreEqual(start, Top());
    }, string.Concat(Enumerable.Range(1, 5000).Select(i => $"line {i}\n")));

    // Putting on the look (the marks of the cursor's line come and go with the keys, formatting) leaves the text where it stands, cursor in sight or not.
    [TestMethod] public void Styling_does_not_scroll() => OnItsThread((editor, _) =>
    {
        editor.Size = new Size(500, 307);
        Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);
        editor.OpenFind(false);
        var field = Under(editor).OfType<FieldBox>().First().Input;
        int last = editor.Input.TextLength - 4;
        foreach (var (cursor, end) in new[] { (5, true), (last, false), (last, true) })
        {
            editor.Input.Focus(); editor.Input.Select(cursor, 0); editor.ScrollToEnd(end);
            int top = Top(editor);
            field.Focus(); Wait(Task.Delay(30));
            Assert.AreEqual(top, Top(editor), $"the keys go, cursor {cursor}, end {end}");
            editor.Input.Focus(); Wait(Task.Delay(30));
            Assert.AreEqual(top, Top(editor), $"the keys come back, cursor {cursor}, end {end}");
        }
        int before = Top(editor);
        editor.Format(MdCmd.Bold); Wait(Task.Delay(30));
        Assert.AreEqual(before, Top(editor), "bold");
    }, "# Title\n\n" + string.Concat(Enumerable.Repeat("## Part\n\nSome **bold** words\n\n- item\n\n", 20)) + "The **last** one", ".md");

    // The box keeps the scroll range of the longer text when the next one fits in the view.
    [TestMethod] public void A_shorter_file_has_its_own_thumb_and_end() => OnItsThread((editor, path) =>
    {
        editor.Size = new Size(500, 307);
        Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);
        editor.PerformLayout();
        Assert.IsFalse(editor.Thumb().IsEmpty);
        var shorter = path + ".md";
        try
        {
            File.WriteAllText(shorter, "a\n\n# Head");
            Wait(editor.Open(shorter));
            Assert.IsTrue(editor.Thumb().IsEmpty, "nothing to scroll");
            int top = Top(editor);
            editor.Wheel(-1200);
            Assert.AreEqual(top, Top(editor), "no scrolling into nothing");
        }
        finally { File.Delete(shorter); }
    }, string.Concat(Enumerable.Repeat("words\n\n", 100)), ".md");

    // Tab gives the keys and nothing else: the text stays where it was scrolled to, the cursor where it was (at first: at the start of the first words).
    [TestMethod] public void Tab_leaves_the_cursor_at_the_start_and_the_text_where_it_is() => OnItsThread((editor, _) =>
    {
        var box = editor.Input;
        editor.Size = new Size(500, 307);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show();
        int start = box.Text.IndexOf("first", StringComparison.Ordinal);
        for (int i = 0; i < 300; i++) editor.Wheel(-120);
        int top = Top(editor);
        editor.Activate(toEnd: false); Wait(Task.Delay(30));
        Assert.IsTrue(box.Focused);
        Assert.AreEqual((start, 0), (box.SelectionStart, box.SelectionLength));
        Assert.AreEqual(top, Top(editor));
    }, "- first\n\n" + string.Concat(Enumerable.Repeat("some words\n\n", 40)) + "[a link](http://an.address/of/some/length) at the end", ".md");

    // End, PageDown and the Edit key stop where the wheel does: the box's own scroll range is that of the longer file before.
    [TestMethod] public void The_keys_do_not_scroll_a_shorter_file_into_nothing() => OnItsThread((editor, path) =>
    {
        editor.Size = new Size(500, 307);
        Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);
        editor.PerformLayout();
        var shorter = path + ".txt";
        try
        {
            File.WriteAllText(shorter, "a\nb");
            Wait(editor.Open(shorter));
            int top = Top(editor);
            editor.Page(1); Assert.AreEqual(top, Top(editor), "PageDown");
            editor.ScrollToEnd(true); Assert.AreEqual(top, Top(editor), "End");
            editor.ToEnd(); Assert.AreEqual(top, Top(editor), "Edit key");
        }
        finally { File.Delete(shorter); }
    }, string.Concat(Enumerable.Repeat("words\n", 200)));

    [TestMethod] public void Discarding_leaves_the_cursor_and_the_view() => OnItsThread((editor, _) =>
    {
        editor.Size = new Size(500, 307);
        Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);
        editor.PerformLayout();
        editor.Input.Select(3, 0); editor.Input.SelectedText = "x";
        int top = Top(editor);
        editor.Discard();
        Assert.AreEqual(4, editor.Input.SelectionStart);
        Assert.AreEqual(top, Top(editor));
    }, string.Concat(Enumerable.Repeat("words\n", 200)));

    // The lines of a list are one child over the text, taller than the view: the box takes it along when it scrolls, and it goes on covering the view.
    [TestMethod] public void The_lines_of_a_list_stay_over_it_when_it_scrolls() => OnItsThread((editor, _) =>
    {
        editor.Size = new Size(400, 300);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show(); Wait(Task.Delay(100));
        for (int i = 0; i < 20; i++)
        {
            var lines = Under(editor.Input).Single(c => c.Visible && c.Height > editor.Input.ClientSize.Height);
            Assert.IsTrue(lines.Top <= 0 && lines.Bottom >= editor.Input.ClientSize.Height, $"{lines.Top}..{lines.Bottom}");
            editor.Wheel(-240); Wait(Task.Delay(20));
        }
    }, string.Concat(Enumerable.Repeat("- item\n  - under it\n", 60)), ".md");

    // While the wheel turns there is no quiet moment for a paint that waits: the thumb is drawn with the text, at every step.
    [TestMethod] public void The_thumb_moves_with_the_text_at_every_step() => OnItsThread((editor, _) =>
    {
        editor.Size = new Size(400, 300);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show(); Wait(Task.Delay(100));
        int painted = 0; editor.Paint += (_, _) => painted++;
        for (int i = 1; i <= 10; i++) { editor.Wheel(-120); Assert.IsGreaterThanOrEqualTo(i, painted, $"step {i}"); }
    }, string.Concat(Enumerable.Repeat("- item\n  - under it\n", 60)), ".md");

    // The marks of a long line make it a row higher while the cursor is on it: what is clicked stays under the pointer.
    [TestMethod] public void A_clicked_line_stays_where_it_is_when_marks_above_it_go() => OnItsThread((editor, _) =>
    {
        var box = editor.Input;
        editor.Size = new Size(500, 407);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show();
        int first = box.Text.IndexOf("[some", 1500, StringComparison.Ordinal), below = box.Text.IndexOf("below", first, StringComparison.Ordinal);
        int plain = box.GetPositionFromCharIndex(below).Y - box.GetPositionFromCharIndex(first).Y;
        box.Focus(); box.Select(first, 0); box.ScrollToCaret(); Wait(Task.Delay(30));
        int y = box.GetPositionFromCharIndex(below).Y;
        Assert.IsTrue(y - box.GetPositionFromCharIndex(first).Y > plain, "the marks take a row more");
        Assert.IsTrue(y > 0 && y + 20 < box.ClientSize.Height, $"in sight: {y}");
        Click(editor, y + 8);
        Assert.AreEqual(y, box.GetPositionFromCharIndex(below).Y);
        Assert.AreEqual(below, box.GetFirstCharIndexOfCurrentLine());
    }, string.Concat(Enumerable.Repeat(string.Concat(Enumerable.Repeat("[some](http://an.address/of/some/length) words ", 6)) + "\n\nbelow\n\n", 30)), ".md");

    // Hits that come in sight by scrolling are coloured where the text then stands: it does not go back to the cursor.
    [TestMethod] public void Scrolling_colours_what_comes_in_sight_and_stays_there() => OnItsThread((editor, _) =>
    {
        Replace(editor, "word", "", "Aa");
        editor.Input.Focus(); editor.Input.Select(3, 0);
        editor.ScrollToEnd(true);
        int First() => editor.Input.GetCharIndexFromPosition(new Point(1, 1));
        int seen = First();
        Assert.IsTrue(seen > 10000);
        editor.OpenFind(false); Wait(Task.Delay(100));
        Assert.AreEqual(seen, First());
        Assert.AreEqual((3, 0), (editor.Input.SelectionStart, editor.Input.SelectionLength));
        Assert.AreEqual(TextEditor.HitColor.ToArgb(), Back(editor, editor.Input.TextLength - 5).ToArgb());
    }, string.Concat(Enumerable.Repeat("a word\n", 3000)));
}
