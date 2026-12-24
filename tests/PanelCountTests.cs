namespace Twin.Tests;

[TestClass]
public class PanelCountTests
{
    private const int Narrow = 800, Wide = 860;
    private static PanelCount Start(bool saved, int width) { var p = new PanelCount(saved); p.Seen(width); return p; }
    private static bool? To(PanelCount p, int width) => p.Resized(width, Narrow, Wide);

    [TestMethod] public void Widened_by_hand_the_second_panel_stays_for_the_next_start()
    {
        var p = Start(true, 600); p.Shown();
        Assert.AreEqual(false, To(p, 1600)); Assert.IsFalse(p.Single);
    }

    [TestMethod] public void A_narrow_window_is_no_choice()
    {
        var p = Start(false, 1100); p.Shown();
        Assert.IsNull(To(p, 700)); Assert.IsTrue(p.Single);
        Assert.IsNull(To(p, 900)); Assert.IsFalse(p.Single);
    }

    [TestMethod] public void Maximizing_at_start_keeps_the_chosen_single_panel()
    {
        var p = Start(true, 1100);
        Assert.IsNull(To(p, 2560)); Assert.IsTrue(p.Single);
    }

    [TestMethod] public void Maximizing_at_start_brings_back_a_panel_the_width_took()
    {
        var p = Start(false, 700); Assert.IsNull(To(p, 700)); Assert.IsTrue(p.Single);
        To(p, 2560); Assert.IsFalse(p.Single);
    }
}
