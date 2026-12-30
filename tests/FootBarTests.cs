using static Twin.Tests.UiThread;

namespace Twin.Tests;

// The foot of a text as the mouse finds it, the same in Twin's view and in Twinpad: the zoom (ZoomBar), the state with "Discard changes" (StateLine).
public partial class TextEditorTests
{
    private static int EightEach(string s) => s.Length * 8;

    [TestMethod] public void The_zoom_buttons_are_buttons_only_where_they_change_the_size()
    {
        int now = 100;
        var bar = new ZoomBar(v => v, () => now);
        var rest = bar.Place(new(0, 0, 400, 28), EightEach);
        Point smaller = new(rest.Right + 5, 14), size = new(rest.Right + 40, 14), larger = new(385, 14);
        Assert.AreEqual((null, null, 110), (bar.Press(smaller), bar.Press(size), bar.Press(larger)));
        Assert.AreEqual("", bar.Tip(size, true)); Assert.IsFalse(bar.Hover(size));
        now = 500;
        Assert.AreEqual((490, 100, null), (bar.Press(smaller), bar.Press(size), bar.Press(larger)));
        Assert.AreEqual(("Zoom out (Ctrl+−)", "Zoom out"), (bar.Tip(smaller, true), bar.Tip(smaller, false)));
        Assert.IsTrue(bar.Hover(smaller)); Assert.IsFalse(bar.Hover(smaller));
        bar.Clear(); Assert.IsNull(bar.Press(smaller));
    }

    [TestMethod] public void The_length_makes_room_for_discard_changes() => InWindow((editor, box) =>
    {
        var line = new StateLine(v => v, () => editor);
        Rectangle Room(int width) => new(0, 0, width, 28);
        int Button(int width) { line.Place(Room(width), EightEach); return Enumerable.Range(0, width).FirstOrDefault(x => line.Over(new(x, 14)), -1); }
        Assert.AreEqual(-1, Button(900), "nothing changed"); Assert.AreEqual(editor.StatusLine, line.Said);
        box.SelectedText = "x"; Settle();
        Assert.IsTrue(editor.CanDiscard);
        int far = Button(900); Assert.IsTrue(far > 0); Assert.AreEqual(editor.StatusLine, line.Said);
        int near = Button(far + 60); Assert.IsTrue(near > 0 && near < far); Assert.AreEqual(editor.Status, line.Said);
        Assert.AreEqual(-1, Button(100), "no room at all");
        far = Button(900);
        Assert.IsFalse(line.Press(new(far - 10, 14))); Assert.IsTrue(editor.CanDiscard);
        Assert.IsTrue(line.Press(new(far + 4, 14))); Settle(); Assert.IsFalse(editor.CanDiscard);
    }, "one two");
}
