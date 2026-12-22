namespace Twin;

// The full-pane picture (F3): which items it shows and where its arrows lead. Pure; PaneView.Full carries it out. Tests: tests/FullViewTests.cs.
internal static class FullView
{
    // A picture whose thumbnail may be asked for: not in an archive (there is no file), not a video, never a file that reading would fetch (Thumbnails.Can).
    public static bool Takes(Entry? e, PaneLocation at, string? path = null) =>
        e is { IsUp: false, IsDrive: false, IsNew: false } && at.Kind is LocationKind.Folder or LocationKind.Online or LocationKind.ThisPc && Media.Is(e) && !Media.IsVideo(e)
        && Thumbnails.Shared.Can(e, path ?? System.IO.Path.Combine(at.Path, e.Name), Use.Full);

    // The neighbour in the list when it is shown too, else where it was: the view never jumps over other items.
    public static int Step(IReadOnlyList<Entry> items, int at, int by, Func<Entry, bool> takes) =>
        at + by >= 0 && at + by < items.Count && takes(items[at + by]) ? at + by : at;
}
