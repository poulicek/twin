using System.Windows.Forms;
using Twin;

namespace Twin.Tests;

// The F3 view: the view button right of the address bar, the keys while it is open, Notes and enlarging.
[TestClass]
public class ViewSessionTests
{
    [TestMethod]
    [DataRow(false, false, false, "Nothing")]
    [DataRow(false, true, false, "Tiles")]
    [DataRow(true, true, false, "LeaveTiles")]
    [DataRow(false, true, true, "Nothing")]      // a simplified list is left by its view
    public void The_button_switches_to_tiles_and_back(bool tiles, bool canTiles, bool simple, string does)
        => Assert.AreEqual(does, ViewSession.Button(tiles, canTiles, simple).ToString());

    private static ViewKey Key(Keys k, FullKind cursor = FullKind.Picture, bool overSelf = false, bool textShown = false, bool active = true)
    {
        var v = new ViewSession();
        if (active) v.Activate();
        return v.Key(k, cursor, overSelf, textShown);
    }

    [TestMethod] public void The_arrows_go_from_item_to_item_and_Esc_closes()
    {
        Assert.AreEqual(ViewKey.Previous, Key(Keys.Up));
        Assert.AreEqual(ViewKey.Previous, Key(Keys.Left));
        Assert.AreEqual(ViewKey.Next, Key(Keys.Right)); Assert.AreEqual(ViewKey.Next, Key(Keys.Down));
        Assert.AreEqual(ViewKey.Close, Key(Keys.Escape));
        Assert.AreEqual(ViewKey.NotMine, Key(Keys.Shift | Keys.Escape));
        Assert.AreEqual(ViewKey.NotMine, Key(Keys.Shift | Keys.Down));      // (marking in the list beside)
        Assert.AreEqual(ViewKey.Next, Key(Keys.Shift | Keys.Down, overSelf: true));
        Assert.AreEqual(ViewKey.NotMine, Key(Keys.Control | Keys.Down));
    }

    [TestMethod] public void The_list_keeps_its_keys_unless_it_is_covered()
    {
        foreach (var k in new[] { Keys.PageUp, Keys.PageDown, Keys.Home, Keys.End, Keys.Insert, Keys.Space })
        {
            Assert.AreEqual(ViewKey.NotMine, Key(k), k.ToString());
            Assert.AreEqual(ViewKey.Swallow, Key(k, overSelf: true), k.ToString());
        }
        Assert.AreEqual(ViewKey.PageDown, Key(Keys.PageDown, FullKind.Text, textShown: true));
        Assert.AreEqual(ViewKey.NotMine, Key(Keys.Home, FullKind.Text, textShown: true));
        Assert.AreEqual(ViewKey.Bottom, Key(Keys.End, FullKind.Text, overSelf: true, textShown: true));
    }

    [TestMethod] public void A_new_text_on_the_way_up_and_the_large_edit_of_a_text()
    {
        Assert.AreEqual(ViewKey.NewText, Key(Keys.F2, FullKind.New));
        Assert.AreEqual(ViewKey.NewText, Key(Keys.Control | Keys.F2, FullKind.New));
        Assert.AreEqual(ViewKey.NewText, Key(Keys.Enter, FullKind.New));
        Assert.AreEqual(ViewKey.NotMine, Key(Keys.Enter, FullKind.New, active: false));
        Assert.AreEqual(ViewKey.EditLarge, Key(Keys.Control | Keys.F2, FullKind.Text));
        Assert.AreEqual(ViewKey.NotMine, Key(Keys.Control | Keys.F2));
        Assert.AreEqual(ViewKey.NotMine, Key(Keys.F2, FullKind.Text));
    }

    [TestMethod] public void Tab_leaves_only_an_active_view_beside_its_list()
    {
        var v = new ViewSession();
        Assert.IsFalse(v.TabLeaves(overOther: true));
        v.Opened();
        Assert.IsTrue(v.TabLeaves(overOther: true));
        Assert.IsFalse(v.TabLeaves(overOther: false));
        v.Show(SimpleList.Texts); Assert.IsTrue(v.Notes); v.Closed();
        Assert.IsFalse(v.Active); Assert.IsFalse(v.Notes);
    }

