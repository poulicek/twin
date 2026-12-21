using static Twin.PaneList;

namespace Twin.Tests;

// What a left click on a row or a tile does to the marks, the cursor and the drag start (one rule for the list and the tiles).
[TestClass]
public class ClickRulesTests
{
    private static Entry F(string name) { var e = new Entry(); e.Rename(name); return e; }
    private static Entry D(string name) { var e = new Entry { IsDir = true }; e.Rename(name); return e; }
    private static Entry Up() => new() { IsUp = true, IsDir = true, Name = "..", Stem = ".." };
    private static PaneList List() { var l = new PaneList(); l.Show(new() { Up(), F("a.txt"), D("d"), F("b.txt") }, null); return l; }
    private static string Marks(PaneList l) => string.Concat(l.Items.Select(e => e.Sel ? "x" : "."));

    [TestMethod] public void A_plain_click_on_a_file_or_folder_is_a_drag_candidate_everywhere_but_in_an_archive()
    {
        foreach (int i in new[] { 1, 2 })
        {
            var l = List();
            Assert.AreEqual(Clicked.Drag, l.Click(i, false, false, false, inArchive: false, clicks: 1)); Assert.AreEqual(i, l.Cursor);
            Assert.AreEqual(Clicked.Drag, l.Click(i, false, false, false, inArchive: true, clicks: 1));      // (files of an archive can be dragged out too) Assert.AreEqual(i, l.Cursor);
            Assert.AreEqual(Clicked.Nothing, l.Click(i, false, false, false, false, clicks: 2));
            Assert.AreEqual("....", Marks(l));
        }
    }

    [TestMethod] public void Up_is_never_dragged_or_marked_but_the_cursor_goes_to_it()
    {
        var l = List();
        Assert.AreEqual(Clicked.Nothing, l.Click(0, false, false, false, false, 1)); Assert.AreEqual(0, l.Cursor);
        l.Click(0, true, false, false, false, 1); l.Click(0, false, false, true, false, 1);
        Assert.AreEqual("....", Marks(l));
    }

    [TestMethod] public void Ctrl_or_the_badge_toggles_the_mark_in_any_place_and_never_drags()
    {
        foreach (bool zip in new[] { false, true })
            foreach (var (ctrl, badge) in new[] { (true, false), (false, true), (true, true) })
            {
                var l = List();
                Assert.AreEqual(Clicked.Marked, l.Click(3, ctrl, false, badge, zip, 1)); Assert.AreEqual("...x", Marks(l)); Assert.AreEqual(3, l.Cursor);
                l.Click(3, ctrl, false, badge, zip, 1); Assert.AreEqual("....", Marks(l));
            }
    }

    [TestMethod] public void Shift_marks_the_range_from_the_cursor_and_keeps_existing_marks()
    {
        var l = List(); l.Items[3].Sel = true; l.Cursor = 3;
        Assert.AreEqual(Clicked.Marked, l.Click(0, false, true, false, true, 1));
        Assert.AreEqual(".xxx", Marks(l)); Assert.AreEqual(0, l.Cursor);
        l.Click(2, false, true, false, false, 1); Assert.AreEqual(".xxx", Marks(l)); Assert.AreEqual(2, l.Cursor);
    }

    [TestMethod] public void An_unselectable_item_is_no_drag_candidate_and_a_click_outside_does_nothing()
    {
        var l = List(); l.Items[1].IsNew = true;
        Assert.AreEqual(Clicked.Nothing, l.Click(1, false, false, false, false, 1));
        Assert.AreEqual(Clicked.Nothing, l.Click(9, false, false, false, false, 1)); Assert.AreEqual(1, l.Cursor);
        Assert.AreEqual(Clicked.Nothing, l.Click(-1, true, false, false, false, 1));
    }
}
