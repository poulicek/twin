using Twin;
using static Twin.Tests.UiThread;

namespace Twin.Tests;

// Tasks in the text view. The harness is in TextEditorWindow.cs.
public partial class TextEditorTests
{
    [TestMethod] public void A_click_on_an_open_task_while_reading_completes_it_once_confirmed() => OnItsThread((editor, path) =>
    {
        var box = editor.Input;
        editor.Size = new(500, 407);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show(); box.Focus(); Settle();
        editor.EndEditing(); Settle();
        var asked = new List<string>();
        bool answer = false;
        editor.AskComplete = q => { asked.Add(q); return answer; };
        Click(box, "milk", 13);
        Assert.AreEqual(1, asked.Count);
        StringAssert.Contains(asked[0], "milk now");
        Assert.AreEqual("- 🔳 **milk** now\n  - fresh\n- ✅ bread", box.Text, "not confirmed");
        Drag(editor, box, "milk", "bread", below: true);
        Assert.AreEqual(1, asked.Count, "called off by moving away");
        answer = true;
        Click(box, "milk", 13);
        Assert.AreEqual("- ✅ **milk** now\n  - fresh\n- ✅ bread", box.Text);
        Assert.AreEqual("milk now".Replace(" ", "") + " bread", Rows(box), "folded");
        Assert.IsTrue(box.ReadOnly);
        Assert.IsFalse(editor.Edits); Assert.IsFalse(editor.CanDiscard);
        box.Select(box.Text.IndexOf("now", StringComparison.Ordinal), 1);
        Assert.AreEqual(Theme.P.Dim.ToArgb(), box.SelectionColor.ToArgb(), "faint");
        Until(() => editor.Status == "Saved", "saved");
        Assert.AreEqual("- ✅ **milk** now\n  - fresh\n- ✅ bread", File.ReadAllText(path));
        Click(box, "bread", 13);
        Assert.AreEqual(2, asked.Count, "a done one is not asked about");
        editor.BeginEdit(); Press(editor, Keys.Control | Keys.Z);
        Assert.AreEqual("- 🔳 **milk** now\n  - fresh\n- ✅ bread", box.Text, "undone while editing");
    }, "- 🔳 **milk** now\n  - fresh\n- ✅ bread", ".md");
}
