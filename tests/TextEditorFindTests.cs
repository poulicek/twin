using Twin;

namespace Twin.Tests;

// The find and replace bar of the text view. The harness is in TextEditorTests.cs.
public partial class TextEditorTests
{
    [TestMethod] public void Replacing_all_is_one_step_and_is_saved() => OnItsThread((editor, path) =>
    {
        Replace(editor, "one", "three", "Replace all");
        Assert.AreEqual("three two\nthree\n", editor.Input.Text);
        Wait(editor.Save());
        Assert.AreEqual("three two\r\nthree\r\n", File.ReadAllText(path));
        typeof(TextEditor).GetMethod("FindKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(editor, [Keys.Control | Keys.Z]);      // (with the keys in the bar)
        Assert.AreEqual("one two\nOne\n", editor.Input.Text);
        Assert.AreEqual(0, editor.Input.SelectionLength, "nothing that came back is selected");
    }, "one two\r\nOne\r\n");

    [TestMethod] public void Replacing_one_goes_on_to_the_next() => OnItsThread((editor, _) =>
    {
        Replace(editor, "one", "x", "Replace");
        Assert.AreEqual("x two one", editor.Input.Text);
        Assert.AreEqual((6, 3), (editor.Input.SelectionStart, editor.Input.SelectionLength));
    }, "one two one");

    // All hits are coloured, also after typing, replacing and undoing, and nothing of it stays when the bar is closed.
    [TestMethod] public void All_hits_are_coloured_while_the_bar_is_open() => OnItsThread((editor, _) =>
    {
        Replace(editor, "one", "x", "Aa");
        Lit("one two one\nOne", 0, 1, 2, 8, 9, 10);
        editor.Input.Select(3, 0); editor.Input.SelectedText = "s";
        Lit("ones two one\nOne", 0, 1, 2, 9, 10, 11);
        Replace(editor, "one", "x", "Replace all");
        Lit("xs two x\nOne");
        editor.Input.Undo();
        Lit("ones two one\nOne", 0, 1, 2, 9, 10, 11);
        Replace(editor, "one", "x", "Replace all");
        editor.ToggleFind();
        Assert.IsFalse(editor.Finds);
        Lit("xs two x\nOne");
        editor.Input.Undo();
        Lit("ones two one\nOne");

        void Lit(string text, params int[] wanted)
        {
            Assert.AreEqual(text, editor.Input.Text);
            CollectionAssert.AreEqual(wanted, Enumerable.Range(0, text.Length).Where(i => Back(editor, i).ToArgb() == TextEditor.HitColor.ToArgb()).ToArray(), text);
        }
    }, "one two one\nOne");

    // A content search opens the bar with its words, on the first hit, without the keys; every hit has a mark in the scroll bar.
    [TestMethod] public void A_searched_text_is_shown_and_marked_in_the_scroll_bar() => OnItsThread((editor, path) =>
    {
        editor.Size = new Size(500, 300); Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);
        editor.Seek("needle");
        Assert.IsTrue(editor.Finds);
        Assert.AreEqual("needle", editor.Input.SelectedText);
        Assert.HasCount(2, editor.HitMarks());
        Wait(editor.Open(path));
        editor.Seek("need[a-z]+");
        Assert.AreEqual("needle", editor.Input.SelectedText, "a pattern, as the search takes it");
        CollectionAssert.AreEqual(Enumerable.Range(2, 6).ToArray(), Enumerable.Range(0, 10).Where(i => Back(editor, i).ToArgb() == TextEditor.HitColor.ToArgb()).ToArray(), "its hits are coloured whole");
        editor.Seek("");
        Assert.IsFalse(editor.Finds);
        Assert.HasCount(0, editor.HitMarks());
    }, "a\nneedle\n" + string.Concat(Enumerable.Repeat("a line\n", 80)) + "needle\n");

