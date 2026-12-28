namespace Twin.Tests;

[TestClass]
public class MarkdownFoldsTests
{
    private static MarkdownFolds On(string text, params int[] folded)
    {
        var folds = new MarkdownFolds();
        folds.Follow(MarkdownStyle.Of(text));
        foreach (int i in folded) folds.Toggle(i);
        return folds;
    }

    private static string Hidden(MarkdownFolds folds) => string.Join(" ", Enumerable.Range(0, 30).Where(folds.Hidden));

    [TestMethod]
    [DataRow("- a\n  - b\n  - c\n- d", 0, "1 2")]
    [DataRow("- a\n  - b\n    - c\n  - d", 1, "2")]
    [DataRow("1. a\n   - b\n2. c", 0, "1")]
    [DataRow("- a\n  further\n  - b", 0, "2")]                       // its own further line stays
    [DataRow("- a\n  - b\n    further\n- c", 0, "1 2")]
    [DataRow("- a\n  - b\n    | x |\n    |---|\n- c", 0, "1 2 3")]
    [DataRow("- a\n\n  - b\n\n  - c\n\n- d", 0, "2 3 4")]              // empty lines around the branch are seen
    [DataRow("- a\n  - b\ntext\n  - c", 0, "1")]
    [DataRow("- a\n  - b\n# head", 0, "1")]
    [DataRow("- a\n- b", 0, "")]
    [DataRow("text\n- b", 0, "")]
    public void A_folded_item_hides_its_branch(string text, int item, string hidden) => Assert.AreEqual(hidden, Hidden(On(text, item)));

    [TestMethod]
    public void Folds_nest_and_a_line_is_shown_by_unfolding_all_around_it()
    {
        var folds = On("- a\n  - b\n    - c\n- d", 1, 0);
        Assert.AreEqual(0, folds.HiddenBy(2));
        folds.Toggle(0);
        Assert.AreEqual("2", Hidden(folds), "the inner one is still folded");
        folds.Toggle(0);
        Assert.IsTrue(folds.Show(2));
        Assert.AreEqual("", Hidden(folds));
        Assert.IsFalse(folds.Show(2));
        folds.All(true);
        Assert.IsTrue(folds.Folded(0) && folds.Folded(1) && !folds.Folded(2) && !folds.Folded(3));
        folds.All(false);
        Assert.IsFalse(folds.Any);
    }

    [TestMethod]
    [DataRow("new\n- a\n  - b\n- c\n  - d", "4")]          // a line above
    [DataRow("- a\n  - b\n- cc\n  - d", "3")]              // its own words
    [DataRow("- a\n  - b\n- c\n  - d\n  - e", "3 4")]
    [DataRow("- a\n  - b\n  - c\n    - d", "3")]           // its level
    [DataRow("- a\n- x\n- y\n- c\n  - d\n  - z", "4 5")]   // changes on both sides
    [DataRow("- a\n  - b\n- c", "")]                       // nothing under it any more
    [DataRow("- a\n  - b", "")]
    [DataRow("", "")]
    public void A_fold_goes_with_its_item(string now, string hidden)
    {
        var folds = On("- a\n  - b\n- c\n  - d", 2);
        folds.Follow(MarkdownStyle.Of(now));
        Assert.AreEqual(hidden, Hidden(folds));
    }

    [TestMethod]
    public void A_level_folds_all_lists_from_it_down()
    {
        const string text = "- a\n  - b\n    - c\n- d\n\ntext\n\n1. e\n   1. f";
        var folds = On(text);
        Assert.AreEqual(3, MarkdownFolds.Levels(MarkdownStyle.Of(text)));
        Assert.AreEqual(0, folds.Shown);
        folds.Level(1);
        Assert.AreEqual("1 2 8", Hidden(folds));
        Assert.AreEqual(1, folds.Shown);
        folds.Level(2);
        Assert.AreEqual("2", Hidden(folds));
        Assert.AreEqual(2, folds.Shown);
        folds.Toggle(7);
        Assert.AreEqual(-1, folds.Shown, "folded by hand");
        folds.Level(0);
        Assert.AreEqual("", Hidden(folds));
    }

    [TestMethod]
    public void The_level_buttons_are_there_for_nested_lists_only()
    {
        Assert.AreEqual(0, MarkdownFolds.Levels(MarkdownStyle.Of("text")));
        Assert.AreEqual("", string.Join(" ", OutlineBar.Cells(1)));
        Assert.AreEqual("1 All", string.Join(" ", OutlineBar.Cells(2).Select(OutlineBar.Label)));
        Assert.AreEqual("1 2 3 4 5 All", string.Join(" ", OutlineBar.Cells(7).Select(OutlineBar.Label)));
        Assert.AreEqual(2, OutlineBar.LevelOf(Keys.Alt | Keys.Shift | Keys.D2));
        Assert.AreEqual(0, OutlineBar.LevelOf(Keys.Alt | Keys.Shift | Keys.D0));
        Assert.IsNull(OutlineBar.LevelOf(Keys.Control | Keys.Shift | Keys.D2));
        Assert.IsNull(OutlineBar.LevelOf(Keys.Alt | Keys.Shift | Keys.A));
        Assert.AreEqual((Jump.None, 2), Commands.JumpOf(Keys.Alt | Keys.Shift | Keys.D2, _ => false, false), "no jump of the window");
    }

    // "|" is the cursor
    [TestMethod]
    [DataRow("- a|\n- b", false, "- a\n- |\n- b")]
    [DataRow("- |a\n  - b\n- c", false, "- a\n  - b\n- |\n- c")]      // behind its branch
    [DataRow("- a\n  - |b", false, "- a\n  - b\n  - |")]
    [DataRow("1. |a\n   further\n2. b", false, "1. a\n   further\n2. |\n3. b")]
    [DataRow("- [x] |a", false, "- [x] a\n- [ ] |")]
    [DataRow("- ✅ |a", false, "- ✅ a\n- ✅ |")]
    [DataRow("- |a\n- b", true, "- a\n  - |\n- b")]
    [DataRow("- |a\n  - b\n- c", true, "- a\n  - b\n  - |\n- c")]
    [DataRow("1. |a", true, "1. a\n   1. |")]
    [DataRow("- |a\n  1. b", true, "- a\n  1. b\n  2. |")]
    [DataRow("te|xt", false, null)]
    [DataRow("```\n- |a\n```", false, null)]
    public void A_new_item_comes_behind_the_branch_or_under_the_item(string text, bool under, string? expected)
    {
        int at = text.IndexOf('|');
        text = text.Remove(at, 1);
        var made = MarkdownEdit.NewItem(text, at, under);
        Assert.AreEqual(expected, made is { } c ? text.Remove(c.Start, c.Length).Insert(c.Start, c.Text).Insert(c.SelStart, "|") : null);
    }
}
