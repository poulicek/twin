namespace Twin;

// The large view (F3: a thumbnail, or the text of a text or Markdown file): which items it shows and where its arrows lead. Pure; PaneView.Full carries it out. Tests: tests/FullViewTests.cs.
internal static class FullView
{
    // A file whose text is read (TextPreview.Offers) or whose thumbnail may be asked for (Thumbnails.Offers): not in an archive (there is no file), never one that reading would fetch.
    public static bool Takes(Entry? e, PaneLocation at, string? path = null, Thumbnails? thumbnails = null) =>
        e is { IsUp: false, IsDir: false, IsDrive: false, IsNew: false } && at.Kind is LocationKind.Folder or LocationKind.Online or LocationKind.ThisPc
        && (path ?? System.IO.Path.Combine(at.Path, e.Name)) is var p && (TextPreview.Offers(e, p) || (thumbnails ?? Thumbnails.Shared).Offers(e, p));

    // The next item that way (by = 1 or -1) that is shown, over those that are not; where it was when there is none up to the end of the list.
    public static int Step(IReadOnlyList<Entry> items, int at, int by, Func<Entry, bool> takes)
    {
        for (int i = at + by; i >= 0 && i < items.Count; i += by)
            if (takes(items[i])) return i;
        return at;
    }
}
