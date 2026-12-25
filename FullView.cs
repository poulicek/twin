namespace Twin;

// What the F3 view shows of an item: Empty = nothing (a folder, a file of another kind: a button opens it); New = the row of Notes that offers one, where a new text file is offered.
internal enum FullKind { Empty, Picture, Text, New }

// The large view (F3: a thumbnail, or the text of a text or Markdown file): what it shows of an item and where it opens. Pure; PaneView.Full carries it out. Tests: tests/FullViewTests.cs.
internal static class FullView
{
    // The text of a file that is read for it (TextFile.Offers), else a thumbnail that may be asked for (Thumbnails.Offers), else Empty (also a file that
    // reading would fetch). A file in an archive is shown from a copy, up to ArchivePreview.MaxCopy. A further kind of view is added here.
    public static FullKind KindOf(Entry e, PaneLocation at, string? path = null, Thumbnails? thumbnails = null)
    {
        if (e.IsAdd) return at.TakesNewText ? FullKind.New : FullKind.Empty;
        if (!Asked(e, at)) return FullKind.Empty;
        if (IsText(e, at)) return FullKind.Text;
        var p = path ?? System.IO.Path.Combine(at.Path, e.Name);
        return (thumbnails ?? Thumbnails.Shared).Offers(e, p) ? FullKind.Picture : FullKind.Empty;
    }

    // KindOf(...) == Text, without asking Windows for a thumbnail handler (the registry, for every kind of file): cheap enough for every item of a large folder.
    public static bool IsText(Entry e, PaneLocation at) => Asked(e, at) && TextFile.Offers(e, e.Name);

    private static bool Asked(Entry e, PaneLocation at) =>
        e is { IsUp: false, IsDir: false, IsDrive: false, IsNew: false, IsAdd: false } && at.Kind is (LocationKind.Folder or LocationKind.Online or LocationKind.ThisPc or LocationKind.Zip);

    // Is there something to show (or to offer: a new text file).
    public static bool Opens(FullKind kind) => kind != FullKind.Empty;
}
