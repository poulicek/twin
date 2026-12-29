using static Twin.Tests.UiThread;

namespace Twin.Tests;

// Tags in the editor: the text filtered by them, what is done beside the unseen lines, and that the file knows nothing of it.
public partial class TextEditorTests
{
    private const string Tagged = "- a #x\n  - b\n  - c #y\n- d\nplain #x\nend";

    [TestMethod] public void A_click_on_a_tag_shows_only_the_lines_with_it() => InWindow((editor, box) =>
    {
        void Press(string tag)
        {
            var p = At(box, tag);
            UiThread.Click(box, new(p.X + 3 * box.DeviceDpi / 96, p.Y + 9 * box.DeviceDpi / 96));
        }
        CollectionAssert.AreEqual(new[] { "#x", "#y" }, editor.TagNames.ToList());
        editor.EndEditing();
        Press("#x");
        CollectionAssert.AreEqual(new[] { "#x" }, editor.FilterTags.ToList());
        Assert.AreEqual("ax plainx", Rows(box));
        // edited, a click is the cursor's: it goes into the tag, whose list is shown
        editor.BeginEdit();
        editor.ToggleTag("#y");
        Assert.AreEqual("ax cy plainx", Rows(box));
        Press("#y");
        Assert.AreEqual("ax cy plainx", Rows(box));
        Assert.IsTrue(editor.ClearFilter());
        Assert.AreEqual("ax b cy d plainx end", Rows(box));
        Assert.IsFalse(editor.ClearFilter());
        Assert.AreEqual(Tagged, box.Text);
        Assert.IsFalse(editor.Changed); Assert.IsFalse(box.CanUndo);
    }, Tagged);

    // The letters of a tag stand in the middle of its chip, whatever line it is on: "H" has as much of the chip over it as below.
    [TestMethod]
    [DataRow("#HHH")] [DataRow("words #HHH")] [DataRow("- item #HHH\n- b")] [DataRow("| a #HHH |\n|---|\n| b |")] [DataRow("one\n\n#HHH #HH\n\ntwo")]
    public void The_name_stands_in_the_middle_of_its_chip(string text) => InWindow((editor, box) =>
    {
        editor.EndEditing();
        foreach (int zoom in new[] { 100, 150 })
        {
            editor.ZoomTo(zoom);
            Settle();
            using var picture = new Bitmap(box.Width, box.Height);
            box.DrawToBitmap(picture, new(0, 0, box.Width, box.Height));
            var p = Theme.P;
            int fill = TagChip.Fill(p.Back, p.Text, p.Accent, Theme.Dark).ToArgb();
            int x = box.GetPositionFromCharIndex(box.Text.IndexOf("#HHH", StringComparison.Ordinal) + 1).X;
            // the column through the first H's upright: chip, letter, chip
            int over = 0, below = 0, best = 0;
            for (int column = x; column < x + 6 * zoom / 100 * box.DeviceDpi / 96; column++)
            {
                var own = Enumerable.Range(0, picture.Height).Where(y => picture.GetPixel(column, y).ToArgb() == fill).ToList();
                if (own.Count < 2) continue;
                var gap = own.Zip(own.Skip(1)).MaxBy(two => two.Second - two.First);
                if (gap.Second - gap.First <= best) continue;
                (best, over, below) = (gap.Second - gap.First, gap.First - own[0] + 1, own[^1] - gap.Second + 1);
            }
            Assert.IsGreaterThan(5, best, $"the letter is found in its chip at {zoom} %");
            Assert.IsLessThanOrEqualTo(2, Math.Abs(over - below), $"{over} over, {below} below at {zoom} %");
        }
    }, text);

    [TestMethod] public void Editing_a_filtered_text_leaves_the_unseen_lines() => InWindow((editor, box) =>
    {
        editor.BeginEdit();
        editor.ToggleTag("#x");
        // what would take or join an unseen line does nothing
        box.Select(box.Text.IndexOf("#x", StringComparison.Ordinal) + 2, 0);
        Press(editor, Keys.Delete);
        box.Select(0, box.Text.IndexOf("end", StringComparison.Ordinal));
        Press(editor, Keys.Delete);
        Assert.AreEqual(Tagged, box.Text);
        // a line that is typed stays seen
        box.Select(box.Text.IndexOf("#x\nend", StringComparison.Ordinal) + 2, 0);
        Press(editor, Keys.Enter);
        box.SelectedText = "new";
        Settle();
        Assert.AreEqual("ax plainx new", Rows(box));
        Assert.AreEqual(Tagged.Replace("plain #x\n", "plain #x\nnew\n"), box.Text);
        Press(editor, Keys.Escape);
        Assert.IsFalse(editor.Filtered);
        Assert.IsTrue(editor.Edits, "Esc first clears the filter");
        Assert.AreEqual("ax b cy d plainx new end", Rows(box));
    }, Tagged);

