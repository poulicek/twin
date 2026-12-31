using Twin;

namespace Twin.Tests;

[TestClass]
public class TaskMarksTests
{
    [TestMethod]
    [DataRow("- 🔳 a", "Open")]
    [DataRow("- ⬜ a", "Open")]
    [DataRow("- ◻️ a", "Open")]
    [DataRow("- **🔲 a**", "Open")]
    [DataRow("- ✅ a", "Done")]
    [DataRow("- ☑️ a", "Done")]
    [DataRow("- ✔️ a", "Done")]
    [DataRow("- ❌ a", "None")]
    [DataRow("- a 🔳", "None")]
    [DataRow("1. 🔳 a", "None")]
    [DataRow("🔳 a", "None")]
    public void A_square_or_check_mark_for_a_bullet_is_a_task(string text, string state) => Assert.AreEqual(state, TaskMarks.Of(MarkdownStyle.Of(text)[0]).ToString());

    [TestMethod]
    [DataRow("- a\n  - 🔳 b", 1, "- a\n  - ✅ |b")]
    [DataRow("- ◻️ b", 0, "- ✅ |b")]
    [DataRow("- **⬜ b**", 0, "- **✅ |b**")]
    public void Completing_changes_only_the_mark(string text, int line, string then)
    {
        var c = TaskMarks.Complete(MarkdownStyle.Of(text)[line])!.Value;
        Assert.AreEqual(then, c.On(text).Insert(c.SelStart, "|"));
    }

    [TestMethod] public void Only_an_open_task_is_completed()
    {
        Assert.IsNull(TaskMarks.Complete(MarkdownStyle.Of("- ✅ a")[0]));
        Assert.IsNull(TaskMarks.Complete(MarkdownStyle.Of("- a")[0]));
    }

    [TestMethod] public void A_done_task_is_faint_with_all_that_is_under_it() =>
        Assert.AreEqual("0 1 2 3 5", string.Join(" ", TaskMarks.Faint(MarkdownStyle.Of("- ✅ a\n  more\n  - 🔳 b\n    more\n- c\n- ✅ d\n- 🔳 e\n  - f")).Order()));

    [TestMethod] public void A_done_task_is_folded_by_itself()
    {
        var folds = new MarkdownFolds();
        void Is(string text, string hidden) { var lines = MarkdownStyle.Of(text); folds.Follow(lines); Assert.AreEqual(hidden, string.Join(" ", Enumerable.Range(0, lines.Count).Where(folds.Hidden)), text); }
        Is("- 🔳 a\n  more\n- ✅ b\n  - c", "3");
        Is("- ✅ a\n  more\n- ✅ b\n  - c", "1 3");
        folds.Toggle(2);
        Is("- ✅ a\n  more\n- ✅ b\n  - c!", "1");
        Is("- 🔳 a\n  more\n- ✅ b\n  - c!", "");
    }
}
