using static Twin.Tests.UiThread;
using static Twin.TextEditor.Target;

namespace Twin.Tests;

// What is at a point of the text: the cursor over it and the click there both go by this.
public partial class TextEditorTests
{
    [TestMethod] public void What_is_under_the_mouse_is_what_a_click_there_is_for() => InWindow((editor, box) =>
    {
        TextEditor.Target Of(string word, int left = -3)
        {
            var p = At(box, word);
            return editor.SpotAt(new(p.X - left * box.DeviceDpi / 96, p.Y + 9 * box.DeviceDpi / 96)).What;
        }
        string Seen() => string.Join(" ", Of("words"), Of("tag"), Of("site"), Of("5.3.2026"), Of("item", Arrow), Of("item", 10), Of("last", Arrow), Of("last", 10));
        Assert.AreEqual($"{Text} {Text} {Text} {Date} {Arrow_} {Mark} {Margin} {Mark}", Seen(), "edited");
        var plus = editor.Pluses[0];
        Assert.AreEqual((Plus, plus.Item), (editor.SpotAt(Middle(plus.At)).What, editor.SpotAt(Middle(plus.At)).Line));
        editor.EndEditing(); Settle();
        Assert.AreEqual($"{Text} {Tag} {Link} {Text} {Arrow_} {Text} {Margin} {Text}", Seen(), "read");
        Assert.AreEqual("#tag", editor.SpotAt(new(At(box, "tag").X + 3, At(box, "tag").Y + 9)).Name);
        // of a folded item's lines nothing is there, though the box still has them
        var under = At(box, "under");
        editor.Fold(f => f.Toggle(4), 4); Settle();
        Assert.AreNotEqual(Link, editor.SpotAt(new(under.X + 3, under.Y + 9)).What);
        static Point Middle(Rectangle r) => new(r.Left + r.Width / 2, r.Top + r.Height / 2);
    }, "some words #tag\n\nthe [site](http://x.org) from 5.3.2026 on\n\n- item\n  - [under](http://y.org)\n- last\n");
    private const TextEditor.Target Arrow_ = TextEditor.Target.Arrow;
}
