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
                try { test(editor, path); } catch (Exception ex) { failed = ex; }
            }
            catch (Exception ex) { failed ??= ex; }      // (the first one says why)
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

    [TestMethod] public void A_file_that_cannot_be_edited_is_shown_read_only_with_the_reason() => OnItsThread((editor, _) =>
    {
        Assert.IsTrue(editor.Input.ReadOnly);
        Assert.AreEqual("Not a text file", editor.Status);
    }, "a\0b");

    // The kind of line under a character: 0 none, 1 plain, 8 wavy.
    private static int LineUnder(TextEditor editor, int at)
    {
        int was = editor.Input.SelectionStart;
        editor.Input.Select(at, 1);
        var rtf = editor.Input.SelectedRtf!;
        editor.Input.Select(was, 0);
        return rtf.Contains("\\ulwave") ? 8 : System.Text.RegularExpressions.Regex.IsMatch(rtf, @"\\ul(?![a-z])") ? 1 : 0;
    }

    private static void Spelled(Action<TextEditor, string> test, string content, string ext) => OnItsThread((editor, path) =>
    {
        var was = TextEditor.Spelling;
        TextEditor.Spelling = new(() => new[] { new SpellCheckTests.Language("en-US", "one good word link and"), new SpellCheckTests.Language("cs-CZ", "dobré slovo") });
        try
        {
            editor.Size = new Size(500, 300);
            Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);
            Assert.AreEqual(0, editor.Misspelt.Count, "a text only looked at");
            typeof(TextEditor).GetField("_worked", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(editor, true);
            editor.Input.Select(1, 0); Wait(Task.Delay(200));
            test(editor, path);
        }
        finally { TextEditor.Spelling = was; TextEditor.CheckSpelling = true; }
    }, content, ext);

    private static string Wrong(TextEditor editor) => string.Join(" ", editor.Misspelt.Select(m => editor.Input.Text[m.Start..m.End]));

    // The answers come from the background: waited for, however busy the PC is.
    private static void Expect(TextEditor editor, string wrong)
    {
        for (int i = 0; i < 250 && Wrong(editor) != wrong; i++) Wait(Task.Delay(20));
        Assert.AreEqual(wrong, Wrong(editor));
    }

    [TestMethod] [DataRow(".txt")] [DataRow(".md")] public void Misspelt_words_are_underlined_in_any_language(string ext) => Spelled((editor, path) =>
    {
        var box = editor.Input;
        Expect(editor, "wrod slvo");
        int wrod = box.Text.IndexOf("wrod", StringComparison.Ordinal), slovo = box.Text.IndexOf("slovo", StringComparison.Ordinal);
        Assert.AreEqual(8, LineUnder(editor, wrod)); Assert.AreEqual(8, LineUnder(editor, wrod + 3)); Assert.AreEqual(0, LineUnder(editor, wrod + 4)); Assert.AreEqual(0, LineUnder(editor, slovo));
        Assert.IsFalse(editor.Changed, "a look is no change");

        editor.Correct(SpellWords.In(box.Text, wrod, wrod, null).Single(w => w.Text == "wrod"), "word");
        Wait(Task.Delay(100));
        Expect(editor, "slvo"); Assert.AreEqual(0, LineUnder(editor, wrod));
        box.Undo(); Wait(Task.Delay(100));
        Assert.AreEqual("one wrod dobré slvo slovo", box.Text, "one step back is the word, not its line");
        box.Select(0, 0); Wait(Task.Delay(100));      // (out of the word)
        Expect(editor, "wrod slvo");

        // the word being typed has no line until it is left, and what comes behind it has none
        box.Select(box.TextLength, 0); box.SelectedText = " goood"; Wait(Task.Delay(100));
        Expect(editor, "wrod slvo");
        box.SelectedText = " "; Wait(Task.Delay(100));
        Expect(editor, "wrod slvo goood");
        box.SelectedText = "x"; Wait(Task.Delay(100));
        Assert.AreEqual(8, LineUnder(editor, box.TextLength - 3)); Assert.AreEqual(0, LineUnder(editor, box.TextLength - 1));

        TextEditor.CheckSpelling = false;
        Assert.AreEqual("", Wrong(editor)); Assert.AreEqual(0, LineUnder(editor, wrod));
        Wait(editor.Save());
        Assert.AreEqual("one wrod dobré slvo slovo goood x", File.ReadAllText(path));
    }, "one wrod dobré slvo slovo", ext);

    [TestMethod] public void An_ignored_word_loses_its_line_everywhere() => Spelled((editor, _) =>
    {
        Expect(editor, "wrod slvo wrod");
        var words = SpellWords.In(editor.Input.Text, 0, editor.Input.TextLength, null);
        editor.Accept(() => TextEditor.Spelling.Ignore(words[1], words));
        Expect(editor, "slvo");
    }, "one wrod slvo wrod", ".txt");

    [TestMethod] public void A_click_beside_or_below_a_word_is_not_on_it() => Spelled((editor, _) =>
    {
        var word = SpellWords.In(editor.Input.Text, 0, editor.Input.TextLength, null)[1];
        var from = editor.Input.GetPositionFromCharIndex(word.Start); var to = editor.Input.GetPositionFromCharIndex(word.End);
        Assert.IsTrue(editor.On(word, new Point((from.X + to.X) / 2, from.Y + 5)));
        Assert.IsFalse(editor.On(word, new Point(to.X + 60, from.Y + 5)));
        Assert.IsFalse(editor.On(word, new Point((from.X + to.X) / 2, from.Y + 150)));
    }, "one wrod", ".txt");

    [TestMethod] public void A_line_stays_beside_hidden_marks_and_a_link_keeps_its_own() => Spelled((editor, _) =>
    {
        var box = editor.Input;
        Expect(editor, "wrod lnk");
        int lnk = box.Text.IndexOf("lnk", StringComparison.Ordinal), wrod = box.Text.IndexOf("wrod", StringComparison.Ordinal);
        Assert.AreEqual(8, LineUnder(editor, lnk)); Assert.AreEqual(8, LineUnder(editor, wrod));
        Assert.AreEqual(1, LineUnder(editor, box.Text.IndexOf("good link", StringComparison.Ordinal)));
        box.Select(box.Text.IndexOf("one", StringComparison.Ordinal), 0); box.SelectedText = "and "; Wait(Task.Delay(100));
        Expect(editor, "wrod lnk");
        Assert.AreEqual(8, LineUnder(editor, box.Text.IndexOf("wrod", StringComparison.Ordinal)));
        TextEditor.CheckSpelling = false;
        Assert.AreEqual(1, LineUnder(editor, box.Text.IndexOf("lnk", StringComparison.Ordinal)));
    }, "good\n\n- one **wrod** word\n\n[good link and lnk](http://x)", ".md");
}
