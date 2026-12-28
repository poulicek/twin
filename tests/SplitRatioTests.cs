using Twin;

namespace Twin.Tests;

// The bar between the panels: dragging, the double click, and the enlarged F3 view.
[TestClass]
public class SplitRatioTests
{
    [TestMethod] public void A_narrow_window_leaves_a_panel_more_than_its_share()
    {
        var s = new SplitRatio(0.5);
        s.Room(1000, 220);
        s.Toggle(left: false); Assert.AreEqual(0.22, s.Now, 1e-9); Assert.IsTrue(s.Enlarged(false));
        s.Room(3000, 220); Assert.AreEqual(0.15, s.Now, 1e-9);
        s.Room(400, 220); Assert.AreEqual(0.35, s.Now, 1e-9, "the view stays the larger one");
    }

    [TestMethod] public void Dragging_stops_at_the_least_width_and_sticks_to_the_centre()
    {
        var s = new SplitRatio(0.3);
        Assert.AreEqual(0.3, s.Now);
        s.Drag(0.01); Assert.AreEqual(0.15, s.Now);
        s.Drag(0.99); Assert.AreEqual(0.85, s.Now);
        s.Drag(0.505); Assert.AreEqual(0.5, s.Now);
    }

    [TestMethod] [DataRow(null)] [DataRow(true)] [DataRow(false)] public void A_double_click_makes_unequal_widths_equal_and_does_no_more(bool? view)
    {
        var s = new SplitRatio(0.3);
        s.DoubleClick(view, () => throw new InvalidOperationException("nothing is opened"), () => Assert.Fail("a view that is not enlarged stays"));
        Assert.AreEqual(0.5, s.Own); Assert.AreEqual(0.5, s.Now);
    }

    [TestMethod] [DataRow(true, 0.85)] [DataRow(false, 0.15)] public void With_a_view_it_is_enlarged_as_far_as_dragging_goes_and_back_closing_it(bool left, double most)
    {
        var s = new SplitRatio(0.5);
        int closed = 0;
        s.DoubleClick(left, () => left, () => closed++);
        Assert.AreEqual(most, s.Now, 1e-9); Assert.IsTrue(s.Enlarged(left)); Assert.IsFalse(s.Enlarged(!left));
        Assert.AreEqual(0.5, s.Own, "what is saved");
        Assert.AreEqual(0, closed);
        s.DoubleClick(left, () => true, () => closed++);
        Assert.AreEqual(0.5, s.Now); Assert.IsFalse(s.Enlarged(left)); Assert.AreEqual(1, closed);
    }

    [TestMethod] public void A_double_click_without_a_view_opens_one_and_enlarges_it()
    {
        var s = new SplitRatio(0.5);
        s.DoubleClick(null, () => true, () => Assert.Fail("it has just been opened"));
        Assert.IsTrue(s.Enlarged(true)); Assert.AreEqual(0.5, s.Own);
    }

    [TestMethod] public void Where_nothing_may_be_enlarged_the_widths_stay()
    {
        var s = new SplitRatio(0.5);
        s.DoubleClick(null, () => null, () => Assert.Fail("nothing to close"));
        Assert.AreEqual(0.5, s.Now);
    }

    [TestMethod] public void Enlarged_by_command_is_not_dragged_that_far()
    {
        var s = new SplitRatio(0.4);
        s.Toggle(true); Assert.IsTrue(s.Commanded(true)); Assert.IsFalse(s.Commanded(false));
        s.Drag(1); Assert.IsTrue(s.Enlarged(true)); Assert.IsFalse(s.Commanded(true));
    }

    // Enlarged by command from a division of the user's own.
    [TestMethod] public void A_double_click_on_an_enlarged_view_ends_in_equal_widths()
    {
        var s = new SplitRatio(0.4);
        int closed = 0;
        s.Toggle(true); s.DoubleClick(true, () => true, () => closed++);
        Assert.AreEqual(0.5, s.Now); Assert.AreEqual(1, closed);
    }

    [TestMethod] public void Closing_the_view_brings_the_own_division_back()
    {
        var s = new SplitRatio(0.4);
        s.Toggle(false); s.ViewClosed();
        Assert.AreEqual(0.4, s.Now);
    }

    [TestMethod] public void Dragging_an_enlarged_view_is_a_division_of_its_own()
    {
        var s = new SplitRatio(0.4);
        s.Toggle(true); s.Drag(0.7);
        Assert.AreEqual(0.7, s.Now); Assert.IsFalse(s.Enlarged(true));
        s.ViewClosed(); Assert.AreEqual(0.7, s.Now);
    }

    [TestMethod] public void An_enlarged_view_stays_enlarged_on_the_other_side()
    {
        var s = new SplitRatio(0.4);
        s.Swapped(); Assert.AreEqual(0.4, s.Now, "the widths stay where they are");
        s.Toggle(false); s.Swapped();
        Assert.IsTrue(s.Enlarged(true)); Assert.AreEqual(0.4, s.Own);
        s.Toggle(true); Assert.AreEqual(0.4, s.Now);
    }

    [TestMethod] public void Dragged_to_the_limit_it_goes_back_to_the_centre()
    {
        var s = new SplitRatio(0.4);
        s.Drag(1); Assert.IsTrue(s.Enlarged(true));
        s.Toggle(true); Assert.AreEqual(0.5, s.Now);
    }

    [TestMethod] public void A_new_division_is_glided_to_and_ends_exactly_there()
    {
        var g = new SplitGlide(0.4);
        Assert.IsFalse(g.Moving);
        g.Head(0.85, now: 1000);
        Assert.IsTrue(g.Moving); Assert.AreEqual(0.4, g.At(1000), 1e-9);
        double early = g.At(1000 + SplitGlide.Ms / 4), mid = g.At(1000 + SplitGlide.Ms / 2);
        Assert.IsTrue(early > 0.4 && mid > early && mid < 0.85);
        Assert.AreEqual(0.85, g.At(1000 + SplitGlide.Ms)); Assert.IsFalse(g.Moving);
    }

    [TestMethod] public void Turned_back_on_the_way_it_starts_from_where_it_is()
    {
        var g = new SplitGlide(0.4);
        g.Head(0.85, 0);
        double there = g.At(SplitGlide.Ms / 2);
        g.Head(0.4, SplitGlide.Ms / 2);
        Assert.AreEqual(there, g.At(SplitGlide.Ms / 2), 1e-9);
        g.Head(0.4, SplitGlide.Ms);      // the same target again: the way there is not begun anew
        Assert.AreEqual(0.4, g.At(SplitGlide.Ms * 1.5));
    }

    [TestMethod] public void A_jump_ends_the_glide()      // dragging, swapped panels
    {
        var g = new SplitGlide(0.4);
        g.Head(0.85, 0); g.Jump(0.6);
        Assert.IsFalse(g.Moving); Assert.AreEqual(0.6, g.At(1));
    }
}
