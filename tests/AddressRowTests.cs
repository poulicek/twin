namespace Twin.Tests;

// The row with the address bar: where it lies at which width.
[TestClass]
public class AddressRowTests
{
    private static AddressRow Place(int width, bool forward = false, bool view = false, AddressRow? before = null, int scale = 1, bool narrow = false)
        => AddressRow.Place(width, v => v * scale, narrow, forward, forward ? 1 : 0, view, view ? 1 : 0, before ?? AddressRow.Start);

    [TestMethod] public void The_bar_takes_what_the_buttons_leave()
    {
        Assert.AreEqual(new AddressRow(false, true, 46, 392), Place(400));
        Assert.AreEqual(new AddressRow(true, true, 44, 356), Place(400, forward: true, view: true, narrow: true));
        Assert.AreEqual(new AddressRow(false, true, 92, 784), Place(800, scale: 2));
    }

    [TestMethod] public void The_forward_button_goes_when_the_name_needs_its_room()
    {
        Assert.AreEqual(new AddressRow(true, true, 44, 134), Place(142, forward: true, narrow: true));
        Assert.AreEqual(new AddressRow(true, false, 8, 133), Place(141, forward: true, narrow: true));
    }

    [TestMethod] public void The_forward_button_comes_back_a_little_later()
    {
        var without = Place(173, forward: true);
        Assert.IsFalse(Place(183, forward: true, before: without).Forward); Assert.IsTrue(Place(184, forward: true, before: without).Forward);
    }

    [TestMethod] public void A_narrow_bar_takes_no_path_but_keeps_one_that_is_open()
    {
        var narrow = Place(200, narrow: true); var wide = Place(400);
        Assert.IsFalse(narrow.Opens(searching: false)); Assert.IsTrue(narrow.Opens(searching: true)); Assert.IsTrue(wide.Opens(searching: false));
    }

    [TestMethod] public void A_search_in_a_narrow_bar_finds_files_by_name_and_contents_in_all_subfolders()
    {
        Assert.AreEqual(new SearchQuery(@"C:\a", "", Sub: true, Content: true, Names: true), Place(200, narrow: true).NewSearch(@"C:\a"));
        Assert.AreEqual(new SearchQuery(@"C:\a", "", Sub: true, Content: false), Place(400).NewSearch(@"C:\a"));
    }

    [TestMethod] public void Nothing_overlaps_in_the_narrowest_panel()      // (116 px: the splitter at its end in the smallest window with two panels)
    {
        var r = Place(116, forward: true, view: true, narrow: true);
        Assert.IsFalse(r.Forward); Assert.IsTrue(r.Right <= 116 - 8 - 30);
    }
}
