using Twin;

namespace Twin.Tests;

// The view button right of the address bar.
[TestClass]
public class ViewSwitchTests
{
    [TestMethod]
    [DataRow(false, false, "Nothing")]
    [DataRow(true, false, "Tiles")]
    [DataRow(false, true, "Notes")]
    [DataRow(true, true, "Choose")]
    public void The_button_offers_what_fits_the_place(bool canTiles, bool canNotes, string does)
        => Assert.AreEqual(does, ViewSwitch.For(tiles: false, preview: false, canTiles, canNotes).ToString());

    [TestMethod] public void A_view_that_is_on_is_left_and_open_notes_first()
    {
        Assert.AreEqual(ViewAction.LeaveTiles, ViewSwitch.For(tiles: true, preview: false, true, true));
        Assert.AreEqual(ViewAction.CloseNotes, ViewSwitch.For(tiles: true, preview: true, true, true));
        Assert.AreEqual(ViewAction.CloseNotes, ViewSwitch.For(tiles: false, preview: true, false, true));
    }

    // The button depends on what the folder holds: a preview of a picture does not bring it.
    [TestMethod] public void A_preview_where_there_are_no_notes_does_not_make_a_notes_button()
    {
        Assert.AreEqual(ViewAction.Nothing, ViewSwitch.For(tiles: false, preview: true, false, false));
        Assert.AreEqual(ViewAction.Tiles, ViewSwitch.For(tiles: false, preview: true, true, false));
    }
}
