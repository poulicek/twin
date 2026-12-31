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
        // a click on its mark brings the button, and it goes with the cursor (the menu has its own message loop: looked at and closed from there)
        bool seen = false;
        using (var close = new System.Windows.Forms.Timer { Interval = 100 })
        {
            close.Tick += (_, _) => { seen |= Button() != null; EndMenu(); };
            close.Start();
            Click(box, "one", 13);
        }
        Assert.IsTrue(seen, "there with the menu");
        Assert.IsNotNull(Button(), "and after it");
        box.Select(box.Text.IndexOf("plain", StringComparison.Ordinal), 0); Settle();
        Assert.IsNull(Button(), "the cursor moved away");
        box.Select(box.Text.IndexOf("one", StringComparison.Ordinal), 0); Settle();
        Assert.IsNull(Button(), "and back: not by itself");
        int Empty() => box.Text.IndexOf('\n', box.Text.IndexOf("one", StringComparison.Ordinal) + 4) is var end ? end : 0;
        box.Select(Empty(), 0); Settle();
        var shown = Button();
        Assert.IsNotNull(shown, "at the start of an empty item");
        var words = box.GetPositionFromCharIndex(box.SelectionStart);
        Assert.IsTrue(shown.Right <= box.Left + words.X && shown.Top < box.Top + words.Y + 10 && shown.Bottom > box.Top + words.Y + 10, $"on the bullet: {shown.Bounds} {words}");
        Press(editor, Keys.Control | Keys.D2);
        Assert.AreEqual("- one\n- ✅ \nplain", box.Text);
        Assert.IsNotNull(Button(), "behind the emoji");
        // (these two begin with the same half of a character: exchanged whole)
        Press(editor, Keys.Control | Keys.D1); Press(editor, Keys.Control | Keys.D9);
        Assert.AreEqual("- one\n- 👉 \nplain", box.Text);
        editor.EndEditing(); editor.BeginEdit(); Settle();
        Press(editor, Keys.Control | Keys.D2);
        Press(editor, Keys.Control | Keys.D2);
        Assert.AreEqual("- one\n- \nplain", box.Text);
        box.Select(box.TextLength, 0); Settle();
        Assert.IsNull(Button(), "not in other lines");
        Press(editor, Keys.Control | Keys.Alt | Keys.D2);
        Assert.AreEqual("- one\n- \n## plain", box.Text);
    }, "- one\n- \nplain", new(500, 307));

    [TestMethod] public void Ctrl_Down_goes_to_the_next_item_and_on_an_empty_one_opens_the_menu() => InWindow((editor, box) =>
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
        Assert.AreEqual(box.Text.IndexOf("x", StringComparison.Ordinal), box.SelectionStart, "behind the emoji");
        Press(editor, Keys.Control | Keys.Down);
        Assert.AreEqual(box.TextLength, box.SelectionStart, "an item with words: on to the next one");
    }, "- one\n- ✅ x\n- ");

    // the emoji is the item's bullet: the cursor never stands before it
    [TestMethod] public void Up_onto_an_item_further_in_goes_behind_its_emoji() => InWindow((editor, box) =>
    {
        int inner = box.Text.IndexOf("✅ \n", StringComparison.Ordinal) + 2, outer = box.TextLength;
        box.Select(outer, 0); Settle();
        Key(editor, box, Keys.Up);
        Assert.AreEqual(inner, box.SelectionStart, "up");
        Key(editor, box, Keys.Left);
        Assert.AreEqual(inner - "    - ✅ ".Length - 1, box.SelectionStart, "left: the end of the line before");
        Key(editor, box, Keys.Right);
        Assert.AreEqual(inner, box.SelectionStart, "and back");
        Key(editor, box, Keys.Home);
        Assert.AreEqual(inner, box.SelectionStart, "home");
    }, "- a\n  - b\n    - more\n    - ✅ \n  - ✅ ");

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

    // An item that begins with an emoji has no bullet, and its words, a numbered item's and wrapped ones too, begin where those of the other items do.
    [TestMethod] public void An_emoji_stands_in_place_of_the_bullet_and_all_words_share_a_column() => InWindow((editor, box) =>
    {
        int X(string of) => box.GetPositionFromCharIndex(box.Text.IndexOf(of, StringComparison.Ordinal)).X;
        foreach (var (plain, others) in new[] { ("plain", new[] { "check", "heart", "bold", "thumb", "family", "strong", "further", "one", "ten" }), ("under", new[] { "deep" }), ("below", new[] { "second" }) })
            foreach (var other in others) Assert.AreEqual(X(plain), X(other), 1.01, other);
        int check = box.Text.IndexOf("check", StringComparison.Ordinal);
        foreach (int first in new[] { check, box.Text.IndexOf("ten", StringComparison.Ordinal) })
        {
            int wrapped = first;
            while (box.GetPositionFromCharIndex(wrapped).Y == box.GetPositionFromCharIndex(first).Y) wrapped++;
            Assert.IsTrue(wrapped < box.Text.IndexOf('\n', first), "the item wraps");
            Assert.AreEqual(X("plain"), box.GetPositionFromCharIndex(wrapped).X, 1.01, "wrapped");
        }
        box.Select(check, 0); Assert.IsFalse(box.SelectionBullet);
        box.Select(box.Text.IndexOf("plain", StringComparison.Ordinal), 0); Assert.IsTrue(box.SelectionBullet);
        // the emoji gone, the bullet is back
        int mark = box.Text.IndexOf("✅ ", StringComparison.Ordinal);
        box.Select(mark, 2); box.SelectedText = "";
        box.Select(mark, 0); Assert.IsTrue(box.SelectionBullet);
        Assert.AreEqual(X("plain"), X("check"), 1.01);
    }, "- plain\n- ✅ check " + string.Concat(Enumerable.Repeat("many words ", 12)) + "\n- ❤️ heart\n- **🟡 bold** x\n- 👍🏽 thumb\n- 👨‍👩‍👧 family\n- **👍🏽 strong**\n  further\n  - under\n  - ⏳ deep\n1. one\n10. ten " + string.Concat(Enumerable.Repeat("many words ", 12)) + "\n  - below\n  2. second", new(300, 407), focus: false);
}
