using static Twin.Tests.UiThread;

namespace Twin.Tests;

// The outline level buttons as the mouse finds them, over a real text (which there are and the steps of the wheel: MarkdownFoldsTests).
public partial class TextEditorTests
{
    [TestMethod] public void A_press_a_drag_and_the_wheel_on_the_level_buttons_show_the_levels() => InWindow((editor, _) =>
    {
        var bar = new LevelBar(v => v, () => editor);
        static int Wide(string s) => s.Length * 8;
        Assert.AreEqual(new Rectangle(0, 0, 160, 28), bar.Place(new(0, 0, 160, 28), Wide), "no room beside the state: none"); Assert.IsFalse(bar.Over(new(140, 14)));
        var rest = bar.Place(new(0, 0, 400, 28), Wide);
        // 1, 2 and All, up to 10 px before the end
        Point one = new(rest.Right + 6, 14), two = new(one.X + 22, 14), all = new(388, 14);
        Assert.IsTrue(bar.Over(one) && bar.Over(all)); Assert.IsFalse(bar.Over(new(rest.Right, 14)));
        Assert.AreEqual(OutlineBar.Tip(2), bar.Tip(two)); Assert.IsTrue(bar.Hover(two)); Assert.IsFalse(bar.Hover(two));
        Assert.IsFalse(bar.Press(new(10, 14))); Assert.IsFalse(bar.Dragged);
        Assert.IsTrue(bar.Press(one)); Settle(); Assert.AreEqual((1, true), (editor.ShownLevel, bar.Dragged));
        bar.Drag(two); Settle(); Assert.AreEqual(2, editor.ShownLevel);
        bar.Drag(new(900, 300)); Settle(); Assert.AreEqual(0, editor.ShownLevel, "past the end: all");
        bar.Release(); Assert.IsFalse(bar.Dragged);
        Assert.IsTrue(bar.Wheel(all, 120)); Settle(); Assert.AreEqual(2, editor.ShownLevel);
        Assert.IsTrue(bar.Wheel(all, 120, sideways: true)); Settle(); Assert.AreEqual(0, editor.ShownLevel);
        Assert.IsFalse(bar.Wheel(new(10, 14), 120));
    }, "- one\n  - two\n    - three\n- four");
}