    // The box of a text only read is locked: the colours must get in all the same.
    [TestMethod] public void Hits_are_coloured_in_a_text_only_read() => OnItsThread((editor, _) =>
    {
        editor.Size = new Size(500, 300); Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);
        editor.EndEditing();
        editor.Seek("needle");
        Assert.AreEqual(TextEditor.HitColor.ToArgb(), Back(editor, 12).ToArgb());
        Assert.IsTrue(editor.Input.ReadOnly);
        editor.Seek("needle");
        Assert.AreEqual("needle", editor.Input.SelectedText);
        editor.ToggleFind();
        Assert.AreEqual(0, editor.Input.SelectionLength, "nothing stays marked");
        Assert.AreNotEqual(TextEditor.HitColor.ToArgb(), Back(editor, 12).ToArgb());
    }, "needle a\nb needle\n", ".md");

    // The host's find button acts while the mouse button is still down.
    [TestMethod] public void The_colours_come_and_go_with_the_bar_also_while_the_mouse_is_down() => OnItsThread((editor, _) =>
    {
        editor.Size = new Size(500, 300); Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);
        editor.Seek("needle"); editor.ToggleFind(); editor.Input.Select(0, 0);
        var keys = new byte[256]; keys[1] = 0x80;      // the left button, for this thread
        SetKeyboardState(keys);
        try
        {
            Assert.AreEqual(MouseButtons.Left, Control.MouseButtons & MouseButtons.Left);
            editor.ToggleFind();
            Assert.AreEqual(TextEditor.HitColor.ToArgb(), Back(editor, 12).ToArgb(), "opened");
            editor.ToggleFind();
            Assert.AreNotEqual(TextEditor.HitColor.ToArgb(), Back(editor, 12).ToArgb(), "closed");
        }
        finally { SetKeyboardState(new byte[256]); }
    }, "needle a\nb needle\n", ".md");

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] keys);

    [TestMethod] public void Code_has_its_background_back_after_the_search() => OnItsThread((editor, _) =>
    {
        editor.Size = new Size(500, 300); Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);
        Color inline = Back(editor, 3), block = Back(editor, 15), paper = Back(editor, 0);
        Assert.AreNotEqual(paper, inline);
        Replace(editor, "code", "", "Aa");
        Assert.AreEqual(TextEditor.HitColor.ToArgb(), Back(editor, 3).ToArgb());
        Assert.AreEqual(TextEditor.HitColor.ToArgb(), Back(editor, 15).ToArgb());
        editor.ToggleFind();
        Assert.IsFalse(editor.Finds);
        Assert.AreEqual((inline.ToArgb(), block.ToArgb(), paper.ToArgb()), (Back(editor, 3).ToArgb(), Back(editor, 15).ToArgb(), Back(editor, 0).ToArgb()));
    }, "a `code`\n\n```\ncode x\n```\n", ".md");

    // Near the end the box has two places for a line and would go to the other one at every "next".
    [TestMethod] public void Going_to_a_hit_in_sight_does_not_scroll() => OnItsThread((editor, _) =>
    {
        Replace(editor, "needle", "", "Aa");
        var next = Under(editor).OfType<RoundButton>().Single(b => b.Text == "\uE70D");
        for (int height = 300; height < 320; height += 5)
        {
            editor.Height = height;
            editor.ScrollToEnd(true);
            int top = Top(editor);
            for (int i = 0; i < 3; i++)
            {
                next.PerformClick();
                Assert.AreEqual("needle", editor.Input.SelectedText);
                Assert.AreEqual(top, Top(editor), $"height {height}");
            }
        }
        editor.ScrollToEnd(false);
        next.PerformClick();
        int y = editor.Input.GetPositionFromCharIndex(editor.Input.SelectionStart).Y;
        Assert.IsTrue(y >= 0 && y + 20 <= editor.Input.Region!.GetBounds(Graphics.FromHwnd(0)).Height, $"from far away it comes in sight: {y}");
    }, string.Concat(Enumerable.Repeat("a line\n", 80)) + "the needle\nlast\nlines");

    // Ctrl+F, then Ctrl+H: the same bar goes on with the same words, however the hit is written.
    [TestMethod] public void Find_goes_over_to_replace_with_the_same_words() => OnItsThread((editor, _) =>
    {
        editor.Size = new Size(500, 300); Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);
        editor.OpenFind(false);
        var fields = Under(editor).OfType<FieldBox>().ToList();
        fields[0].Text = "one";
        Assert.AreEqual("One", editor.Input.SelectedText);
        Assert.IsFalse(Shown(fields[1]), "find alone");
        Under(editor).OfType<RoundButton>().Single(b => b.Text == "\uE8AB").PerformClick();
        Assert.IsTrue(Shown(fields[1]), "the button shows it");
        Assert.AreEqual("one", fields[0].Text);
        editor.OpenFind(false);
        Assert.IsFalse(Shown(fields[1]));
        editor.OpenFind(true);
        Assert.IsTrue(Shown(fields[1]));
        Assert.AreEqual("one", fields[0].Text);
        editor.ToggleFind();
        Assert.IsFalse(editor.Finds);
        editor.OpenFind(true);
        Assert.AreEqual("one", fields[0].Text);
    }, "One two one");

    // The find bar takes the place of the host's header: the text stays where it is, and the host's buttons stay free.
    [TestMethod] public void Find_opens_in_the_header_and_leaves_its_corner() => OnItsThread((editor, _) =>
    {
        editor.Size = new Size(500, 300); Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);
        int row = 38 * editor.DeviceDpi / 96;
        editor.Head(row, new Size(70, 30));
        int top = editor.Input.Top;
        Assert.IsFalse(editor.Region!.IsVisible(10, 10), "the header is the host's");
        Assert.IsTrue(editor.Region.IsVisible(10, row + 5));
        editor.ToggleFind();
        Assert.AreEqual(top, editor.Input.Top, 1);
        Assert.IsTrue(editor.Region!.IsVisible(10, 10), "the bar");
        Assert.IsFalse(editor.Region.IsVisible(490, 10), "the host's buttons");
        Assert.IsLessThanOrEqualTo(430, Under(editor).OfType<FieldBox>().First().Right);
        editor.ToggleFind();
        Assert.IsFalse(editor.Region!.IsVisible(10, 10));
        Assert.AreEqual(top, editor.Input.Top);
    }, "One two one");

    // Words in hidden marks, in a list, a heading and a table: only they change, and the look stays.
    [TestMethod] public void Replacing_in_markdown_keeps_what_is_around() => OnItsThread((editor, path) =>
    {
        Replace(editor, "word", "a|b", "Replace all");
        Wait(editor.Save());
        Assert.AreEqual("# a|b\n\n- a|b **a|b** [x](http://a|b)\n  - a|b\n\n| a\\|b | c   |\n|------|-----|\n| 1    | 2   |\n", File.ReadAllText(path));
        editor.Input.Select(2, 3);
        Assert.IsTrue(editor.Input.SelectionFont!.Bold);
        editor.Input.Undo();
        Wait(editor.Save());
        Assert.AreEqual(Words, File.ReadAllText(path));
    }, Words, ".md");
}
