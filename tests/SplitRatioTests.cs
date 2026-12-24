using Twin;

namespace Twin.Tests;

// The bar between the panels: dragging, the double click, and the enlarged F3 view.
[TestClass]
public class SplitRatioTests
{
    [TestMethod] public void Dragging_stops_at_the_least_width_and_sticks_to_the_centre()
    {
        var s = new SplitRatio(0.3);
        Assert.AreEqual(0.3, s.Now);
        s.Drag(0.01); Assert.AreEqual(0.15, s.Now);
        s.Drag(0.99); Assert.AreEqual(0.85, s.Now);
        s.Drag(0.505); Assert.AreEqual(0.5, s.Now);
    }

    [TestMethod] public void A_double_click_without_a_view_makes_both_the_same()
    {
        var s = new SplitRatio(0.3);
        s.DoubleClick(null);
        Assert.AreEqual(0.5, s.Own); Assert.AreEqual(0.5, s.Now);
    }

    [TestMethod] [DataRow(true, 0.85)] [DataRow(false, 0.15)] public void With_a_view_it_is_enlarged_as_far_as_dragging_goes_and_back(bool left, double most)
    {
        var s = new SplitRatio(0.4);
        s.DoubleClick(left);
        Assert.AreEqual(most, s.Now, 1e-9); Assert.IsTrue(s.Enlarged(left)); Assert.IsFalse(s.Enlarged(!left));
        Assert.AreEqual(0.4, s.Own, "what is saved");
        s.DoubleClick(left);
        Assert.AreEqual(0.4, s.Now); Assert.IsFalse(s.Enlarged(left));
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
}