    [TestMethod] public void Where_notes_and_the_divider_put_the_cursor_and_what_is_enlarged()
    {
        Assert.IsFalse(ViewSession.PicksText(FullKind.Text)); Assert.IsFalse(ViewSession.PicksText(FullKind.New)); Assert.IsTrue(ViewSession.PicksText(FullKind.Picture));
        Assert.IsTrue(ViewSession.DividerMoves(canNotes: true, FullKind.Empty));
        Assert.IsFalse(ViewSession.DividerMoves(canNotes: true, FullKind.Picture));
        Assert.IsFalse(ViewSession.DividerMoves(canNotes: false, FullKind.Empty));
        Assert.AreEqual(SimpleList.Texts, ViewSession.ListOf(FullKind.New, media: false)); Assert.AreEqual(SimpleList.Media, ViewSession.ListOf(FullKind.Picture, media: true));
        Assert.AreEqual(SimpleList.Off, ViewSession.ListOf(FullKind.Picture, media: false), "a document with a thumbnail");
        Assert.IsTrue(ViewSession.CanEnlarge(SimpleList.Media)); Assert.IsFalse(ViewSession.CanEnlarge(SimpleList.Off)); Assert.IsTrue(ViewSession.CanEnlarge(SimpleList.Off, SimpleList.Texts));
    }

    [TestMethod]
    [DataRow("Commanded", "Off", false, "Media", "Media")]
    [DataRow("Commanded", "Texts", false, "Off", "Texts")]
    [DataRow("Unenlarged", "Texts", true, "Texts", "Off")]
    [DataRow("Resized", "Texts", false, "Texts", "Off")]
    [DataRow("Resized", "Off", true, "Texts", "Texts")]
    [DataRow("Resized", "Off", true, "Media", "Media")]
    [DataRow("Resized", "Media", true, "Off", "Media")]
    [DataRow("Selected", "Off", true, "Texts", "Texts")]
    [DataRow("Selected", "Off", false, "Texts", "Off")]
    [DataRow("Selected", "Texts", false, "Off", "Texts")]
    public void When_the_list_beside_the_view_is_simplified(string cause, string shows, bool oneColumn, string cursor, string then)
    {
        var (why, was, item) = (Enum.Parse<NotesCause>(cause), Enum.Parse<SimpleList>(shows), Enum.Parse<SimpleList>(cursor));
        Assert.AreEqual(then, ViewSession.ListAfter(why, was, overOther: true, oneColumn, item).ToString());
        Assert.AreEqual(was, ViewSession.ListAfter(why, was, overOther: false, oneColumn, item), "over its own panel nothing changes");
    }

    [TestMethod] public void Selecting_and_leaving_a_new_text()
    {
        Assert.IsTrue(ViewSession.KeySelects(Keys.Down, moved: true));
        Assert.IsFalse(ViewSession.KeySelects(Keys.Shift | Keys.Down, true));
        Assert.IsFalse(ViewSession.KeySelects(Keys.Insert, true));
        Assert.IsFalse(ViewSession.KeySelects(Keys.Space, true));
        Assert.IsTrue(ViewSession.ClickSelects(moved: false, onNewRow: true, marking: false));
        Assert.IsFalse(ViewSession.ClickSelects(true, true, marking: true));
        Assert.IsTrue(ViewSession.EditsNewAtOnce(onNewRow: true, clicked: true));
        Assert.IsFalse(ViewSession.EditsNewAtOnce(onNewRow: true, clicked: false));
        Assert.IsFalse(ViewSession.EditsNewAtOnce(onNewRow: false, clicked: true));
        Assert.IsTrue(ViewSession.UpLeavesDraft(true, true, true));
        Assert.IsFalse(ViewSession.UpLeavesDraft(true, true, titleEmpty: false));
    }

    [TestMethod] public void Ctrl_F3_opens_large_enlarges_or_closes()
    {
        Assert.AreEqual(LargeStep.Open, ViewSession.Large(open: false, false, false));
        Assert.AreEqual(LargeStep.Enlarge, ViewSession.Large(true, overOther: true, enlarged: false));
        Assert.AreEqual(LargeStep.Close, ViewSession.Large(true, true, enlarged: true));
        Assert.AreEqual(LargeStep.Close, ViewSession.Large(true, overOther: false, false));
    }

    [TestMethod] public void The_end_of_a_large_edit_takes_the_enlarging_back()
    {
        var v = new ViewSession();
        Assert.AreEqual(EditStep.EnlargeAndBegin, v.EditLarge(editing: false, canEdit: true, overOther: true, enlarged: false));
        Assert.IsTrue(v.EditingOver(true, true));
        Assert.IsFalse(v.EditingOver(true, true));
        Assert.AreEqual(EditStep.Begin, v.EditLarge(false, true, true, enlarged: true));
        Assert.IsFalse(v.EditingOver(true, true));      // (it was large already)
        Assert.AreEqual(EditStep.Stay, v.EditLarge(false, canEdit: false, true, false));
        Assert.AreEqual(EditStep.End, v.EditLarge(editing: true, true, true, true));
        Assert.IsTrue(v.EditingOver(true, true));      // (Ctrl+F2 ends both)
    }
}
