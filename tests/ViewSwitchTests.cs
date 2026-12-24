using Twin;

namespace Twin.Tests;

// The view button right of the address bar.
[TestClass]
public class ViewSwitchTests
{
    [TestMethod]
    [DataRow(false, false, "Nothing")]
    [DataRow(true, false, "Tiles")]
    [DataRow(false, true, "Preview")]
    [DataRow(true, true, "Choose")]
    public void The_button_offers_what_fits_the_place(bool canTiles, bool canPreview, string does)
        => Assert.AreEqual(does, ViewSwitch.For(tiles: false, preview: false, canTiles, canPreview).ToString());

    [TestMethod] public void A_view_that_is_on_is_left_and_an_open_preview_first()
    {
        Assert.AreEqual(ViewAction.LeaveTiles, ViewSwitch.For(tiles: true, preview: false, true, true));
        Assert.AreEqual(ViewAction.ClosePreview, ViewSwitch.For(tiles: true, preview: true, true, true));
        Assert.AreEqual(ViewAction.ClosePreview, ViewSwitch.For(tiles: false, preview: true, false, false), "also where the list holds nothing to view any more");
    }
}
