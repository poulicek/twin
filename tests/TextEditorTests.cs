using Twin;

namespace Twin.Tests;

// The editor on its own, with Windows' rich edit box: what it shows is what it saves.
[TestClass]
[DoNotParallelize]
public partial class TextEditorTests
{
    private static int X(TextEditor e, string word) => e.Input.GetPositionFromCharIndex(e.Input.Text.IndexOf(word, StringComparison.Ordinal)).X;

    // The size is only how the text is seen: the source stays, columns stand under each other, and the next file is as large.
    [TestMethod] public void Zoom_keeps_text_and_columns_and_goes_back_to_100() => OnItsThread((editor, path) =>
    {
        editor.Size = new(900, 500);
        var text = editor.Input.Text;
        editor.ZoomTo(110); editor.ZoomTo(100);      // (opened before it had a size: the columns are measured now)
        int at100 = X(editor, "two"), told = 0;
        editor.StatusChanged += () => told++;
        editor.ZoomTo(200);
        Assert.AreEqual(2f, editor.Input.ZoomFactor, 0.01f);
        Assert.IsTrue(told > 0, "the host is told");
        Assert.AreEqual(X(editor, "two"), X(editor, "four"));
        Assert.IsTrue(Math.Abs(X(editor, "two") - 2 * at100) < 20, $"{at100} -> {X(editor, "two")}");
        Assert.AreEqual(text, editor.Input.Text);
        Assert.IsFalse(editor.Changed); Assert.IsFalse(editor.Input.CanUndo);
        Wait(editor.Open(path));
        Assert.AreEqual(200, editor.Zoom);
        Assert.AreEqual(2f, editor.Input.ZoomFactor, 0.01f);
        Assert.AreEqual(X(editor, "two"), X(editor, "four"));
        editor.ZoomWheel(-120);
        Assert.AreEqual(200, editor.Zoom, "not while it does not have the keys");
        editor.Turn(-120);
        Assert.AreEqual(190, editor.Zoom);
        editor.ZoomTo(100);
        Assert.AreEqual(1f, editor.Input.ZoomFactor, 0.01f);
        Assert.AreEqual(at100, X(editor, "two"));
    }, "| a longer cell | two |\n|---|---|\n| three | four |\n", ".md");

    [TestMethod] public void Emoji_grow_with_the_text() => OnItsThread((editor, _) =>
    {
        editor.Size = new(900, 300);
        int Wide(string emoji) { int at = editor.Input.Text.IndexOf(emoji, StringComparison.Ordinal); return editor.Input.GetPositionFromCharIndex(at + emoji.Length).X - editor.Input.GetPositionFromCharIndex(at).X; }
        var (one, two) = (Wide("✅"), Wide("😀"));
        editor.ZoomTo(200);
        Assert.AreEqual(2.0 * one, Wide("✅"), 3); Assert.AreEqual(2.0 * two, Wide("😀"), 3);
    }, "a ✅ b 😀 c");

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

