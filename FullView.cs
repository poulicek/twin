namespace Twin;

// What F3 shows of an item.
internal enum FullKind { None, Picture, Text }

// The large view (F3: a thumbnail, or the text of a text or Markdown file): which items it shows and where its arrows lead. Pure; PaneView.Full carries it out. Tests: tests/FullViewTests.cs.
internal static class FullView
{
    // The text of a file that is read for it (TextFile.Offers), else a thumbnail that may be asked for (Thumbnails.Offers). Nothing in an archive (there is
    // no file), never a file that reading would fetch. A further kind of view is added here.
    public static FullKind KindOf(Entry? e, PaneLocation at, string? path = null, Thumbnails? thumbnails = null)
    {
        if (e is not { IsUp: false, IsDir: false, IsDrive: false, IsNew: false } || at.Kind is not (LocationKind.Folder or LocationKind.Online or LocationKind.ThisPc)) return FullKind.None;
        var p = path ?? System.IO.Path.Combine(at.Path, e.Name);
        return TextFile.Offers(e, p) ? FullKind.Text : (thumbnails ?? Thumbnails.Shared).Offers(e, p) ? FullKind.Picture : FullKind.None;
    }

    public static bool Takes(Entry? e, PaneLocation at, string? path = null, Thumbnails? thumbnails = null) => KindOf(e, at, path, thumbnails) != FullKind.None;

    // The next item that way (by = 1 or -1) that is shown, over those that are not; where it was when there is none up to the end of the list.
    public static int Step(IReadOnlyList<Entry> items, int at, int by, Func<Entry, bool> takes)
    {
        for (int i = at + by; i >= 0 && i < items.Count; i += by)
            if (takes(items[i])) return i;
        return at;
    }
}
