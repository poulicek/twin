namespace Twin.Tests;

// The row with the address bar: what it shows at which width.
[TestClass]
public class AddressRowTests
{
    private static AddressRow Place(int width, bool forward = false, bool view = false, AddressRow? before = null, int scale = 1)
        => AddressRow.Place(width, v => v * scale, forward, forward ? 1 : 0, view, view ? 1 : 0, before ?? AddressRow.Start);

    [TestMethod] public void A_bar_too_short_for_a_path_is_narrow()      // (54 px beside the bar)
    {
        Assert.AreEqual(new AddressRow(false, true, 46, 226), Place(234));
        Assert.AreEqual(new AddressRow(true, true, 46, 225), Place(233));
    }

    [TestMethod] public void The_forward_button_goes_when_the_name_needs_its_room()
    {
        Assert.AreEqual(new AddressRow(true, true, 76, 166), Place(174, forward: true));
        Assert.AreEqual(new AddressRow(true, false, 46, 165), Place(173, forward: true));
    }

    [TestMethod] public void Nothing_overlaps_in_the_narrowest_panel()      // (116 px: the splitter at its end in the smallest window with two panels)
    {
        var r = Place(116, forward: true, view: true);
        Assert.IsTrue(r.Narrow); Assert.IsFalse(r.Forward);
        Assert.IsTrue(r.Right <= 116 - 8 - 30);
    }

    [TestMethod] public void It_gets_wider_again_a_little_later()
    {
        Assert.IsTrue(Place(243, before: Place(233)).Narrow); Assert.IsFalse(Place(244, before: Place(233)).Narrow);
        var without = Place(173, forward: true);
        Assert.IsFalse(Place(183, forward: true, before: without).Forward); Assert.IsTrue(Place(184, forward: true, before: without).Forward);
    }

    [TestMethod] public void The_widths_follow_the_scale() { Assert.IsTrue(Place(467, scale: 2).Narrow); Assert.IsFalse(Place(468, scale: 2).Narrow); }
}
