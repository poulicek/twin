namespace Twin.Tests;

// The row with the address bar: what it shows at which width.
[TestClass]
public class AddressRowTests
{
    private static AddressRow Place(int width, bool forward = false, bool view = false, AddressRow? before = null, int scale = 1)
        => AddressRow.Place(width, v => v * scale, forward, forward ? 1 : 0, view, view ? 1 : 0, before ?? AddressRow.Start);

    [TestMethod] public void The_bar_gives_up_the_path_first_and_then_the_name()      // (54 px beside the bar)
    {
        Assert.AreEqual(new AddressRow(AddressForm.Full, true, 46, 226), Place(234));
        Assert.AreEqual(AddressForm.Name, Place(233).Form);
        Assert.AreEqual(AddressForm.Name, Place(144).Form);
        Assert.AreEqual(new AddressRow(AddressForm.Icon, false, 46, 76), Place(143));
    }

    [TestMethod] public void The_forward_button_goes_before_the_name()
    {
        Assert.AreEqual(new AddressRow(AddressForm.Name, true, 76, 166), Place(174, forward: true));
        Assert.AreEqual(new AddressRow(AddressForm.Name, false, 46, 165), Place(173, forward: true));
    }

    [TestMethod] public void Nothing_overlaps_in_the_narrowest_panel()      // (116 px: the splitter at its end in the smallest window with two panels)
    {
        var r = Place(116, forward: true, view: true);
        Assert.AreEqual(AddressForm.Icon, r.Form); Assert.IsFalse(r.Forward);
        Assert.IsTrue(r.Right <= 116 - 8 - 30);
    }

    [TestMethod] public void It_gets_wider_again_a_little_later()
    {
        var name = Place(233); var icon = Place(143);
        Assert.AreEqual(AddressForm.Name, Place(243, before: name).Form); Assert.AreEqual(AddressForm.Full, Place(244, before: name).Form);
        Assert.AreEqual(AddressForm.Icon, Place(153, before: icon).Form); Assert.AreEqual(AddressForm.Name, Place(154, before: icon).Form);
    }

    [TestMethod] public void The_widths_follow_the_scale() { Assert.AreEqual(AddressForm.Name, Place(467, scale: 2).Form); Assert.AreEqual(AddressForm.Full, Place(468, scale: 2).Form); }
}
