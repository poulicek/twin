using Twin;
using static Twin.Tests.UiThread;

namespace Twin.Tests;

// Emoji in the text view. The harness is in TextEditorTests.cs.
public partial class TextEditorTests
{
    [TestMethod] public void Emoji_grow_with_the_text() => OnItsThread((editor, _) =>
    {
        editor.Size = new(900, 300);
        int Wide(string emoji) { int at = editor.Input.Text.IndexOf(emoji, StringComparison.Ordinal); return editor.Input.GetPositionFromCharIndex(at + emoji.Length).X - editor.Input.GetPositionFromCharIndex(at).X; }
        var (one, two) = (Wide("✅"), Wide("😀"));
        editor.ZoomTo(200);
        Assert.AreEqual(2.0 * one, Wide("✅"), 3); Assert.AreEqual(2.0 * two, Wide("😀"), 3);
    }, "a ✅ b 😀 c");

    // Ctrl+1 … 9 set an item's emoji; where its words begin the bullet is a button for them, and only there.
    [TestMethod] public void Emoji_for_an_item_by_key_and_button() => InWindow((editor, box) =>
    {
        Control? Button() => editor.Controls.Cast<Control>().FirstOrDefault(c => c.GetType().Name == "EmojiButton" && c.Visible);
        box.Select(box.Text.IndexOf("one", StringComparison.Ordinal), 0); Settle();
        Assert.IsNull(Button(), "an item with words keeps its mark");
        int Empty() => box.Text.IndexOf('\n', box.Text.IndexOf("one", StringComparison.Ordinal) + 4) is var end ? end : 0;
        box.Select(Empty(), 0); Settle();
        var shown = Button();
        Assert.IsNotNull(shown, "at the start of an empty item");
        var words = box.GetPositionFromCharIndex(box.SelectionStart);
        Assert.IsTrue(shown.Right <= box.Left + words.X && shown.Top < box.Top + words.Y + 10 && shown.Bottom > box.Top + words.Y + 10, $"on the bullet: {shown.Bounds} {words}");
        Press(editor, Keys.Control | Keys.D2);
        Assert.AreEqual("- one\n- ✅ \nplain", box.Text);
        Assert.IsNotNull(Button(), "behind the emoji");
        Press(editor, Keys.Control | Keys.D2);
        Assert.AreEqual("- one\n- \nplain", box.Text);
        box.Select(box.TextLength, 0); Settle();
        Assert.IsNull(Button(), "not in other lines");
        Press(editor, Keys.Control | Keys.Alt | Keys.D2);
        Assert.AreEqual("- one\n- \n## plain", box.Text);
    }, "- one\n- \nplain", new(500, 307));

    [TestMethod] public void Ctrl_Down_on_an_empty_item_opens_the_menu() => InWindow((editor, box) =>
    {
        int opened = 0;
        using var close = new System.Windows.Forms.Timer { Interval = 100 };
        close.Tick += (_, _) => { if (EndMenu()) opened++; };
        box.Select(box.TextLength, 0); Settle();
        close.Start();
        Press(editor, Keys.Control | Keys.Down);
        close.Stop();
        Assert.IsTrue(opened > 0);
        box.Select(box.Text.IndexOf("one", StringComparison.Ordinal), 0); Settle();
        Press(editor, Keys.Control | Keys.Down);
        Assert.AreEqual(box.TextLength, box.SelectionStart, "an item with words: on to the next one");
    }, "- one\n- ");

    [TestMethod] public void Ctrl_Down_goes_behind_the_next_items_bullet() => InWindow((editor, box) =>
    {
        box.Select(box.Text.IndexOf("one", StringComparison.Ordinal), 0); Settle();
        Press(editor, Keys.Control | Keys.Down);
        Assert.AreEqual(box.Text.IndexOf("x", StringComparison.Ordinal), box.SelectionStart, "behind the emoji");
    }, "- one\n- ✅ x");

    [TestMethod] public void The_text_stays_when_the_box_is_made_anew_for_another_scale() => InWindow((editor, box) =>
    {
        int at = box.Text.IndexOf("two", StringComparison.Ordinal);
        box.Select(at, 0); Settle();
        var handle = box.Handle;
        editor.Rescale(); Settle();
        Assert.AreNotEqual(handle, box.Handle);
        Assert.AreEqual("- **one**\n- two", box.Text);
        Assert.AreEqual(at, box.SelectionStart);
        box.Select(box.Text.IndexOf("one", StringComparison.Ordinal), 1);
        Assert.IsTrue(box.SelectionFont!.Bold, "styled again");
        Assert.IsFalse(editor.Changed);
    }, "- **one**\n- two");

    // By the cursor alone an item with words has no button; a click on its mark brings it, and it goes with the cursor.
    [TestMethod] public void A_click_on_the_mark_shows_the_button_until_the_cursor_moves() => InWindow((editor, box) =>
    {
        Control? Button() => editor.Controls.Cast<Control>().FirstOrDefault(c => c.GetType().Name == "EmojiButton" && c.Visible);
        box.Select(box.Text.IndexOf("one", StringComparison.Ordinal), 0); Settle();
        Assert.IsNull(Button());
        bool seen = false;
        // (the menu has its own message loop: looked at and closed from there)
        using var close = new System.Windows.Forms.Timer { Interval = 100 };
        close.Tick += (_, _) => { seen |= Button() != null; EndMenu(); };
        close.Start();
        Click(box, "one", 13);
        close.Stop();
        Assert.IsTrue(seen, "there with the menu");
        Assert.IsNotNull(Button(), "and after it");
        box.Select(box.Text.IndexOf("two", StringComparison.Ordinal), 0); Settle();
        Assert.IsNull(Button(), "the cursor moved away");
        box.Select(box.Text.IndexOf("one", StringComparison.Ordinal), 0); Settle();
        Assert.IsNull(Button(), "and back: not by itself");
    }, "- one\n- two");

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool EndMenu();

    // Emoji are in colour, on the colour they stand on, and the text and its undo history know nothing of it.
    [TestMethod] public void Emoji_are_shown_in_colour() => OnItsThread((editor, path) =>
    {
        var box = editor.Input;
        editor.Size = new Size(500, 307);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show(); Settle();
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
    [TestMethod] public void An_emoji_stands_in_place_of_the_bullet() => InWindow((editor, box) =>
    {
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
    }, "- plain\n- ✅ check " + string.Concat(Enumerable.Repeat("many words ", 12)) + "\n- ❤️ heart\n- **🟡 bold** x\n- 👍🏽 thumb\n- 👨‍👩‍👧 family\n- **👍🏽 strong**\n  further\n  - under\n  - ⏳ deep", new(300, 407), focus: false);
}
