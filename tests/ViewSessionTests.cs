using System.Windows.Forms;
using Twin;

namespace Twin.Tests;

// The F3 view: the view button right of the address bar, the keys while it is open, Notes and enlarging.
[TestClass]
public class ViewSessionTests
{
    [TestMethod]
    [DataRow(false, false, "Nothing")]
    [DataRow(true, false, "Tiles")]
    [DataRow(false, true, "Notes")]
    [DataRow(true, true, "Choose")]
    public void The_button_offers_what_fits_the_place(bool canTiles, bool canNotes, string does)
        => Assert.AreEqual(does, ViewSession.Button(tiles: false, preview: false, canTiles, canNotes).ToString());

    [TestMethod] public void A_view_that_is_on_is_left_and_open_notes_first()
    {
        Assert.AreEqual(ViewAction.LeaveTiles, ViewSession.Button(tiles: true, preview: false, true, true));
        Assert.AreEqual(ViewAction.CloseNotes, ViewSession.Button(tiles: true, preview: true, true, true));
        Assert.AreEqual(ViewAction.CloseNotes, ViewSession.Button(tiles: false, preview: true, false, true));
    }

    // The button depends on what the folder holds: a preview of a picture does not bring it.
    [TestMethod] public void A_preview_where_there_are_no_notes_does_not_make_a_notes_button()
    {
        Assert.AreEqual(ViewAction.Nothing, ViewSession.Button(tiles: false, preview: true, false, false));
        Assert.AreEqual(ViewAction.Tiles, ViewSession.Button(tiles: false, preview: true, true, false));
    }

    private static ViewKey Key(Keys k, FullKind cursor = FullKind.Picture, bool overSelf = false, bool textShown = false, bool active = true)
    {
        var v = new ViewSession();
        if (active) v.Activate();
        return v.Key(k, cursor, overSelf, textShown);
    }

    [TestMethod] public void The_arrows_go_from_item_to_item_and_Esc_closes()
    {
        Assert.AreEqual(ViewKey.Previous, Key(Keys.Up));
        Assert.AreEqual(ViewKey.Next, Key(Keys.Right));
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
        v.ShowNotes(); v.Closed();
        Assert.IsFalse(v.Active); Assert.IsFalse(v.Notes);
    }

    [TestMethod] public void Where_notes_and_the_divider_put_the_cursor()
    {
        Assert.AreEqual(NotesCursor.Stays, ViewSession.NotesEntry(FullKind.Text, byUser: true));
        Assert.AreEqual(NotesCursor.Stays, ViewSession.NotesEntry(FullKind.New, byUser: false));
        Assert.AreEqual(NotesCursor.Up, ViewSession.NotesEntry(FullKind.Empty, byUser: true));
        Assert.AreEqual(NotesCursor.Up, ViewSession.NotesEntry(FullKind.Picture, byUser: true));
        Assert.AreEqual(NotesCursor.FirstText, ViewSession.NotesEntry(FullKind.Empty, byUser: false));
        Assert.IsTrue(ViewSession.DividerMoves(canNotes: true, FullKind.Empty));
        Assert.IsFalse(ViewSession.DividerMoves(canNotes: true, FullKind.Picture));
        Assert.IsFalse(ViewSession.DividerMoves(canNotes: false, FullKind.Empty));
        Assert.IsTrue(ViewSession.CanEnlarge(FullKind.Text));
        Assert.IsTrue(ViewSession.CanEnlarge(FullKind.New));
        Assert.IsFalse(ViewSession.CanEnlarge(FullKind.Picture));
        Assert.IsFalse(ViewSession.CanEnlarge(FullKind.Empty));
        Assert.IsTrue(ViewSession.CanEnlarge(FullKind.Empty, notes: true));
    }

    [TestMethod] public void The_button_goes_straight_to_what_the_cursor_item_is()
    {
        Assert.AreEqual(ViewAction.Notes, ViewSession.Button(false, false, true, true, cursor: FullKind.Text));
        Assert.AreEqual(ViewAction.Tiles, ViewSession.Button(false, false, true, true, cursor: FullKind.Picture, media: true));
        Assert.AreEqual(ViewAction.Choose, ViewSession.Button(false, false, true, true, cursor: FullKind.Empty));
        // With the view open but not as the notes: the same, and closing it for anything else.
        Assert.AreEqual(ViewAction.Notes, ViewSession.Button(false, true, true, true, cursor: FullKind.Text));
        Assert.AreEqual(ViewAction.Tiles, ViewSession.Button(false, true, true, true, cursor: FullKind.Picture, media: true));
        Assert.AreEqual(ViewAction.CloseNotes, ViewSession.Button(false, true, true, true, cursor: FullKind.Empty));
        Assert.AreEqual(ViewAction.CloseNotes, ViewSession.Button(false, true, true, true, notes: true, cursor: FullKind.Text));
    }

    [TestMethod]
    [DataRow("Commanded", false, false, FullKind.Empty, true)]
    [DataRow("Unenlarged", true, true, FullKind.Text, false)]
    [DataRow("Resized", true, false, FullKind.Text, false)]
    [DataRow("Resized", false, true, FullKind.Text, true)]
    [DataRow("Resized", false, true, FullKind.Picture, false)]
    [DataRow("Resized", true, true, FullKind.Empty, true)]
    [DataRow("Selected", false, true, FullKind.Text, true)]
    [DataRow("Selected", false, false, FullKind.Text, false)]
    [DataRow("Selected", true, false, FullKind.Empty, true)]
    public void When_the_view_is_Notes(string cause, bool notes, bool oneColumn, object cursor, bool then)
    {
        var why = Enum.Parse<NotesCause>(cause);
        Assert.AreEqual(then, ViewSession.NotesAfter(why, notes, overOther: true, oneColumn, (FullKind)cursor));
        Assert.AreEqual(notes, ViewSession.NotesAfter(why, notes, overOther: false, oneColumn, (FullKind)cursor), "over its own panel nothing changes");
    }

    [TestMethod] public void Enlarging_selecting_and_leaving_a_new_text()
    {
        Assert.IsTrue(ViewSession.OffersEnlarge(true, FullKind.Picture, enlarged: true));
        Assert.IsFalse(ViewSession.OffersEnlarge(true, FullKind.Picture, false));
        Assert.IsFalse(ViewSession.OffersEnlarge(false, FullKind.Text, false));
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
        v.EditLarge(false, true, true, false); v.EnlargedByHand();
        Assert.IsFalse(v.EditingOver(true, true));
    }
}
