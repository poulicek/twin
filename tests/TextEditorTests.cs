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

    // What differs from the text as it was opened is marked beside it, saved or not, until it is as it was again.
    [TestMethod] public void Changed_lines_are_marked_until_they_are_as_they_were() => OnItsThread((editor, _) =>
    {
        editor.Size = new(400, 300);
        var box = editor.Input;
        int Top(string word) => box.Top + box.GetPositionFromCharIndex(box.Text.IndexOf(word, StringComparison.Ordinal)).Y;
        Assert.AreEqual(0, editor.ChangeMarks().Count);
        box.Select(box.Text.IndexOf("two", StringComparison.Ordinal), 0); box.SelectedText = "new ";
        void Marked(string when)
        {
            var (at, missing) = editor.ChangeMarks().Single();
            Assert.IsFalse(missing, when);
            Assert.AreEqual(Top("new two"), at.Top, 3, when); Assert.AreEqual(Top("three"), at.Bottom, 3, when);
            Assert.IsTrue(at.Right <= box.Left, "beside the text");
        }
        Marked("typed");
        Wait(editor.Save()); Marked("saved");
        box.Undo();
        Assert.AreEqual(0, editor.ChangeMarks().Count, "undone");
        box.Select(box.Text.IndexOf("two", StringComparison.Ordinal), 4); box.SelectedText = "";
        var gone = editor.ChangeMarks().Single();
        Assert.IsTrue(gone.Missing); Assert.IsTrue(Math.Abs(gone.At.Top - Top("three")) <= 2);
        editor.Discard();
        Assert.AreEqual(0, editor.ChangeMarks().Count, "discarded");
        box.SelectedText = "x";
        editor.EndEditing();
        Assert.AreEqual(0, editor.ChangeMarks().Count, "accepted when the editing ends");
    }, "one\r\ntwo\r\nthree\r\n");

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
            editor.Size = new(400, 300);
            editor.Input.Select(editor.Input.TextLength, 0); editor.Input.SelectedText = "z";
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
            Assert.AreEqual(1, editor.ChangeMarks().Count, "only what the formatting changed: the file made starts from the text as it was");
            TextEditor.AskConvert = (_, _, _) => throw new InvalidOperationException("asked again");
            Wait(editor.Format(MdCmd.Italic));
            Wait(editor.Save());
            Assert.AreEqual(Table + "z", File.ReadAllText(path));
            Assert.AreEqual("***word***" + Table[4..] + "z", File.ReadAllText(md));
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

    private static Color Back(TextEditor e, int at) { e.Input.Select(at, 1); return e.Input.SelectionBackColor; }

    private static int Top(TextEditor e) => e.Input.GetPositionFromCharIndex(0).Y;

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

    // Only a box in a window has the keys: this one is transparent and leaves the active window alone.
    private sealed class Unseen : Form
    {
        public Unseen() { ShowInTaskbar = false; FormBorderStyle = FormBorderStyle.None; Opacity = 0; }
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x20 /* WS_EX_NOACTIVATE | WS_EX_TRANSPARENT */; return p; } }
    }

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

    // As in the file list: the digits of the text's own font are of different widths.
    [TestMethod]
    [DataRow(".txt")] [DataRow(".md")]
    public void Digits_are_of_one_width(string ext) => OnItsThread((editor, _) =>
    {
        var box = editor.Input;
        string Face(string of) { box.Select(box.Text.IndexOf(of, StringComparison.Ordinal), 1); return box.SelectionFont!.Name; }
        Assert.AreEqual(NameText.Tabular, Face("1"));
        Assert.AreEqual(Ui.Text, Face("a"));
        box.Select(box.TextLength, 0); box.SelectedText = "7"; box.SelectedText = "z";
        Assert.AreEqual(NameText.Tabular, Face("7"));
        Assert.AreEqual(Ui.Text, Face("z"));
    }, "a 111", ext);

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

    private static bool Shown(Control field) => field.Bottom <= field.Parent!.Height;      // (the bar has room for it)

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
        Assert.IsFalse(editor.CanDiscard, "accepted");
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

    // Ending the edit takes the lines away, whatever ends it: with a selection, and with the button held (the host's header button).
    [TestMethod] [DataRow(false, false, "F2")] [DataRow(true, false, "F2")] [DataRow(true, false, "Escape")] [DataRow(false, true, "button")] [DataRow(true, true, "button")] [DataRow(true, false, "switch")]
    public void Lines_go_the_moment_the_editing_ends(bool selected, bool held, string by) => Spelled((editor, _) =>
    {
        Expect(editor, "wrod slvo");
        int wrod = editor.Input.Text.IndexOf("wrod", StringComparison.Ordinal);
        if (selected) editor.Input.Select(0, 3);
        var keys = new byte[256];
        if (held) keys[1] = 0x80;
        SetKeyboardState(keys);
        try
        {
            if (by == "switch") TextEditor.CheckSpelling = false;
            else if (by == "button") editor.EndEditing();
            else Press(editor, by == "F2" ? Keys.F2 : Keys.Escape);
            Assert.AreEqual("", Wrong(editor));
            if (selected) Assert.AreEqual("one", editor.Input.SelectedText);
            Assert.AreEqual(0, LineUnder(editor, wrod));
        }
        finally { SetKeyboardState(new byte[256]); }
    }, "one wrod dobré slvo", ".md");

    // What is selected while the text is read stays selected when it is edited, with the bar over it, however the editing begins.
    [TestMethod] [DataRow("F2")] [DataRow("button")] [DataRow("Edit key")] [DataRow("Ctrl+H")] [DataRow("Ctrl+F2")]
    public void A_selection_stays_and_gets_its_bar_when_the_editing_begins(string by) => OnItsThread((editor, _) =>
    {
        editor.Size = new Size(500, 300);
        using var window = new Unseen { ClientSize = new Size(900, 300) };
        using var elsewhere = new TextBox { Left = 600 };
        window.Controls.Add(editor); window.Controls.Add(elsewhere); window.Show();
        editor.EndEditing(); Wait(Task.Delay(50));
        var box = editor.Input;
        box.Focus(); box.Select(box.Text.IndexOf("two", StringComparison.Ordinal), 3);
        bool Bar() => editor.Controls.Cast<Control>().Any(c => c.GetType().Name == "FormatBar" && c.Visible);
        Assert.IsFalse(Bar(), "none while read");
        var keys = new byte[256];
        try
        {
            switch (by)
            {
                case "F2": Press(editor, Keys.F2); break;
                case "button": elsewhere.Focus(); keys[1] = 0x80; SetKeyboardState(keys); editor.BeginEdit(); break;      // (the host has the focus and the button is held)
                case "Edit key": elsewhere.Focus(); editor.BeginEdit(toEnd: true); break;
                case "Ctrl+H": Press(editor, Keys.Control | Keys.H); Assert.AreEqual("two", box.SelectedText); Press(editor, Keys.Escape); break;
                case "Ctrl+F2": editor.BeginEdit(); break;
            }
            Wait(Task.Delay(50));
            Assert.IsTrue(editor.Edits);
            Assert.AreEqual("two", box.SelectedText);
            Assert.IsTrue(Bar(), "the bar over it");
            if (by != "Ctrl+F2") return;
            // the host enlarges the view: the bar stays with the selection
            var bar = editor.Controls.Cast<Control>().Single(c => c.GetType().Name == "FormatBar");
            editor.Width = 130; Wait(Task.Delay(50));
            Assert.IsLessThanOrEqualTo(editor.Width, bar.Left + Math.Min(bar.Width, editor.Width - 4));
        }
        finally { SetKeyboardState(new byte[256]); }
    }, "one two three\n", ".md");

    [TestMethod] public void The_Edit_key_without_a_selection_goes_to_the_end() => OnItsThread((editor, _) =>
    {
        editor.EndEditing();
        editor.BeginEdit(toEnd: true);
        Assert.AreEqual(editor.Input.TextLength, editor.Input.SelectionStart);
    }, "one two three\n", ".md");
}
