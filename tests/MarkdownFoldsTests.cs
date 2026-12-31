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
    [DataRow("- a\n  further\n  - b", 0, "1 2")]                     // its own further line goes, too
    [DataRow("- a\n  further\n- b", 0, "1")]
    [DataRow("- a\n  \n- b", 0, "")]                                   // nothing on it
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
    [DataRow("- a\n  - y\n- b\n  - x", "- b\n  - x\n1. a\n   - y", "3")]      // down, with another mark
    [DataRow("- a\n  - y\n- b\n  - x\n- c", "- c\n- a\n  - y\n- b\n  - x", "2")]
    public void A_fold_goes_with_a_moved_item(string was, string now, string hidden)
    {
        var folds = On(was, 0);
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

    [TestMethod]
    [DataRow("- ~~a~~\n  - b", true)]
    [DataRow("1. ~~a~~ ~~**b** [c](d)~~\n   - e", true)]
    [DataRow("- ✅ **~~a~~**\n  - b", true)]
    [DataRow("- ~~a~~\n  ~~more~~\n  - b", true)]
    [DataRow("- ~~a~~\n  more\n  - b", false)]
    [DataRow("- ~~a~~ b\n  - c", false)]
    [DataRow("- a\n  - ~~b~~", false)]
    [DataRow("- \n  - b", false)]
    public void An_item_is_struck_when_all_its_words_are(string text, bool struck) => Assert.AreEqual(struck, MarkdownFolds.Struck(MarkdownStyle.Of(text), 0));

    [TestMethod]
    public void A_struck_item_is_folded_when_the_text_comes_and_when_it_is_struck()
    {
        var folds = On("- ~~a~~\n  - b\n- c\n  - d\n- ~~e~~");
        Assert.AreEqual("1", Hidden(folds));
        void Now(string text, string hidden, string why = "") { folds.Follow(MarkdownStyle.Of(text)); Assert.AreEqual(hidden, Hidden(folds), why); }
        Now("- ~~a~~\n  - b\n- ~~c~~\n  - d\n- ~~e~~", "1 3");
        folds.Toggle(0);
        Now("- ~~a~~\n  - b!\n- ~~c~~\n  - d\n- ~~e~~", "3", "unfolded by hand it stays so");
        Now("new\n- ~~a~~\n  - b!\n- ~~c~~\n  - d\n- ~~e~~", "4", "also with a line put in above");
        Now("new\n- ~~a~~\n  - b!\n- c\n  - d\n- ~~e~~", "", "struck no more: unfolded");
        Now("new\n- ~~a~~\n  - b!\n- c\n  - d\n- ~~e~~\n  - f", "", "an item struck before it had any under it is not folded under the typing");
        folds.Toggle(3);
        Now("new\n- ~~a~~\n  - b!\n- ~~c~~\n  - d\n- ~~e~~\n  - f", "4");
        Now("new\n- ~~a~~\n  - b!\n- c\n  - d\n- ~~e~~\n  - f", "4", "folded by hand: stays");
    }

    [TestMethod]
    [DataRow(-20, 0)]
    [DataRow(9, 0)]
    [DataRow(10, 1)]
    [DataRow(25, 2)]
    [DataRow(99, 2)]
    public void A_drag_across_the_level_buttons_stays_at_the_ends(int x, int button) => Assert.AreEqual(button, OutlineBar.Under([10, 20, 40], x));

    [TestMethod]
    [DataRow(0, -1, 2)]        // from All to the last number
    [DataRow(2, -1, 1)]
    [DataRow(1, -1, null)]     // the end
    [DataRow(1, 1, 2)]
    [DataRow(2, 5, 0)]
    [DataRow(0, 1, null)]
    [DataRow(-1, 1, 0)]        // folded by hand: all
    [DataRow(-1, -1, 2)]
    public void The_wheel_steps_one_level_a_notch(int shown, int by, int? level) => Assert.AreEqual(level, OutlineBar.Step(OutlineBar.Cells(3), shown, by));

    [TestMethod]
    [DataRow("- a\n  | t |\n  |---|\n- b", "1 2")]
    [DataRow("- a\n  more\n  | t |\n  - c\nend", "1 2 3")]
    [DataRow("- a\n  ```\nx\n\n  ```\nend", "1 2 3 4")]
    [DataRow("- a\n  > q\n  ---\n- b", "1 2")]
    [DataRow("- a\n> q", "")]
    [DataRow("- a\n  more", "1")]
    public void What_is_nested_in_an_item_is_folded_with_it(string text, string hidden) => Assert.AreEqual(hidden, Hidden(On(text, 0)));

    [TestMethod]
    public void The_wheel_up_shows_fewer_levels_and_sideways_goes_as_turned()
    {
        Assert.AreEqual(-1, OutlineBar.ByWheel(1, sideways: false));
        Assert.AreEqual(2, OutlineBar.ByWheel(-2, sideways: false));
        Assert.AreEqual(1, OutlineBar.ByWheel(1, sideways: true));
    }

    [TestMethod]
    [DataRow(1, 1)]
    [DataRow(2, 2)]
    [DataRow(0, 3)]
    [DataRow(6, 2)]
    [DataRow(-1, 0)]
    public void The_buttons_of_the_levels_seen_are_filled(int shown, int filled) => Assert.AreEqual(filled, OutlineBar.Filled(OutlineBar.Cells(3), shown));

    [TestMethod]
    [DataRow("- [p](a.png)", true)]
    [DataRow("1. ![](b%20c.mp4) x", true)]
    [DataRow("- [d](a.md)", false)]
    [DataRow("- [p](https://x.org/a.png)", false)]
    [DataRow("- a long line that the view wraps", false)]
    public void An_item_with_nothing_under_it_is_folded_for_its_picture_alone(string text, bool can)
    {
        Assert.AreEqual(can, MarkdownFolds.Under(MarkdownStyle.Of(text), 0) != null);
        var folds = On(text, 0);
        Assert.AreEqual(can, folds.Folded(0));
        Assert.AreEqual("", Hidden(folds));
    }

    [TestMethod]
    public void A_level_takes_the_further_lines_of_its_last_seen_items()
    {
        var folds = On("- a\n  more\n  - b\n    more\n    - c");
        folds.Level(2);
        Assert.AreEqual("3 4", Hidden(folds), "what is above the last level stays whole");
        folds.Level(1);
        Assert.AreEqual("1 2 3 4", Hidden(folds));
    }

    [TestMethod]
    public void A_struck_item_folds_by_itself_for_what_is_nested_and_never_over_the_cursor()
    {
        Assert.AreEqual("", Hidden(On("- ~~a~~\n  ~~more~~")), "further lines alone: not by itself");
        var folds = On("- ~~a~~\n  more\n  - b");
        folds.Follow(MarkdownStyle.Of("- ~~a~~\n  ~~more~~\n  - b"), cursor: 1);
        Assert.AreEqual("", Hidden(folds), "the cursor is in it");
    }

    // "|" is the cursor
    [TestMethod]
    [DataRow("- a|\n- b", false, "- a\n- |\n- b")]
    [DataRow("- |a\n  - b\n- c", false, "- a\n  - b\n- |\n- c")]      // behind its branch
    [DataRow("- a\n  - |b", false, "- a\n  - b\n  - |")]
    [DataRow("1. |a\n   further\n2. b", false, "1. a\n   further\n2. |\n3. b")]
    [DataRow("- [x] |a", false, "- [x] a\n- [ ] |")]
    [DataRow("- ✅ |a", false, "- ✅ a\n- 🔳 |")]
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
