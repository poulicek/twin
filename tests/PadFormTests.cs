using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Twin.Tests.UiThread;

namespace Twin.Tests;

// Twinpad's window: a new text, a file, the way back into Twin.
[TestClass, DoNotParallelize]
public class PadFormTests
{
    private static void InPad(string? content, Action<PadForm, string, List<string[]>> test) => Run(() =>
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var (start, among, started) = (TwinWindows.Start, TwinWindows.Among, new List<string[]>());
        try
        {
            (TwinWindows.Start, TwinWindows.Among) = (started.Add, "tests" + Environment.ProcessId);
            var file = Path.Combine(dir, "Plan.md");
            if (content != null) File.WriteAllText(file, content);
            using var pad = new PadForm(content == null ? null : file, new Settings { KeepFile = true }) { ShowInTaskbar = false, Opacity = 0 };
            pad.Show();
            Until(() => pad.Editor.Edits && !pad.Editor.Status.StartsWith("Opening"), "it is edited at once");
            test(pad, dir, started);
            pad.AskSave = () => false;
            if (!pad.IsDisposed) pad.Close();
            Settle();
        }
        finally { (TwinWindows.Start, TwinWindows.Among) = (start, among); Directory.Delete(dir, true); }
    });

    private static void Type(PadForm pad, string text) { pad.Editor.Input.SelectedText = text; Settle(); }

    [TestMethod] public void A_new_text_has_no_file_until_it_is_saved_and_goes_on_in_it() => InPad(null, (pad, dir, started) =>
    {
        StringAssert.EndsWith(pad.Text, "New text - Twinpad");
        Type(pad, "# Ideas\none");
        Wait(pad.Editor.Save());
        Assert.IsTrue(pad.Editor.HasUnsaved);
        Wait(pad.PopIn());
        Assert.AreEqual(0, started.Count, "nothing to pop in yet");
        string? offered = null;
        pad.AskWhere = name => { offered = name; return Path.Combine(dir, name); };
        Assert.IsTrue(pad.Editor.TakesKey(Keys.Control | Keys.S));
        var file = Path.Combine(dir, "Ideas.md");
        Until(() => pad.Editor.FilePath == file && !pad.Editor.Input.ReadOnly, "saved");
        Assert.AreEqual("Ideas.md", offered);
        StringAssert.EndsWith(pad.Text, "Ideas.md - Twinpad");
        Assert.AreEqual("# Ideas\r\none", File.ReadAllText(file));
        pad.Editor.Input.Select(pad.Editor.Input.TextLength, 0);
        Type(pad, " two");
        Wait(pad.Editor.Save());
        Assert.AreEqual("# Ideas\r\none two", File.ReadAllText(file));
    });

    [TestMethod] public void A_file_read_ahead_is_there_and_edited_at_once() => InPad(null, (pad, dir, _) =>
    {
        var file = Path.Combine(dir, "Ahead.md");
        File.WriteAllText(file, "# One\ntwo");
        var opening = pad.Open(file, Task.FromResult(TextEditor.ContentsOf(file)));
        Assert.IsTrue(opening.IsCompleted, "nothing to wait for");
        Assert.AreEqual("# One\ntwo", pad.Editor.AllText);
        Assert.IsTrue(pad.Editor.Edits && !pad.Editor.Input.ReadOnly);
        StringAssert.EndsWith(pad.Text, "Ahead.md - Twinpad");
    });

    [TestMethod] public void Popped_in_a_file_is_saved_and_handed_to_Twin_and_the_window_closes() => InPad("one", (pad, dir, started) =>
    {
        Type(pad, "two ");
        Wait(pad.PopIn());
        Settle();
        var file = Path.Combine(dir, "Plan.md");
        CollectionAssert.AreEqual(new[] { "--preview", file }, started.Single());
        Assert.AreEqual("two one", File.ReadAllText(file));
        Assert.IsTrue(pad.IsDisposed);
    });

    [TestMethod] public void The_foot_says_what_goes_on_with_the_text_which_is_always_edited() => InPad("one\ntwo\n", (pad, _, _) =>
    {
        Assert.AreEqual("2 lines  ·  6 characters", pad.Editor.StatusLine);
        Type(pad, "x");
        Assert.AreEqual("Not saved yet  ·  2 lines  ·  7 characters", pad.Editor.StatusLine);
        Wait(pad.Editor.Save());
        Assert.AreEqual("Saved  ·  2 lines  ·  7 characters", pad.Editor.StatusLine);
        Assert.IsTrue(pad.Editor.CanDiscard);
        pad.Editor.Discard(); Settle();
        Assert.IsTrue(pad.Editor.Edits && !pad.Editor.CanDiscard);
        Assert.AreEqual("one\ntwo\n", pad.Editor.AllText);
        foreach (var key in new[] { Keys.F2, Keys.Escape, Keys.Control | Keys.F2 }) { pad.Editor.TakesKey(key); Settle(); Assert.IsTrue(pad.Editor.Edits && !pad.Editor.Input.ReadOnly, key.ToString()); }
    });

    [TestMethod] public void Changes_are_marked_only_once_a_new_text_is_opened_again() => InPad(null, (pad, dir, _) =>
    {
        var file = Path.Combine(dir, "new.md");
        pad.AskWhere = _ => file;
        Type(pad, "one"); Assert.IsTrue(GetResult(pad.SaveAs()));
        Type(pad, " two"); Wait(pad.Editor.Save());
        Assert.AreEqual((0, false), (pad.Editor.ChangeMarks().Count, pad.Editor.CanDiscard), "made here");
        Wait(pad.Open(Path.Combine(dir, "none.md"))); Wait(pad.Open(file));
        Type(pad, "x");
        Assert.AreEqual((1, true), (pad.Editor.ChangeMarks().Count, pad.Editor.CanDiscard), "opened again");
        Wait(pad.Editor.Save());
    });

    [TestMethod] public void The_day_it_was_made_can_be_changed_also_before_there_is_a_file()
    {
        var day = new DateTime(2020, 2, 3);
        InPad("one", (pad, dir, _) =>
        {
            var file = Path.Combine(dir, "Plan.md");
            var was = File.GetCreationTime(file);
            Type(pad, "two ");
            Wait(pad.SetDay(day));
            Assert.AreEqual(day + was.TimeOfDay, File.GetCreationTime(file));
            Assert.AreEqual(day, pad.DayShown!.Value.Date);
            Type(pad, "x"); Wait(pad.Editor.Save());
            Assert.AreEqual("two xone", File.ReadAllText(file));
            Assert.AreEqual(day, File.GetCreationTime(file).Date, "saving keeps it");
        });
        InPad(null, (pad, dir, _) =>
        {
            Assert.AreEqual(DateTime.Today, pad.DayShown!.Value.Date);
            Wait(pad.SetDay(day));
            pad.AskWhere = _ => Path.Combine(dir, "n.txt");
            Type(pad, "x"); Assert.IsTrue(GetResult(pad.SaveAs()));
            Assert.AreEqual(day, File.GetCreationTime(Path.Combine(dir, "n.txt")).Date);
            Assert.AreEqual(day, pad.DayShown!.Value.Date);
        });
    }

    [TestMethod] public void Closing_asks_about_a_new_text_but_not_about_an_empty_one()
    {
        InPad(null, (pad, dir, _) =>
        {
            int asked = 0; bool? answer = null;
            pad.AskSave = () => { asked++; return answer; };
            Type(pad, "keep");
            pad.Close(); Settle();
            Assert.AreEqual((1, false), (asked, pad.IsDisposed), "cancelled: it stays");
            answer = true; pad.AskWhere = _ => Path.Combine(dir, "k.txt");
            pad.Close();
            Until(() => pad.IsDisposed, "saved and closed");
            Assert.AreEqual("keep", File.ReadAllText(Path.Combine(dir, "k.txt")));
        });
        InPad(null, (pad, _, _) => { pad.AskSave = () => throw new AssertFailedException("asked"); pad.Close(); Settle(); Assert.IsTrue(pad.IsDisposed); });
    }

    [TestMethod] public void Saved_as_another_file_the_first_one_stays_as_it_was_saved() => InPad("one", (pad, dir, _) =>
    {
        var other = Path.Combine(dir, "other.txt");
        File.WriteAllText(other, "to be written over");
        pad.AskWhere = _ => other;
        Assert.IsTrue(GetResult(pad.SaveAs()));
        Type(pad, "two ");
        Wait(pad.Editor.Save());
        Assert.AreEqual("two one", File.ReadAllText(other));
        Assert.AreEqual("one", File.ReadAllText(Path.Combine(dir, "Plan.md")));
    });

    [TestMethod] public void A_file_that_a_pad_has_is_not_opened_twice() => InPad("one", (pad, dir, started) =>
    {
        TwinWindows.OpenPad(Path.Combine(dir, "PLAN.md"));
        Assert.AreEqual(0, started.Count);
        TwinWindows.OpenPad(Path.Combine(dir, "other.md"));
        TwinWindows.OpenPad(null);
        CollectionAssert.AreEqual(new[] { "--pad", Path.Combine(dir, "other.md") }, started[0]);
        CollectionAssert.AreEqual(new[] { "--pad" }, started[1]);
        // an empty new text gives its place to a file only when no pad has that
        using var blank = new PadForm(null, new Settings { KeepFile = true }) { ShowInTaskbar = false, Opacity = 0 };
        blank.Show(); Settle();
        blank.OpenFile(Path.Combine(dir, "Plan.md"));
        Assert.IsTrue(blank.Editor.Untitled);
        File.WriteAllText(Path.Combine(dir, "other.md"), "two");
        blank.OpenFile(Path.Combine(dir, "other.md"));
        Until(() => blank.Editor.AllText == "two", "opened here");
        Assert.AreEqual(2, started.Count);
    });

    [TestMethod] public void The_name_is_a_title_that_renames_the_file_and_names_a_new_one() => InPad("one", (pad, dir, _) =>
    {
        var title = pad.Controls.OfType<TitleBox>().Single();
        Assert.AreEqual("Plan", title.Text);
        title.Input.Focus(); title.Input.SelectAll(); title.Input.SelectedText = "Ideas";
        Press(pad, Keys.Enter);
        Until(() => pad.Editor.FilePath == Path.Combine(dir, "Ideas.md"), "renamed");
        Assert.IsTrue(File.Exists(Path.Combine(dir, "Ideas.md")) && !File.Exists(Path.Combine(dir, "Plan.md")));
        using var blank = new PadForm(null, new Settings { KeepFile = true }) { ShowInTaskbar = false, Opacity = 0 };
        blank.Show(); Settle();
        blank.Controls.OfType<TitleBox>().Single().Text = "Notes";
        string? offered = null; blank.AskWhere = name => { offered = name; return null; };
        Wait(blank.SaveAs());
        Assert.AreEqual("Notes.txt", offered);
    });

    private static void Press(PadForm pad, Keys key) => typeof(PadForm).GetMethod("ProcessCmdKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(pad, [new Message(), key]);

    private static T GetResult<T>(Task<T> task) { Wait(task); return task.Result; }

    // Set TWIN_PAD_SHOT to a folder for pictures of it.
    [TestMethod] public void It_draws_in_dark_and_light() => InPad("# Plan\n\nSome **bold** words #idea\n\n- one\n  - two\n    - three\n- four\n\n| a | b |\n|---|---|\n| 1 | 2 |\n", (pad, _, _) =>
    {
        foreach (var mode in new[] { "dark", "light" })
        {
            Theme.SetMode(mode); Settle();
            using var picture = new Bitmap(pad.Width, pad.Height);
            pad.DrawToBitmap(picture, new(Point.Empty, pad.Size));
            Assert.AreEqual(Theme.P.Back.ToArgb(), picture.GetPixel(pad.Width / 2, pad.Height - 60).ToArgb(), mode);
            if (Environment.GetEnvironmentVariable("TWIN_PAD_SHOT") is { } to) picture.Save(Path.Combine(to, $"pad-{mode}.png"));
        }
        Theme.SetMode("auto");
    });

    // By the program itself or by another one (SetWindowPos): the window's style says it.
    [TestMethod] public void A_note_is_only_read_follows_the_pin_and_is_then_the_pad_as_it_was() => InPad("# Plan\n\none\n", (pad, dir, _) =>
    {
        var file = Path.Combine(dir, "Plan.md");
        pad.Editor.ZoomTo(120); Settle();
        var (bounds, client) = (pad.Bounds, pad.ClientSize);
        Type(pad, "x");
        try
        {
            SetWindowPos(pad.Handle, -1, 0, 0, 0, 0, 0x13); Settle();
            Assert.IsTrue(pad.IsNote && !pad.Editor.Edits && pad.Editor.Input.ReadOnly);
            Assert.IsTrue(pad.Width < bounds.Width && pad.Height < bounds.Height);
            Assert.AreEqual(pad.Top, pad.PointToScreen(Point.Empty).Y, "no title bar");
            Assert.AreEqual(PadNote.Zoom, pad.Editor.Zoom);
            Until(() => !pad.Editor.HasUnsaved, "saved");
            Assert.AreEqual("x# Plan\n\none\n", File.ReadAllText(file));
            Wait(pad.Open(file));
            Assert.IsFalse(pad.Editor.Edits, "read again it stays a note");
        }
        finally { SetWindowPos(pad.Handle, -2, 0, 0, 0, 0, 0x13); Settle(); }
        Assert.IsTrue(!pad.IsNote && pad.Editor.Edits && !pad.Editor.Input.ReadOnly && !Theme.Note);
        Assert.AreEqual((bounds, client, 120), (pad.Bounds, pad.ClientSize, pad.Editor.Zoom));
        pad.AsNote(true); Settle();
        Assert.IsTrue(pad.IsNote && !OnTop(pad), "the note itself is not on top");
        SetWindowPos(pad.Handle, -1, 0, 0, 0, 0, 0x13); Settle(); Assert.IsTrue(pad.IsNote && OnTop(pad));
        SetWindowPos(pad.Handle, -2, 0, 0, 0, 0, 0x13); Settle(); Assert.IsFalse(pad.IsNote, "unpinned");
        SetWindowPos(pad.Handle, -1, 0, 0, 0, 0, 0x13); Settle(); Assert.IsTrue(pad.IsNote);
        pad.AsNote(false); Settle(); Assert.IsTrue(!pad.IsNote && !OnTop(pad), "the pad is not left on top");
        pad.AsNote(true); Settle();
        pad.Editor.TakesKey(Keys.F2); Settle();
        Assert.IsTrue(!pad.IsNote && pad.Editor.Edits, "asked to edit it, it is the pad again");
        pad.AsNote(true); Settle();
        Click(pad, new(pad.ClientSize.Width - 18 * pad.DeviceDpi / 96, 16 * pad.DeviceDpi / 96));
        Assert.IsFalse(pad.IsNote, "its button");
    });

    [TestMethod] public void A_note_keeps_what_can_be_undone_and_discarded() => InPad("one\n", (pad, _, _) =>
    {
        Type(pad, "x");
        pad.AsNote(true); Settle();
        try
        {
            Assert.IsFalse(pad.Editor.CanDiscard);
            var size = pad.Size;
            pad.Height += 100;
            pad.AsNote(false); Settle(); pad.AsNote(true); Settle();
            Assert.AreEqual(size, pad.Size, "a resize is not remembered");
        }
        finally { pad.AsNote(false); Settle(); }
        Assert.IsTrue(pad.Editor.CanDiscard);
        pad.Editor.TakesKey(Keys.Control | Keys.Z); Settle();
        Assert.AreEqual("one\n", pad.Editor.AllText);
        Wait(pad.Editor.Save());
    });

    [TestMethod] public void In_a_note_a_click_completes_a_task_and_filters_by_no_tag() => InPad("- 🔳 milk #shop\n- bread\n", (pad, dir, _) =>
    {
        int asked = 0;
        pad.Editor.AskComplete = _ => { asked++; return true; };
        pad.AsNote(true); Settle();
        try
        {
            var box = pad.Editor.Input;
            var words = box.GetPositionFromCharIndex(box.Text.IndexOf("milk", StringComparison.Ordinal));
            var tag = box.GetPositionFromCharIndex(box.Text.IndexOf("shop", StringComparison.Ordinal) + 1);
            Click(box, new(tag.X, tag.Y + 6));
            Assert.AreEqual(0, pad.Editor.FilterTags.Count);
            for (int x = 2; x < words.X; x += 4) Click(box, new(x, words.Y + 6));
            Assert.AreEqual((1, "- ✅ milk #shop\n- bread\n"), (asked, pad.Editor.AllText));
            Assert.IsTrue(pad.IsNote && box.ReadOnly);
            Until(() => !pad.Editor.HasUnsaved, "saved");
            Assert.AreEqual("- ✅ milk #shop\n- bread\n", File.ReadAllText(Path.Combine(dir, "Plan.md")));
        }
        finally { pad.AsNote(false); Settle(); }
        Assert.IsTrue(pad.Editor.CanDiscard);
        pad.Editor.TakesKey(Keys.Control | Keys.Z); Settle();
        Assert.AreEqual("- 🔳 milk #shop\n- bread\n", pad.Editor.AllText, "undone in the pad");
        Wait(pad.Editor.Save());
    });

    [TestMethod] public void The_note_draws_in_dark_and_light() => InPad("# Plan\n\nSome **bold** words #idea and a [link](https://example.com)\n\n- one\n  - two\n- four\n\n| a | b |\n|---|---|\n| 1 | 2 |\n\n`code`\n", (pad, _, _) =>
    {
        pad.AsNote(true); Settle();
        try
        {
            foreach (var mode in new[] { "dark", "light" })
            {
                Theme.SetMode(mode); Settle();
                using var picture = new Bitmap(pad.Width, pad.Height);
                pad.DrawToBitmap(picture, new(Point.Empty, pad.Size));
                using (var header = new Bitmap(pad.ClientSize.Width, pad.ClientSize.Height))      // (Windows prints a title bar over it)
                {
                    using (var g = Graphics.FromImage(header)) pad.DrawNote(g);
                    Assert.AreEqual(PadNote.Strip(Theme.Dark).ToArgb(), header.GetPixel(pad.ClientSize.Width / 2, (PadNote.Head - 2) * pad.DeviceDpi / 96).ToArgb(), mode);
                    Assert.AreEqual(PadNote.Band.ToArgb(), header.GetPixel(pad.ClientSize.Width / 2, 0).ToArgb(), mode);
                    if (Environment.GetEnvironmentVariable("TWIN_PAD_SHOT") is { } folder) header.Save(Path.Combine(folder, $"header-{mode}.png"));
                }
                if (Environment.GetEnvironmentVariable("TWIN_PAD_SHOT") is { } to) picture.Save(Path.Combine(to, $"note-{mode}.png"));
                Assert.AreEqual(Theme.P.Back.ToArgb(), picture.GetPixel(pad.Width / 2, pad.Height - 20).ToArgb(), mode);
            }
        }
        finally { Theme.SetMode("auto"); pad.AsNote(false); Settle(); }
    });

    private static bool OnTop(PadForm pad) => (GetWindowLongW(pad.Handle, -20) & 0x8) != 0;
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetWindowLongW(nint h, int index);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint flags);
}