    // The box wants a single-threaded apartment with a message loop, as in the window: the test pumps it while it waits.
    private static void Wait(Task task)
    {
        var until = Environment.TickCount64 + 10_000;
        while (!task.IsCompleted && Environment.TickCount64 < until) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(5); }
        Assert.IsTrue(task.IsCompleted, "timed out");
        task.GetAwaiter().GetResult();
    }

    // For what comes from the background: no longer than it takes.
    private static void Until(Func<bool> done, string what)
    {
        for (var until = Environment.TickCount64 + 10_000; !done() && Environment.TickCount64 < until;) Wait(Task.Delay(5));
        Assert.IsTrue(done(), what);
    }

    private static void OnItsThread(Action<TextEditor, string> test, string content, string ext = ".txt")
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            // as under Application.Run: what is awaited goes on on this thread, also after DoEvents (which takes the context it installed away again)
            System.Windows.Forms.WindowsFormsSynchronizationContext.AutoInstall = false;
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Forms.WindowsFormsSynchronizationContext());
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ext);
            try
            {
                File.WriteAllText(path, content);
                using var editor = new TextEditor();
                Wait(editor.Open(path));
                Assert.IsTrue(editor.Input.ReadOnly, "only read at first");
                editor.BeginEdit();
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

    [TestMethod] public void The_text_as_shown_is_saved_as_pdf() => OnItsThread((editor, path) =>
    {
        var to = Path.ChangeExtension(path, ".pdf");
        var was = TextEditor.AskPdf;
        try
        {
            TextEditor.AskPdf = (_, _) => null;
            Wait(editor.SavePdf());
            Assert.IsFalse(File.Exists(to));
            TextEditor.AskPdf = (_, from) => { Assert.AreEqual(path, from); return to; };
            Wait(editor.SavePdf());
            Assert.IsTrue(new FileInfo(to).Length > 1000);
            Assert.AreEqual("Saved as " + Path.GetFileName(to), editor.Status);
        }
        finally { TextEditor.AskPdf = was; File.Delete(to); }
    }, "# a\n\nb", ".md");

    // Places beside hidden characters: what is inserted must land where the rule says.
    [TestMethod] public void A_command_beside_hidden_marks_changes_the_right_place() => OnItsThread((editor, _) =>
    {
        editor.Input.Select(5, 0);
        editor.Format(MdCmd.Indent);
        Assert.AreEqual("- a\n  - b\n    - c", editor.Input.Text);      // the sub-item comes along
        editor.Format(MdCmd.Outdent);
        Assert.AreEqual("- a\n- b\n  - c", editor.Input.Text);
    }, "- a\n- b\n  - c", ".md");

    [TestMethod] public void A_text_file_is_formatted_like_Markdown_and_stays_a_text_file() => OnItsThread((editor, path) =>
    {
        var box = editor.Input;
        foreach (var item in new[] { "one", "two" }) { box.Select(box.Text.IndexOf(item, StringComparison.Ordinal), 3); Assert.IsTrue(box.SelectionBullet, item); }
        box.Select(2, 5); Assert.IsTrue(box.SelectionFont!.Bold);
        Assert.IsFalse(editor.Changed, "a look is no change");
        box.Select(box.Text.IndexOf("word", StringComparison.Ordinal), 4);
        editor.Format(MdCmd.Bullet);      // (a list is no Markdown of its own: nothing is asked)
        Wait(editor.Save());
        Assert.AreEqual("# Title\r\n- one\r\n-two\r\n\r\n- word\r\n", File.ReadAllText(path));
        Assert.IsFalse(File.Exists(Path.ChangeExtension(path, ".md")));
    }, "# Title\r\n- one\r\n-two\r\n\r\nword\r\n");

    [TestMethod] public void Adding_Markdown_to_a_text_file_asks_and_makes_it_markdown() => OnItsThread((editor, path) =>
    {
        var md = Path.ChangeExtension(path, ".md");
        var was = TextEditor.AskConvert;
        try
        {
            editor.Input.Select(0, 4);
            TextEditor.AskConvert = (_, _, _) => null;
            Wait(editor.Format(MdCmd.Bold));
            Assert.AreEqual("word two\n- *", editor.Input.Text[..12]);
            Assert.IsFalse(File.Exists(md)); Assert.IsFalse(editor.Input.ReadOnly);
            TextEditor.AskConvert = (_, _, _) => false;      // a copy
            string now = "";
            editor.Converted += (_, to) => now = to;
            Wait(editor.Format(MdCmd.Bold));
            Assert.AreEqual(md, now);
            Assert.AreEqual("word", editor.Input.SelectedText);
            TextEditor.AskConvert = (_, _, _) => throw new InvalidOperationException("asked again");
            Wait(editor.Format(MdCmd.Italic));
            Wait(editor.Save());
            Assert.AreEqual(Table, File.ReadAllText(path));
            Assert.AreEqual("***word***" + Table[4..], File.ReadAllText(md));
        }
        finally { TextEditor.AskConvert = was; File.Delete(md); }
    }, Table);

    private const string Table = "word two\r\n- *it*\r\n\r\n| a longer cell | b |\r\n|---|---|\r\n| c | d |\r\n";

    [TestMethod] public void Taking_Markdown_away_from_a_text_file_does_not_ask() => OnItsThread((editor, path) =>
    {
        var was = TextEditor.AskConvert;
        try
        {
            TextEditor.AskConvert = (_, _, _) => throw new InvalidOperationException("asked");
            editor.Input.Select(2, 4);
            Wait(editor.Format(MdCmd.Bold));
            Wait(editor.Save());
            Assert.AreEqual("word", File.ReadAllText(path));
        }
        finally { TextEditor.AskConvert = was; }
    }, "**word**");

    // Looks after every message of the box whether its cursor is shown.
    private sealed class CaretWatch : NativeWindow
    {
        public readonly List<string> Seen = new();
        public static bool Shown { get { var i = new Gui { Size = System.Runtime.InteropServices.Marshal.SizeOf<Gui>() }; return GetGUIThreadInfo(GetCurrentThreadId(), ref i) && (i.Flags & 1) != 0; } }
        protected override void WndProc(ref Message m) { base.WndProc(ref m); if (Shown) Seen.Add($"0x{m.Msg:X}"); }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct Gui { public int Size, Flags; public nint Active, Focus, Capture, Menu, Move, Caret; public int L, T, R, B; }
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref Gui info);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    }

    // Going from file to file with the keys in a text only read never shows a cursor.
    [TestMethod] public void No_cursor_flashes_while_another_file_is_opened_to_read() => OnItsThread((editor, path) =>
    {
        using var window = new Unseen { ClientSize = new Size(500, 307) };
        editor.Size = window.ClientSize;
        window.Controls.Add(editor); window.Show(); editor.Input.Focus(); Wait(Task.Delay(50));
        Assert.IsTrue(CaretWatch.Shown, "one is there while editing");
        editor.EndEditing(); Wait(Task.Delay(50));
        Assert.IsFalse(CaretWatch.Shown);
        var other = path + ".md";
        var watch = new CaretWatch(); watch.AssignHandle(editor.Input.Handle);
        try
        {
            File.WriteAllText(other, "# other\n- file");
            Wait(editor.Open(other)); Wait(Task.Delay(50));
            Wait(editor.Open(path)); Wait(Task.Delay(50));
            Assert.AreEqual("", string.Join(" ", watch.Seen.Distinct()));
            editor.BeginEdit(); Wait(Task.Delay(50));
            Assert.IsTrue(CaretWatch.Shown, "and again when it is edited");
        }
        finally { watch.ReleaseHandle(); File.Delete(other); }
    }, "# one\n- two");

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

    private static void Click(TextEditor editor, int y)
    {
        SendMessage(editor.Input.Handle, 0x201 /* WM_LBUTTONDOWN */, 1, y << 16 | 40); SendMessage(editor.Input.Handle, 0x202, 0, y << 16 | 40);
        Wait(Task.Delay(30));
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, nint w, nint l);

    // The wheel goes to the very end, whatever the height of the last line: a click on it has nothing to bring in sight.
    [TestMethod] [DataRow("The end")] [DataRow("# Heading")] [DataRow("---")] [DataRow("| a | b |\n|---|---|\n| 1 | 2 |")] [DataRow("| a | b |\n|---|---|\n| 1 | 2 |\n")]
    public void A_click_on_the_last_line_does_not_scroll(string end) => OnItsThread((editor, _) =>
    {
        editor.Size = new Size(500, 307);
        Assert.IsTrue(editor.Handle != 0 && editor.Input.Handle != 0);
        editor.Input.Focus(); Wait(Task.Delay(30));
        for (int i = 0; i < 300; i++) editor.Wheel(-120);
        int top = Top(editor);
        Assert.IsTrue(top < -1000);
        Click(editor, editor.Input.ClientSize.Height - 8);
        Assert.IsTrue(editor.Input.SelectionStart > editor.Input.TextLength - 12, "the last line was clicked");
        Assert.AreEqual(top, Top(editor));
    }, string.Concat(Enumerable.Repeat("some words\n\n---\n\n", 40)) + end, ".md");

    // Numbered items' words, wrapped ones too, begin in the column of bulleted items' words, on every level.
    [TestMethod] public void Numbers_and_bullets_share_the_words_column() => OnItsThread((editor, _) =>
    {
        var box = editor.Input;
        editor.Size = new Size(300, 407);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show(); Wait(Task.Delay(50));
        Point At(string of) => box.GetPositionFromCharIndex(box.Text.IndexOf(of, StringComparison.Ordinal));
        foreach (var other in new[] { "one", "ten" }) Assert.AreEqual(At("plain").X, At(other).X, 1.01, other);
        Assert.AreEqual(At("under").X, At("deep").X, 1.01, "nested");
        int wrapped = box.Text.IndexOf("ten", StringComparison.Ordinal);
        while (box.GetPositionFromCharIndex(wrapped).Y == At("ten").Y) wrapped++;
        Assert.AreEqual(At("plain").X, box.GetPositionFromCharIndex(wrapped).X, 1.01, "wrapped");
    }, "- plain\n1. one\n10. ten " + string.Concat(Enumerable.Repeat("many words ", 12)) + "\n  - under\n  2. deep", ".md");

    // Backspace on the empty last line of a text takes it away, and nothing else happens.
    [TestMethod] [DataRow(".txt")] [DataRow(".md")]
    public void The_empty_last_line_can_be_taken_away(string ext) => OnItsThread((editor, _) =>
    {
        var box = editor.Input;
        box.Select(box.TextLength - 1, 1); box.SelectedText = "";
        Assert.AreEqual("a\n", box.Text);
        box.Select(box.TextLength - 1, 1); box.SelectedText = "";
        Assert.AreEqual("a", box.Text);
    }, "a\n\n", ext);

    // Ctrl+1 … 9 set an item's emoji; where its words begin the bullet is a button for them, and only there.
    [TestMethod] public void Emoji_for_an_item_by_key_and_button() => OnItsThread((editor, _) =>
    {
        var box = editor.Input;
        editor.Size = new Size(500, 307);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show(); Wait(Task.Delay(50));
        box.Focus();
        Control? Button() => editor.Controls.Cast<Control>().FirstOrDefault(c => c.GetType().Name == "EmojiButton" && c.Visible);
        box.Select(box.Text.IndexOf("one", StringComparison.Ordinal), 0); Wait(Task.Delay(50));
        var shown = Button();
        Assert.IsNotNull(shown, "at the start of an item");
        var words = box.GetPositionFromCharIndex(box.SelectionStart);
        Assert.IsTrue(shown.Right <= box.Left + words.X && shown.Top < box.Top + words.Y + 10 && shown.Bottom > box.Top + words.Y + 10, $"on the bullet, over no words: {shown.Bounds} {words}");
        Press(editor, Keys.Control | Keys.D2);
        Assert.AreEqual("- ✅ one\nplain", box.Text);
        Assert.IsNotNull(Button(), "behind the emoji");
        Press(editor, Keys.Control | Keys.D2);
        Assert.AreEqual("- one\nplain", box.Text);
        box.Select(box.TextLength, 0); Wait(Task.Delay(50));
        Assert.IsNull(Button(), "not in other lines");
        Press(editor, Keys.Control | Keys.Alt | Keys.D2);
        Assert.AreEqual("- one\n## plain", box.Text);
    }, "- one\nplain", ".md");

    // Only a box in a window has the keys: this one is transparent and leaves the active window alone.
    private sealed class Unseen : Form
    {
        public Unseen() { ShowInTaskbar = false; FormBorderStyle = FormBorderStyle.None; Opacity = 0; }
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x20 /* WS_EX_NOACTIVATE | WS_EX_TRANSPARENT */; return p; } }
    }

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

    // Emoji are in colour, on the colour they stand on, and the text and its undo history know nothing of it.
    [TestMethod] public void Emoji_are_shown_in_colour() => OnItsThread((editor, path) =>
    {
        var box = editor.Input;
        editor.Size = new Size(500, 307);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show(); Wait(Task.Delay(50));
        int Yellow(string of)
        {
            int at = box.Text.IndexOf(of, StringComparison.Ordinal);
            var start = box.GetPositionFromCharIndex(at); var end = box.GetPositionFromCharIndex(at + of.Length);
            using var picture = new Bitmap(box.Width, box.Height);
            box.DrawToBitmap(picture, new(0, 0, box.Width, box.Height));
            bool Is(int x, int y) => picture.GetPixel(x, y) is { R: > 200, G: > 130, B: < 110 };
            // (three side by side: the edges of letters have colours, too)
            return (from x in Enumerable.Range(start.X + 1, end.X - start.X - 2) from y in Enumerable.Range(start.Y, 20) where Is(x - 1, y) && Is(x, y) && Is(x + 1, y) select x).Count();
        }
        Assert.IsTrue(Yellow("🟡") > 30);
        Assert.AreEqual(0, Yellow("words"));
        box.Select(0, 5); Assert.IsTrue(Yellow("🟡") > 30);
        box.Select(box.TextLength, 0); box.SelectedText = "💛";
        Assert.IsTrue(Yellow("💛") > 30);
        box.Undo();
        Assert.AreEqual("a 🟡 words", box.Text);
        Wait(editor.Save());
        Assert.AreEqual("a 🟡 words", File.ReadAllText(path));
    }, "a 🟡 words", ".md");

    // An item that begins with an emoji has no bullet, and its words, wrapped ones too, begin where those of the other items do.
    [TestMethod] public void An_emoji_stands_in_place_of_the_bullet() => OnItsThread((editor, _) =>
    {
        var box = editor.Input;
        editor.Size = new Size(300, 407);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show(); Wait(Task.Delay(50));
        int X(string of) => box.GetPositionFromCharIndex(box.Text.IndexOf(of, StringComparison.Ordinal)).X;
        foreach (var (plain, others) in new[] { ("plain", new[] { "check", "heart", "bold", "thumb", "family", "strong", "further" }), ("under", new[] { "deep" }) })
            foreach (var other in others) Assert.AreEqual(X(plain), X(other), 1.01, other);
        int check = box.Text.IndexOf("check", StringComparison.Ordinal), wrapped = check;
        while (box.GetPositionFromCharIndex(wrapped).Y == box.GetPositionFromCharIndex(check).Y) wrapped++;
        Assert.IsTrue(wrapped < box.Text.IndexOf('\n', check), "the item wraps");
        Assert.AreEqual(X("plain"), box.GetPositionFromCharIndex(wrapped).X, 1.01, "wrapped");
        box.Select(check, 0); Assert.IsFalse(box.SelectionBullet);
        box.Select(box.Text.IndexOf("plain", StringComparison.Ordinal), 0); Assert.IsTrue(box.SelectionBullet);
        // the emoji gone, the bullet is back
        int mark = box.Text.IndexOf("✅ ", StringComparison.Ordinal);
        box.Select(mark, 2); box.SelectedText = "";
        box.Select(mark, 0); Assert.IsTrue(box.SelectionBullet);
        Assert.AreEqual(X("plain"), X("check"), 1.01);
    }, "- plain\n- ✅ check " + string.Concat(Enumerable.Repeat("many words ", 12)) + "\n- ❤️ heart\n- **🟡 bold** x\n- 👍🏽 thumb\n- 👨‍👩‍👧 family\n- **👍🏽 strong**\n  further\n  - under\n  - ⏳ deep", ".md");

    // The picture stands where the bullet would, with a space behind it and without.
    [TestMethod]
    [DataRow(100)] [DataRow(150)] [DataRow(200)]
    public void An_emoji_for_a_bullet_stands_in_the_bullets_middle(int zoom) => OnItsThread((editor, _) =>
    {
        var box = editor.Input;
        editor.Size = new Size(300, 307);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show(); Wait(Task.Delay(50));
        editor.ZoomTo(zoom); Wait(Task.Delay(50));
        int column = box.GetPositionFromCharIndex(box.Text.IndexOf("plain", StringComparison.Ordinal)).X;
        using var picture = new Bitmap(box.Width, box.Height);
        box.DrawToBitmap(picture, new(0, 0, box.Width, box.Height));
        foreach (var words in new[] { "loose", "tight" })
        {
            var at = box.GetPositionFromCharIndex(box.Text.IndexOf(words, StringComparison.Ordinal));
            var yellow = (from x in Enumerable.Range(0, at.X) from y in Enumerable.Range(at.Y, 18 * zoom / 100) where picture.GetPixel(x, y) is { R: > 200, G: > 130, B: < 110 } select x).ToList();
            Assert.IsTrue(yellow.Count > 30, words);
            Assert.AreEqual(at.X - 13.3 * box.DeviceDpi / 96 * zoom / 100, (yellow.Min() + yellow.Max()) / 2.0, 1.6, words);
            Assert.AreEqual(column, at.X, 1.01 * zoom / 100, words);
        }
    }, "- plain\n- 🟡 loose\n- 🟡tight", ".md");

    // The box takes short ones (one character) from a narrower font of its own.
    [TestMethod]
    [DataRow(".txt")] [DataRow(".md")]
    public void Short_emoji_are_as_wide_as_the_others(string ext) => OnItsThread((editor, _) =>
    {
        var box = editor.Input;
        editor.Size = new Size(500, 307);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show(); Wait(Task.Delay(50));
        int Wide(string of) { int at = box.Text.IndexOf(of, StringComparison.Ordinal); return box.GetPositionFromCharIndex(at + of.Length).X - box.GetPositionFromCharIndex(at).X; }
        int wide = Wide("💪");
        Assert.AreEqual(wide, Wide("✅")); Assert.AreEqual(wide, Wide("⏳"));
        box.Select(box.TextLength, 0); box.SelectedText = "⭐"; box.SelectedText = "x"; box.SelectedText = "y";
        Assert.AreEqual(wide, Wide("⭐"));
        Assert.AreEqual((box.TextLength, 0), (box.SelectionStart, box.SelectionLength));
        box.Select(box.TextLength - 1, 1); Assert.AreEqual(Ui.Text, box.SelectionFont!.Name);      // (not the emoji's)
        box.Select(box.TextLength, 0);
        while (box.CanUndo) box.Undo();
        Assert.AreEqual("a 💪✅⏳👍 b", box.Text);
        Assert.AreEqual(wide, Wide("✅"));
    }, "a 💪✅⏳👍 b", ext);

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

    // The last row of a table that ends the file is broken in two: the grid closes under both.
    [TestMethod] public void The_grid_reaches_under_a_wrapped_last_row() => OnItsThread((editor, _) =>
    {
        editor.Size = new Size(300, 400);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show(); Wait(Task.Delay(100));
        int last = editor.Input.GetPositionFromCharIndex(editor.Input.TextLength - 1).Y;
        int under = Under(editor.Input).Where(c => c.Visible && c.Height < 5).Max(c => c.Top);
        Assert.IsTrue(under > last + 10, $"bottom line {under}, last words at {last}");
    }, "| a | b |\n|---|---|\n| 1 | " + string.Join(" ", Enumerable.Repeat("words", 20)) + " |", ".md");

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

    // They are made anew only when something has moved: after each change they are where a layer made from nothing has them.
    [TestMethod] public void The_lines_of_a_list_follow_every_change() => OnItsThread((editor, _) =>
    {
        var box = editor.Input;
        editor.Size = new Size(400, 500);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show(); Wait(Task.Delay(100));
        string Seen()
        {
            var lines = Under(box).Single(c => c.Visible && c.Height > box.ClientSize.Height);
            using var g = box.CreateGraphics(); using var shape = lines.Region!.Clone();
            shape.Translate(0, lines.Top); shape.Intersect(new Rectangle(Point.Empty, box.ClientSize));
            using var same = new System.Drawing.Drawing2D.Matrix();
            return string.Join(" ", shape.GetRegionScans(same));
        }
        string last = "";
        void Same(string after, bool moved = true)
        {
            Wait(Task.Delay(30));
            var now = Seen();
            if (moved) Assert.AreNotEqual(last, now, after + ": moved");
            editor.Height += 40; Wait(Task.Delay(20)); editor.Height -= 40; Wait(Task.Delay(20));      // (another size: made anew)
            Assert.AreEqual(last = Seen(), now, after);
        }
        Same("opened");
        box.Focus();
        // the marks of one long line take a row more, then those of another: what is below both stays, what is between them moves
        int one = box.Text.IndexOf("[one", StringComparison.Ordinal), two = box.Text.IndexOf("[two", StringComparison.Ordinal);
        // (the editor leaves the marks alone while a mouse button is down, and it may be: somebody works at this PC)
        void Put(int at) { do { box.Select(0, 0); while (Control.MouseButtons != MouseButtons.None) Wait(Task.Delay(20)); box.Select(at, 0); } while (Control.MouseButtons != MouseButtons.None); }
        Put(one); Same("cursor on the first");
        Put(two); Same("cursor on the second");
        box.Select(box.Text.IndexOf("middle", StringComparison.Ordinal), 0); box.SelectedText = "new\n- "; Same("typed");
        box.Undo(); Same("undone");
        editor.ZoomTo(150); Same("zoomed");
        editor.Wheel(-120); Same("scrolled");
    }, "- top\n- [one](http://an.address/of/some/length/that/is/long/enough/to/wrap/for/sure/in/a/narrow/view) words\n- middle\n  - under\n- [two](http://an.address/of/some/length/that/is/long/enough/to/wrap/for/sure/in/a/narrow/view) words\n" + string.Concat(Enumerable.Repeat("- item\n  - under it\n", 30)), ".md");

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
    private const string Words = "# word\n\n- word **word** [x](http://word)\n  - word\n\n| word | c   |\n|------|-----|\n| 1    | 2   |\n";

    // F3 shows the text to be read; F2 edits it, Esc ends that and saves. Another file is read again.
    [TestMethod] public void A_text_is_read_until_it_is_edited() => OnItsThread((editor, path) =>
    {
        editor.Size = new Size(500, 307);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show();
        editor.Activate(false);
        Assert.IsTrue(editor.Edits); Assert.IsTrue(editor.Typing);
        editor.Input.Select(0, 0); editor.Input.SelectedText = "x";
        editor.EndEditing();
        Assert.IsFalse(editor.Edits); Assert.IsFalse(editor.Typing); Assert.IsTrue(editor.Input.ReadOnly); Assert.IsTrue(editor.Input.Focused);
        for (int i = 0; i < 250 && editor.Status != "Saved"; i++) Wait(Task.Delay(20));
        StringAssert.StartsWith(File.ReadAllText(path), "xa line");
        editor.Discard();      // its button is there while reading, too
        StringAssert.StartsWith(editor.Input.Text, "a line");
        Assert.IsTrue(editor.Input.ReadOnly);
        // read far down, then edited: the cursor is where the eyes are, and nothing moves
        editor.ScrollToEnd(true); int top = Top(editor);
        editor.BeginEdit(); Wait(Task.Delay(30));
        Assert.AreEqual(top, Top(editor));
        Assert.IsGreaterThan(1000, editor.Input.SelectionStart);
        Wait(editor.Save());
        Wait(editor.Open(path)); Assert.IsTrue(editor.Edits, "read again it goes on");
        Wait(editor.Finish());
        Wait(editor.Open(path)); Assert.IsFalse(editor.Edits, "shown anew");
    }, string.Concat(Enumerable.Repeat("a line\n", 300)));

    [TestMethod] public void A_file_that_cannot_be_edited_is_shown_read_only_with_the_reason() => OnItsThread((editor, _) =>
    {
        Assert.IsTrue(editor.Input.ReadOnly);
        Assert.IsFalse(editor.CanEdit); Assert.IsFalse(editor.Edits);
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
            editor.EndEditing(); Wait(Task.Delay(100));
            Assert.AreEqual(0, editor.Misspelt.Count, "a text only read");
            editor.BeginEdit();
            editor.Input.Select(1, 0); Wait(Task.Delay(30));
            test(editor, path);
        }
        finally { TextEditor.Spelling = was; TextEditor.CheckSpelling = true; }
    }, content, ext);

    private static string Wrong(TextEditor editor) => string.Join(" ", editor.Misspelt.Select(m => editor.Input.Text[m.Start..m.End]));

    // The answers come from the background: waited for, however busy the PC is.
    private static void Expect(TextEditor editor, string wrong)
    {
        for (int i = 0; i < 1000 && Wrong(editor) != wrong; i++) Wait(Task.Delay(5));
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
