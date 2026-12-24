namespace Twin;

// What the button right of the address bar does: it switches the panel to another view (tiles, the enlarged preview) and back. Nothing = there is no button;
// Choose = both views fit here and a menu asks. A view that is on is left first. Pure; PaneView carries it out. Tests: tests/ViewSwitchTests.cs.
internal enum ViewAction { Nothing, Tiles, LeaveTiles, Preview, ClosePreview, Choose }

internal static class ViewSwitch
{
    public static ViewAction For(bool tiles, bool preview, bool canTiles, bool canPreview) =>
        preview ? ViewAction.ClosePreview : tiles ? ViewAction.LeaveTiles
        : canTiles ? canPreview ? ViewAction.Choose : ViewAction.Tiles
        : canPreview ? ViewAction.Preview : ViewAction.Nothing;
}
