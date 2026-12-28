namespace Twin.Tests;

// An item dragged by its mark in the editor.
public partial class TextEditorTests
{
    private const string DragList = "- a\n  - b\n- c\n- d\nend";

    // Pressed on the mark of `from`, moved to beside the lower or upper edge of `to`'s row, `across` levels in; `release` lets go of it.
    private static void Drag(TextEditor editor, RichTextBox box, string from, string to, bool below, int across = 0, bool release = true)
    {
        int dpi = box.DeviceDpi;
        var p = At(box, from);
        nint start = (p.Y + 9 * dpi / 96) << 16 | (p.X - 14 * dpi / 96) & 0xFFFF;
        SendMessageW(box.Handle, 0x201, 1, start);
        var q = At(box, to);
        int row = At(box, "d").Y - At(box, "c").Y;
        nint end = (q.Y + (below ? row - 2 : 1)) << 16 | (At(box, "a").X - 14 * dpi / 96 + across * 28 * dpi / 96) & 0xFFFF;
        SendMessageW(box.Handle, 0x200, 1, end);
        Wait(Task.Delay(20));
        if (release) { SendMessageW(box.Handle, 0x202, 0, end); Wait(Task.Delay(30)); }
    }

    [TestMethod] public void An_item_is_dragged_with_its_branch_in_one_step() => InWindow((editor, box) =>
    {
        editor.BeginEdit();
        Drag(editor, box, "a", "d", below: true);
        Assert.AreEqual("- c\n- d\n- a\n  - b\nend", box.Text);
        Key(editor, box, Keys.Control | Keys.Z);
        Assert.AreEqual(DragList, box.Text);
        Drag(editor, box, "d", "c", below: true, across: 1);
        Assert.AreEqual("- a\n  - b\n- c\n  - d\nend", box.Text);
    }, DragList);

    [TestMethod] public void A_dragged_item_stays_folded() => InWindow((editor, box) =>
    {
        editor.BeginEdit();
        Click(box, "a", Arrow);
        Drag(editor, box, "a", "d", below: true);
        Assert.AreEqual("- c\n- d\n- a\n  - b\nend", box.Text);
        Assert.AreEqual("c d a end", Rows(box));
        Key(editor, box, Keys.Control | Keys.Z);
        Assert.AreEqual("a c d end", Rows(box));
    }, DragList);

    [TestMethod] public void Escape_and_reading_move_nothing() => InWindow((editor, box) =>
    {
        editor.EndEditing();
        Drag(editor, box, "c", "a", below: false);      // (without sub-items: no menu while reading)
        Assert.AreEqual(DragList, box.Text, "read");
        editor.BeginEdit();
        Drag(editor, box, "a", "d", below: true, release: false);
        Key(editor, box, Keys.Escape);
        SendMessageW(box.Handle, 0x202, 0, 0); Wait(Task.Delay(30));
        Assert.AreEqual(DragList, box.Text);
        Assert.IsTrue(editor.Edits, "Esc was for the drag");
    }, DragList);

    // The button the cursor's empty item has for its mark lies over it: the drag begins on the button and the box takes it over.
    [TestMethod] public void An_item_is_dragged_by_the_button_over_its_mark() => InWindow((editor, box) =>
    {
        editor.BeginEdit();
        box.Select(2, 0); Wait(Task.Delay(30));
        var button = editor.Controls.Cast<Control>().Single(c => c.GetType().Name == "EmojiButton");
        Assert.IsTrue(button.Visible);
        void Raise(string what, Point p) => typeof(Control).GetMethod(what, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(button, new object[] { new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0) });
        var d = At(box, "d");
        var to = button.PointToClient(box.PointToScreen(new Point(At(box, "c").X - 14 * box.DeviceDpi / 96, d.Y + (d.Y - At(box, "c").Y) - 2)));
        Raise("OnMouseDown", new Point(5, 5));
        Raise("OnMouseMove", to);
        Assert.IsFalse(button.Visible);
        SendMessageW(box.Handle, 0x202, 0, 0); Wait(Task.Delay(30));
        Assert.AreEqual("- c\n- d\n- \n  - b\nend", box.Text);
    }, "- \n  - b\n- c\n- d\nend");
}
