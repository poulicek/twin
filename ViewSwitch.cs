namespace Twin;

// What the button right of the address bar does: it switches the panel to another view and back. Tiles: pictures and videos as a gallery. Notes: the editable
// texts, one of them enlarged beside the list. Nothing = there is no button; Choose = both fit here and a menu asks. A view that is on is left first.
// Pure; PaneView carries it out. Tests: tests/ViewSwitchTests.cs.
internal enum ViewAction { Nothing, Tiles, LeaveTiles, Notes, CloseNotes, Choose }

// The view a panel is in, as a favorite remembers it.
internal enum PanelView { List, Tiles, Notes }

internal static class ViewSwitch
{
    // preview: this panel's view is open. canNotes: the list holds a text that can be edited.
    public static ViewAction For(bool tiles, bool preview, bool canTiles, bool canNotes) =>
        preview && canNotes ? ViewAction.CloseNotes : tiles ? ViewAction.LeaveTiles
        : canTiles ? canNotes ? ViewAction.Choose : ViewAction.Tiles
        : canNotes ? ViewAction.Notes : ViewAction.Nothing;
}