    // The mouse comes over a row of the offered tags, or leaves them (null).
    private static void MouseOverOffer(TextEditor editor, int? row)
    {
        var list = editor.Controls.Cast<Control>().Single(c => c.GetType().Name == "TagList");
        int y = (MenuLook.Pad + MenuLook.Row * (row ?? 0) + MenuLook.Row / 2) * list.DeviceDpi / 96;
        SendMessageW(list.Handle, row == null ? 0x2A3 /* WM_MOUSELEAVE */ : 0x200, 0, y << 16 | list.Width / 2);
    }

    [TestMethod] public void A_typed_tag_is_offered_the_texts_tags() => InWindow((editor, box) =>
    {
        editor.BeginEdit();
        box.Select(box.TextLength, 0);
        void Type(string letters) { foreach (char c in letters) { box.SelectedText = c.ToString(); Settle(); } }
        Type(" #");
        CollectionAssert.AreEqual(new[] { "#x", "#y" }, editor.Suggested.ToList());
        Press(editor, Keys.Down);
        MouseOverOffer(editor, 0);
        Assert.AreEqual(0, editor.SuggestedRow, "lit under the mouse");
        MouseOverOffer(editor, null);
        Press(editor, Keys.Enter);
        Assert.AreEqual(Tagged + " #y", box.Text, "the mouse gone, the row of the keys again");
        Assert.AreEqual(0, editor.Suggested.Count);
        Type(" #");
        Press(editor, Keys.Escape);
        Assert.AreEqual(0, editor.Suggested.Count);
        Type("x");
        Assert.AreEqual(0, editor.Suggested.Count, "closed until another #");
        Assert.AreEqual(Tagged + " #y #x", box.Text);
        Type(" #z");
        Assert.AreEqual(0, editor.Suggested.Count, "typing on is free");
    }, Tagged);

    [TestMethod] public void A_tag_the_cursor_walks_into_leaves_the_keys_to_the_text() => InWindow((editor, box) =>
    {
        editor.BeginEdit();
        int tag = box.Text.IndexOf("#ab", StringComparison.Ordinal);
        void To(int at) { box.Select(at, 0); Settle(); }
        To(tag);
        Assert.AreEqual(0, editor.Suggested.Count, "before the #");
        To(tag + 1);
        CollectionAssert.AreEqual(new[] { "#abc", "#x" }, editor.Suggested.ToList());
        MouseOverOffer(editor, 1);
        Assert.AreEqual(1, editor.SuggestedRow);
        MouseOverOffer(editor, null);
        Assert.AreEqual(-1, editor.SuggestedRow, "no row stays lit");
        foreach (var key in new[] { Keys.Down, Keys.Up, Keys.Enter, Keys.Tab }) Assert.IsFalse(editor.SuggestKey(key), key.ToString());
        Press(editor, Keys.Escape);
        Assert.AreEqual(0, editor.Suggested.Count);
        To(tag + 2);
        Assert.AreEqual(0, editor.Suggested.Count, "closed while in that tag");
        To(0); To(tag + 2);
        CollectionAssert.AreEqual(new[] { "#abc" }, editor.Suggested.ToList());
        Press(editor, Keys.Control | Keys.Space);
        Press(editor, Keys.Enter);
        Assert.AreEqual("one #abc\ntwo #abc #x", box.Text);
    }, "one #ab\ntwo #abc #x");

    [TestMethod] public void A_click_into_a_tag_while_editing_offers_the_others() => InWindow((editor, box) =>
    {
        editor.BeginEdit();
        var p = At(box, "#ab");
        nint at = (p.Y + 9 * box.DeviceDpi / 96) << 16 | (p.X + 12 * box.DeviceDpi / 96) & 0xFFFF;
        PostMessageW(box.Handle, 0x202, 0, at); SendMessageW(box.Handle, 0x201, 1, at);
        Settle();
        Assert.IsFalse(editor.Filtered);
        Assert.IsTrue(box.SelectionStart > box.Text.IndexOf("#ab", StringComparison.Ordinal) && box.SelectionStart <= box.Text.IndexOf('\n'), box.SelectionStart.ToString());
        CollectionAssert.Contains(editor.Suggested.ToList(), "#abc");
        Assert.AreEqual(0, editor.SuggestedRow, "the keys are the list's");
        Press(editor, Keys.Enter);
        StringAssert.StartsWith(box.Text, "one #abc\n");
    }, "one #ab\ntwo #abc #x");

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool PostMessageW(nint window, int message, nint wParam, nint lParam);

    // Neither side of the line has room for all the rows: fewer are shown, the list is never cut off.
    [TestMethod] public void The_offer_stays_inside_a_low_view() => InWindow((editor, box) =>
    {
        editor.Size = new Size(500, 170);
        editor.BeginEdit();
        box.Select(box.TextLength, 0);
        foreach (char c in "\n\n #") { box.SelectedText = c.ToString(); Settle(); }
        var list = editor.Controls.Cast<Control>().Single(c => c.GetType().Name == "TagList");
        Assert.AreEqual(8, editor.Suggested.Count);
        Assert.IsTrue(list.Visible && list.Top >= 0 && list.Bottom <= editor.Height, list.Bounds.ToString());
    }, "#a #b #c #d #e #f #g #h");
}
