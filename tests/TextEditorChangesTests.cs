using System.Runtime.InteropServices;
using Twin;

namespace Twin.Tests;

// The marks of changed lines as the window really shows them (a picture drawn anew would have them even where the window was not painted).
public partial class TextEditorTests
{
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int fx, int fy, int how);

    private static Bitmap InTheWindow(Control c)
    {
        var picture = new Bitmap(c.Width, c.Height);
        using var g = Graphics.FromImage(picture);
        IntPtr to = g.GetHdc(), from = GetDC(c.Handle);
        BitBlt(to, 0, 0, c.Width, c.Height, from, 0, 0, 0xCC0020 /* SRCCOPY */);
        ReleaseDC(c.Handle, from); g.ReleaseHdc(to);
        return picture;
    }

    private static readonly string Long = "one\n\ntwo\n\n" + string.Join("\n", Enumerable.Range(0, 100).Select(i => "line " + i)) + "\n";

    private static void Put(RichTextBox box, string before, string text) { box.Select(box.Text.IndexOf(before, StringComparison.Ordinal), 0); box.SelectedText = text; Wait(Task.Delay(50)); }

    [TestMethod] public void A_typed_change_is_seen_in_the_window_at_once() => InWindow((editor, box) =>
    {
        editor.BeginEdit(); Wait(Task.Delay(50));
        void Seen(string when)
        {
            using var picture = InTheWindow(editor);
            var bar = editor.ChangeMarks()[0].At;
            Assert.AreEqual(Theme.P.Accent.ToArgb(), picture.GetPixel(bar.Left + 1, bar.Top + 3).ToArgb(), when);
        }
        Put(box, "two", "x"); Seen("typed");
        Wait(editor.Save()); Wait(Task.Delay(50)); Seen("saved");
        editor.EndEditing(); Wait(Task.Delay(50)); Seen("read");
        for (int i = 0; i < 2; i++) { editor.Wheel(-1200); Wait(Task.Delay(50)); editor.Wheel(1200); Wait(Task.Delay(50)); }
        Seen("scrolled away and back");
        editor.BeginEdit(); box.Undo(); Wait(Task.Delay(50));
        using var last = InTheWindow(editor);
        for (int y = 0; y < last.Height; y++) Assert.AreNotEqual(Theme.P.Accent.ToArgb(), last.GetPixel(1, y).ToArgb(), "undone");
    }, Long);

    [TestMethod] public void Changes_are_marked_behind_the_thumb_wherever_the_text_is_scrolled() => InWindow((editor, box) =>
    {
        editor.BeginEdit(); Wait(Task.Delay(50));
        Assert.AreEqual(0, editor.ChangeOverview().Count);
        Put(box, "two", "x"); Put(box, "line 99", "x");
        box.Select(box.Text.IndexOf("line 50\n", StringComparison.Ordinal), 8); box.SelectedText = ""; Wait(Task.Delay(50));
        var marks = editor.ChangeOverview();
        CollectionAssert.AreEqual(new[] { false, true, false }, marks.Select(m => m.Missing).ToArray());
        double Part(int i) => (double)marks[i].At.Top / editor.Height;
        Assert.AreEqual(0.03, Part(0), 0.03); Assert.AreEqual(0.52, Part(1), 0.03); Assert.AreEqual(0.97, Part(2), 0.03);
        Assert.IsTrue(marks.All(m => m.At.Left >= box.Left + 480 - 12 - 8 && m.At.Bottom <= editor.Height));
        foreach (int wheel in new[] { 0, -1200, -12000, 12000 })
        {
            editor.Wheel(wheel); Wait(Task.Delay(50));
            CollectionAssert.AreEqual(marks, editor.ChangeOverview(), "scrolling moves none");
            using var picture = InTheWindow(editor);
            foreach (var (at, missing) in marks)
                Assert.AreEqual((editor.Thumb().Contains(at) ? Theme.P.Thumb : missing ? Theme.P.Danger : Theme.P.Accent).ToArgb(), picture.GetPixel(at.Left + 1, at.Top + 1).ToArgb(), $"{wheel} {at}");
            Assert.IsFalse(editor.Thumb().IsEmpty);
            var t = editor.Thumb(); Assert.AreEqual(Theme.P.Thumb.ToArgb(), picture.GetPixel(t.Left + t.Width / 2, t.Top + t.Height / 2).ToArgb(), "the thumb is where it says");
        }
        editor.Discard(); Wait(Task.Delay(50));
        Assert.AreEqual(0, editor.ChangeOverview().Count);
    }, Long);

    // Nothing on the way is seen: until it is done the window shows what it did.
    [TestMethod] public void Discarding_shows_no_selection() => InWindow((editor, box) =>
    {
        editor.BeginEdit(); Put(box, "two", "x"); Wait(Task.Delay(100));
        using var before = InTheWindow(box);
        int looked = 0, other = 0;
        void Look(object? sender, EventArgs e)
        {
            looked++;
            using var now = InTheWindow(box);
            for (int y = 5; y < now.Height; y += 5) for (int x = 60; x < 300; x += 10) if (now.GetPixel(x, y) != before.GetPixel(x, y)) other++;
            for (int y = 5; y < now.Height; y += 5) for (int x = 1; x < 40; x += 3) if (now.GetPixel(x, y) != before.GetPixel(x, y)) other++;
        }
        box.SelectionChanged += Look; box.TextChanged += Look;
        editor.Discard();
        box.SelectionChanged -= Look; box.TextChanged -= Look;
        Assert.IsTrue(looked > 0); Assert.AreEqual(0, other);
        Assert.AreEqual(0, box.SelectionLength); Assert.IsFalse(editor.Changed);
    }, Long);

    [TestMethod] public void Undoing_and_redoing_a_level_selects_nothing_and_keeps_the_cursor() => InWindow((editor, box) =>
    {
        editor.BeginEdit();
        const string text = "- a\n- bbb\n  - c\n  - d\n- e\nend";
        box.Select(box.Text.IndexOf("bbb") + 1, 0); Wait(Task.Delay(50));
        void Is(string expected, string when)
        {
            Assert.AreEqual(expected, box.Text, when); Assert.AreEqual(0, box.SelectionLength, when);
            Assert.AreEqual(expected.IndexOf("bbb") + 1, box.SelectionStart, when);
        }
        var deeper = text.Replace("- bbb\n  - c\n  - d", "  - bbb\n    - c\n    - d");
        Key(editor, box, Keys.Tab); Is(deeper, "a level down");
        int top = At(box, "a").Y;
        for (int i = 0; i < 2; i++)
        {
            Key(editor, box, Keys.Control | Keys.Z); Is(text, "undone");
            Key(editor, box, Keys.Control | Keys.Y); Is(deeper, "redone");
        }
        Assert.AreEqual(top, At(box, "a").Y, "nothing scrolled");
        Key(editor, box, Keys.Control | Keys.Z); Assert.IsFalse(editor.Changed);
        Key(editor, box, Keys.Control | Keys.Z); Is(text, "nothing more to undo");
    }, "- a\n- bbb\n  - c\n  - d\n- e\nend");

    // The change that is undone is brought in sight, with the cursor.
    [TestMethod] public void Undoing_out_of_sight_goes_there() => InWindow((editor, box) =>
    {
        editor.BeginEdit(); Put(box, "line 90", "x");
        box.Select(0, 0); editor.Wheel(120000); Wait(Task.Delay(50));
        Key(editor, box, Keys.Control | Keys.Z);
        Assert.AreEqual(Long, box.Text); Assert.AreEqual(0, box.SelectionLength);
        Assert.AreEqual(Long.IndexOf("line 90"), box.SelectionStart);
        Assert.IsTrue(At(box, "line 90").Y is >= 0 and < 380);
    }, Long);

    [TestMethod] public void A_click_on_a_mark_of_the_scroll_bar_goes_to_the_change() => InWindow((editor, box) =>
    {
        editor.BeginEdit(); Put(box, "line 50", "x"); Put(box, "line 90", "x"); Put(box, "two", "x"); editor.Wheel(120000); Wait(Task.Delay(50));
        int cursor = box.SelectionStart;
        void Press(int y) { nint at = y << 16 | editor.Width - 4; SendMessageW(editor.Handle, 0x200, 0, at); SendMessageW(editor.Handle, 0x201, 1, at); SendMessageW(editor.Handle, 0x202, 0, at); Wait(Task.Delay(30)); }
        var marks = editor.ChangeOverview();
        Assert.AreEqual(3, marks.Count);
        foreach (var (mark, word) in new[] { (marks[1], "xline 50"), (marks[2], "xline 90"), (marks[1], "xline 50"), (marks[0], "xtwo") })
        {
            Assert.IsFalse(At(box, word).Y is >= 0 and < 380, word + " is out of sight");
            Press(mark.At.Top + 2);
            Assert.IsTrue(At(box, word).Y is >= 0 and < 380, word);
        }
        Assert.AreEqual(cursor, box.SelectionStart); Assert.AreEqual(0, box.SelectionLength);
        int before = At(box, "one").Y;
        Press((marks[1].At.Bottom + marks[2].At.Top) / 2);
        Assert.IsTrue(before - At(box, "one").Y is > 300 and < 400, "beside a mark: a page, as before");
    }, Long);

    // One long change is a rectangle where it begins; more changes than the bar has rows fill the part they are in.
    [TestMethod] public void Very_many_changes_are_marked_all_over_where_they_are() => InWindow((editor, box) =>
    {
        editor.BeginEdit();
        box.SelectAll(); box.SelectedText = string.Join("\n", Enumerable.Range(0, 3000).Select(i => i < 1000 || i >= 2000 && i % 2 == 0 ? $"line {i}x" : $"line {i}")); Wait(Task.Delay(50));
        var marks = editor.ChangeOverview();
        Assert.IsTrue(marks[0].At.Height < 10); Assert.IsTrue(marks[0].At.Top < 10);
        Assert.IsTrue(marks.Skip(1).All(m => m.At.Top > editor.Height * 0.65)); Assert.IsTrue(marks.Skip(1).Sum(m => m.At.Height) > editor.Height * 0.3);
    }, string.Join("\n", Enumerable.Range(0, 3000).Select(i => $"line {i}")));

    [TestMethod] public void A_text_that_is_seen_whole_has_no_marks_beside_the_thumb() => InWindow((editor, box) =>
    {
        editor.BeginEdit(); Put(box, "two", "x");
        Assert.AreEqual(1, editor.ChangeMarks().Count); Assert.AreEqual(0, editor.ChangeOverview().Count);
    }, "one\ntwo\n");
}
