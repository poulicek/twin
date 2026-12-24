namespace Twin;

// What the F3 view shows of an item: Empty = nothing (a folder, a file of another kind: a button opens it); New = the way up ("..") and the row of Notes that offers one, where a new text file is offered.
internal enum FullKind { Empty, Picture, Text, New }

// The large view (F3: a thumbnail, or the text of a text or Markdown file): what it shows of an item and where it opens. Pure; PaneView.Full carries it out. Tests: tests/FullViewTests.cs.
internal static class FullView
{
    // The text of a file that is read for it (TextFile.Offers), else a thumbnail that may be asked for (Thumbnails.Offers), else Empty (also a file that
    // reading would fetch). Nothing in an archive (there is no file). A further kind of view is added here.
    public static FullKind KindOf(Entry e, PaneLocation at, string? path = null, Thumbnails? thumbnails = null)
    {
        if (e.IsUp || e.IsAdd) return at.Kind is LocationKind.Folder or LocationKind.Online ? FullKind.New : FullKind.Empty;
        if (e is not { IsUp: false, IsDir: false, IsDrive: false, IsNew: false } || at.Kind is not (LocationKind.Folder or LocationKind.Online or LocationKind.ThisPc)) return FullKind.Empty;
        var p = path ?? System.IO.Path.Combine(at.Path, e.Name);
        return TextFile.Offers(e, p) ? FullKind.Text : (thumbnails ?? Thumbnails.Shared).Offers(e, p) ? FullKind.Picture : FullKind.Empty;
    }

    // Is there something to show (or to offer: a new text file).
    public static bool Opens(FullKind kind) => kind != FullKind.Empty;
}
