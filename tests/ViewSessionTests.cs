using System.Windows.Forms;
using Twin;

namespace Twin.Tests;

// The F3 view: the view button right of the address bar, the keys while it is open, the plain list and enlarging.
[TestClass]
public class ViewSessionTests
{
    [TestMethod]
    [DataRow(false, false, false, "Nothing")]
    [DataRow(false, true, false, "Tiles")]
    [DataRow(true, true, false, "LeaveTiles")]
    [DataRow(false, true, true, "Nothing")]      // the plain list has none of its own
    public void The_button_switches_to_tiles_and_back(bool tiles, bool canTiles, bool plain, string does)
        => Assert.AreEqual(does, ViewSession.Button(tiles, canTiles, plain).ToString());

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

    [TestMethod] public void The_large_edit_of_a_text_and_the_row_of_a_new_one()
    {
        foreach (var k in new[] { Keys.F2, Keys.Control | Keys.F2, Keys.Enter }) Assert.AreEqual(ViewKey.NewText, Key(k, FullKind.New));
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
        v.Closed(); Assert.IsFalse(v.Active);
    }

    [TestMethod]
    [DataRow("Commanded", false, false, true)]
    [DataRow("Commanded", true, true, true)]
    [DataRow("Unenlarged", true, true, false)]
    [DataRow("Resized", true, false, false)]
    [DataRow("Resized", false, true, true)]
    [DataRow("Selected", false, true, true)]
    [DataRow("Selected", false, false, false)]
    [DataRow("Selected", true, false, true)]
    public void When_the_list_beside_the_view_is_plain(string cause, bool plain, bool oneColumn, bool then)
        => Assert.AreEqual(then, ViewSession.PlainAfter(Enum.Parse<WidthCause>(cause), plain, oneColumn));

    [TestMethod] public void What_selects_an_item()
    {
        Assert.IsTrue(ViewSession.KeySelects(Keys.Down, moved: true));
        Assert.IsFalse(ViewSession.KeySelects(Keys.Shift | Keys.Down, true));
        Assert.IsFalse(ViewSession.KeySelects(Keys.Insert, true));
        Assert.IsFalse(ViewSession.KeySelects(Keys.Space, true));
        Assert.IsTrue(ViewSession.ClickSelects(moved: true, onNewRow: false, marking: false));
        Assert.IsTrue(ViewSession.ClickSelects(moved: false, onNewRow: true, marking: false));
        Assert.IsFalse(ViewSession.ClickSelects(true, true, marking: true));
        Assert.IsFalse(ViewSession.ClickSelects(false, false, false));
        Assert.IsTrue(ViewSession.EditsNewAtOnce(onNewRow: true, clicked: true));
        Assert.IsFalse(ViewSession.EditsNewAtOnce(onNewRow: true, clicked: false));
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

    [TestMethod]
    [DataRow(true, true, false, true)]
    [DataRow(true, false, false, false)]
    [DataRow(false, true, false, false)]      // (one panel: there is no size before)
    [DataRow(true, true, true, false)]        // (back to the tiles it was opened on, as large)
    public void Esc_shrinks_an_enlarged_view_before_it_closes_it(bool overOther, bool enlarged, bool toTiles, bool shrinks)
        => Assert.AreEqual(shrinks, ViewSession.EscShrinks(overOther, enlarged, toTiles));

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
