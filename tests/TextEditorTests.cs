using Twin;

namespace Twin.Tests;

// The editor on its own, with Windows' rich edit box: what it shows is what it saves.
[TestClass]
[DoNotParallelize]
public class TextEditorTests
{
    // The box wants a single-threaded apartment with a message loop, as in the window: the test pumps it while it waits.
    private static void Wait(Task task)
    {
        var until = Environment.TickCount64 + 10_000;
        while (!task.IsCompleted && Environment.TickCount64 < until) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(5); }
        Assert.IsTrue(task.IsCompleted, "timed out");
        task.GetAwaiter().GetResult();
    }

    private static void OnItsThread(Action<TextEditor, string> test, string content, string ext = ".txt")
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ext);
            try
            {
                File.WriteAllText(path, content);
                using var editor = new TextEditor();
                Wait(editor.Open(path));
                test(editor, path);
            }
            catch (Exception ex) { failed = ex; }
            finally { File.Delete(path); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); thread.Join();
        if (failed != null) Assert.Fail(failed.ToString());
    }

    [TestMethod] public void Typing_is_saved_and_discarding_brings_the_file_back() => OnItsThread((editor, path) =>
    {
        Assert.IsFalse(editor.Changed);
        var two = editor.Input.Text.IndexOf("two", StringComparison.Ordinal);
        Assert.IsTrue(editor.Input.GetPositionFromCharIndex(two).X < 40, "a tab is four characters");
        editor.Input.Select(0, 0); editor.Input.SelectedText = "new ";
        Assert.IsTrue(editor.Changed);
        Wait(editor.Save());
        Assert.AreEqual("new one\r\n\ttwo žluťoučký\r\n", File.ReadAllText(path));
        editor.Discard();
        var last = editor.Finish(); Wait(last);
        Assert.AreEqual("", last.Result);
        Assert.AreEqual("one\r\n\ttwo žluťoučký\r\n", File.ReadAllText(path));
    }, "one\r\n\ttwo žluťoučký\r\n");

    [TestMethod] public void Discarding_can_be_undone() => OnItsThread((editor, _) =>
    {
        Assert.AreEqual(0, editor.Input.SelectionStart);      // shown from its top
        editor.ToEnd();
        Assert.AreEqual(1, editor.Input.SelectionStart);
        editor.Input.SelectedText = "x";
        editor.Discard();
        Assert.AreEqual("a", editor.Input.Text);
        editor.Input.Undo();
        Assert.AreEqual("ax", editor.Input.Text);
    }, "a");

    private const string Md = "# Title\r\n\r\nsome **bold** and [a link](http://x)\r\n\r\n- item\r\n```\r\ncode\r\n```\r\n";

    // What is hidden or big is only a look: the text is the source, byte for byte.
    [TestMethod] public void Markdown_is_formatted_and_saved_as_its_source() => OnItsThread((editor, path) =>
    {
        var box = editor.Input;
        Assert.AreEqual(Md.Replace("\r\n", "\n"), box.Text);
        box.Select(2, 5); Assert.IsTrue(box.SelectionFont!.Bold); Assert.IsTrue(box.SelectionFont.SizeInPoints > 13);
        var bold = box.Text.IndexOf("bold", StringComparison.Ordinal);
        box.Select(bold, 4); Assert.IsTrue(box.SelectionFont!.Bold);
        box.Select(bold - 7, 4); Assert.IsFalse(box.SelectionFont!.Bold);
        box.Select(box.Text.IndexOf("item", StringComparison.Ordinal), 4); Assert.IsTrue(box.SelectionBullet);
        // the marks take no room
        Assert.AreEqual(box.GetPositionFromCharIndex(bold - 2).X, box.GetPositionFromCharIndex(bold).X);

        box.Select(box.Text.IndexOf("some", StringComparison.Ordinal), 0); box.SelectedText = "Now ";
        Wait(editor.Save());
        Assert.AreEqual(Md.Replace("some", "Now some"), File.ReadAllText(path));
        box.Undo();
        Assert.AreEqual(Md.Replace("\r\n", "\n"), box.Text, "undo takes back the typing, not the look");
        var last = editor.Finish(); Wait(last);
        Assert.AreEqual(Md, File.ReadAllText(path));
    }, Md, ".md");

    [TestMethod] public void Commands_change_the_source_and_copy_gives_it_formatted() => OnItsThread((editor, path) =>
    {
        var box = editor.Input;
        box.Select(0, 4);
        editor.Format(MdCmd.Bold);
        Assert.AreEqual("**word** two", box.Text);
        Assert.AreEqual("word", box.SelectedText);
        Assert.IsTrue(box.SelectionFont!.Bold);
        DataObject? copied = null;
        var was = TextEditor.ToClipboard; TextEditor.ToClipboard = d => copied = d;
        try
        {
            editor.Copy();
            Assert.AreEqual("word", copied!.GetData(DataFormats.UnicodeText));
            StringAssert.Contains(System.Text.Encoding.UTF8.GetString(((MemoryStream)copied.GetData(DataFormats.Html)!).ToArray()), "<b>word</b>");
            box.SelectAll(); editor.Copy(asSource: true);
            Assert.AreEqual("**word** two", copied.GetData(DataFormats.UnicodeText));
        }
        finally { TextEditor.ToClipboard = was; }
        Wait(editor.Save());
        Assert.AreEqual("**word** two", File.ReadAllText(path));
    }, "word two", ".md");

    // Places beside hidden characters: what is inserted must land where the rule says.
    [TestMethod] public void A_command_beside_hidden_marks_changes_the_right_place() => OnItsThread((editor, _) =>
    {
        editor.Input.Select(5, 0);
        editor.Format(MdCmd.Indent);
        Assert.AreEqual("- a\n  - b\n    - c", editor.Input.Text);      // the sub-item comes along
        editor.Format(MdCmd.Outdent);
        Assert.AreEqual("- a\n- b\n  - c", editor.Input.Text);
    }, "- a\n- b\n  - c", ".md");

    [TestMethod] public void Formatting_a_text_file_asks_and_makes_it_markdown() => OnItsThread((editor, path) =>
    {
        var md = Path.ChangeExtension(path, ".md");
        var was = TextEditor.AskConvert;
        try
        {
            editor.Input.Select(0, 4);
            TextEditor.AskConvert = (_, _, _) => null;
            Wait(editor.Format(MdCmd.Bold));
            Assert.AreEqual("word two", editor.Input.Text);
            Assert.IsFalse(File.Exists(md));
            TextEditor.AskConvert = (_, _, _) => false;      // a copy
            string now = "";
            editor.Converted += (_, to) => now = to;
            Wait(editor.Format(MdCmd.Bold));
            Assert.AreEqual(md, now);
            Wait(editor.Save());
            Assert.AreEqual("word two", File.ReadAllText(path));
            Assert.AreEqual("**word** two", File.ReadAllText(md));
        }
        finally { TextEditor.AskConvert = was; File.Delete(md); }
    }, "word two");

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

    [TestMethod] public void A_table_is_shown_with_lines_and_kept_in_line_while_typing() => OnItsThread((editor, path) =>
    {
        editor.Size = new Size(500, 300);
        Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);
        var box = editor.Input;
        box.Select(2, 1); box.SelectedText = "longer";
        Wait(Task.Delay(100));
        Assert.AreEqual("| longer\t| b\t|\n|---|---|\n| 1\t| 2\t|", box.Text);
        Assert.AreEqual(8, box.SelectionStart);
        // the columns stand under each other, whatever the letters are
        int X(string word) => box.GetPositionFromCharIndex(box.Text.IndexOf(word, StringComparison.Ordinal)).X;
        Assert.AreEqual(X("b"), X("2"));
        Wait(editor.Save());
        Assert.AreEqual("| longer | b   |\n|--------|-----|\n| 1      | 2   |", File.ReadAllText(path));
        editor.Table(TableCmd.RowBelow);
        Assert.AreEqual(4, box.Text.Split('\n').Length);
        Wait(Task.Delay(100));
        Assert.AreEqual(X("b"), X("2"));      // still, after a change made by a command
    }, "| a   | b   |\n|-----|-----|\n| 1   | 2   |", ".md");

    [TestMethod] public void The_columns_of_a_table_in_a_list_line_up_in_every_row() => OnItsThread((editor, _) =>
    {
        editor.Size = new Size(500, 300);
        Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);
        var box = editor.Input;
        Wait(Task.Delay(100));
        var second = box.Text.Split('\n').Skip(1).Where((_, i) => i != 1).Select(row => box.GetPositionFromCharIndex(box.Text.IndexOf(row, StringComparison.Ordinal) + row.IndexOf('|', 3)).X).ToList();
        Assert.AreEqual(1, second.Distinct().Count(), string.Join(",", second));
        // and after a change made by a key or the menu
        box.Select(box.Text.LastIndexOf('|') - 1, 0);
        editor.Table(TableCmd.RowBelow);
        Wait(Task.Delay(100));
        var rows = box.Text.Split('\n').Select((row, i) => (row, i)).Where(r => r.i > 0 && r.i != 2).ToList();
        var after = rows.Select(r => box.GetPositionFromCharIndex(box.Text.Split('\n').Take(r.i).Sum(l => l.Length + 1) + r.row.IndexOf('|', 3)).X).ToList();
        Assert.AreEqual(4, after.Count);
        Assert.AreEqual(1, after.Distinct().Count(), string.Join(",", after));
        Assert.IsTrue(after[0] > box.GetPositionFromCharIndex(box.Text.IndexOf("name", StringComparison.Ordinal) + 3).X, "as wide as the words: " + after[0]);
    }, "- item\n  | name | qty |\n  |---|---|\n  | milk | 2 |\n  |   |   |", ".md");

    private static void Press(TextEditor editor, Keys key)
    {
        var m = typeof(TextEditor).GetMethod("ProcessCmdKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        Assert.IsTrue((bool)m.Invoke(editor, new object[] { new Message(), key })!, key.ToString());
        Wait(Task.Delay(40));
    }

    [TestMethod] public void Shift_Tab_held_ends_at_the_start_of_the_line_and_Delete_takes_an_empty_table() => OnItsThread((editor, _) =>
    {
        editor.Size = new Size(500, 300);
        Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);
        var box = editor.Input;
        box.Select(box.Text.IndexOf('b') + 1, 0);
        for (int i = 0; i < 4; i++) Press(editor, Keys.Shift | Keys.Tab);
        Assert.AreEqual("- a\nb\n| \t| \t|\n|---|---|\nx", box.Text);
        Assert.AreEqual(4, box.SelectionStart);
        box.Select(5, 0);
        Press(editor, Keys.Delete);
        Assert.AreEqual("- a\nb\nx", box.Text);
    }, "- a\n  - b\n|  |  |\n|---|---|\nx", ".md");

    private static IEnumerable<Control> Under(Control c) => c.Controls.Cast<Control>().SelectMany(k => Under(k).Prepend(k));

    // The bar as it is used: its fields, then a button.
    private static void Replace(TextEditor editor, string what, string with, string button)
    {
        editor.Size = new Size(500, 300);
        Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);
        editor.OpenFind(true);
        var fields = Under(editor).OfType<FieldBox>().ToList();
        (fields[0].Text, fields[1].Text) = (what, with);
        Under(editor).OfType<RoundButton>().Single(b => b.Text == button).PerformClick();
        Wait(Task.Delay(40));
    }

    [TestMethod] public void Replacing_all_is_one_step_and_is_saved() => OnItsThread((editor, path) =>
    {
        Replace(editor, "one", "three", "Replace all");
        Assert.AreEqual("three two\nthree\n", editor.Input.Text);
        Wait(editor.Save());
        Assert.AreEqual("three two\r\nthree\r\n", File.ReadAllText(path));
        editor.Input.Undo();
        Assert.AreEqual("one two\nOne\n", editor.Input.Text);
    }, "one two\r\nOne\r\n");

    [TestMethod] public void Replacing_one_goes_on_to_the_next() => OnItsThread((editor, _) =>
    {
        Replace(editor, "one", "x", "Replace");
        Assert.AreEqual("x two one", editor.Input.Text);
        Assert.AreEqual((6, 3), (editor.Input.SelectionStart, editor.Input.SelectionLength));
    }, "one two one");

    private static Color Back(TextEditor e, int at) { e.Input.Select(at, 1); return e.Input.SelectionBackColor; }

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
        Under(editor).OfType<RoundButton>().Single(b => b.Text == "\uE8BB").PerformClick();
        Lit("xs two x\nOne");
        editor.Input.Undo();
        Lit("ones two one\nOne");

        void Lit(string text, params int[] wanted)
        {
            Assert.AreEqual(text, editor.Input.Text);
            CollectionAssert.AreEqual(wanted, Enumerable.Range(0, text.Length).Where(i => Back(editor, i).ToArgb() == TextEditor.HitColor.ToArgb()).ToArray(), text);
        }
    }, "one two one\nOne");

    [TestMethod] public void Code_has_its_background_back_after_the_search() => OnItsThread((editor, _) =>
    {
        editor.Size = new Size(500, 300); Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);
        Color inline = Back(editor, 3), block = Back(editor, 15), paper = Back(editor, 0);
        Assert.AreNotEqual(paper, inline);
        Replace(editor, "code", "", "Aa");
        Assert.AreEqual(TextEditor.HitColor.ToArgb(), Back(editor, 3).ToArgb());
        Assert.AreEqual(TextEditor.HitColor.ToArgb(), Back(editor, 15).ToArgb());
        Under(editor).OfType<RoundButton>().Single(b => b.Text == "\uE8BB").PerformClick();
        Assert.AreEqual((inline.ToArgb(), block.ToArgb(), paper.ToArgb()), (Back(editor, 3).ToArgb(), Back(editor, 15).ToArgb(), Back(editor, 0).ToArgb()));
    }, "a `code`\n\n```\ncode x\n```\n", ".md");

    private static int Top(TextEditor e) => e.Input.GetPositionFromCharIndex(0).Y;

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

    private static bool Shown(Control field) => field.Bottom <= field.Parent!.Height;      // (the bar has room for it)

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
        Under(editor).OfType<RoundButton>().Single(b => b.Text == "\uE8BB").PerformClick();
        editor.OpenFind(true);
        Assert.AreEqual("one", fields[0].Text);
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
    private const string Words = "# word\n\n- word **word** [x](http://word)\n  - word\n\n| word | c   |\n|------|-----|\n| 1    | 2   |\n";

    [TestMethod] public void A_file_that_cannot_be_edited_is_shown_read_only_with_the_reason() => OnItsThread((editor, _) =>
    {
        Assert.IsTrue(editor.Input.ReadOnly);
        Assert.AreEqual("Not a text file", editor.Status);
    }, "a\0b");
}
