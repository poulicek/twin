namespace Twin;

// The large thumbnail (F3): which items it shows and where its arrows lead. Pure; PaneView.Full carries it out. Tests: tests/FullViewTests.cs.
internal static class FullView
{
    // A file whose thumbnail may be asked for (Thumbnails.Offers): not in an archive (there is no file), never one that reading would fetch.
    public static bool Takes(Entry? e, PaneLocation at, string? path = null, Thumbnails? thumbnails = null) =>
        e is { IsUp: false, IsDir: false, IsDrive: false, IsNew: false } && at.Kind is LocationKind.Folder or LocationKind.Online or LocationKind.ThisPc
        && (thumbnails ?? Thumbnails.Shared).Offers(e, path ?? System.IO.Path.Combine(at.Path, e.Name));

    // The neighbour in the list when it is shown too, else where it was: the view never jumps over other items.
    public static int Step(IReadOnlyList<Entry> items, int at, int by, Func<Entry, bool> takes) =>
        at + by >= 0 && at + by < items.Count && takes(items[at + by]) ? at + by : at;
}
