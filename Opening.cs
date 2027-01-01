namespace Twin;

// What Enter (and "Open" of the quick menu) opens when several items are marked, as File Explorer does. Pure. Tests: tests/OpeningTests.cs.
internal static class Opening
{
    public const int AskAbove = 15;      // more files than this are opened only after a question

    // The marked files, when the cursor is on one of them and there are more; empty = just the item under the cursor, as usual.
    // Only files of the disk: from an archive or online each one would have to be fetched first.
    public static List<Entry> Several(Entry? cursor, IReadOnlyList<Entry> marked, bool onDisk)
    {
        if (!onDisk || cursor is not { IsDir: false } || !marked.Contains(cursor)) return new();
        var files = marked.Where(e => e is { IsDir: false, IsUp: false, IsDrive: false }).ToList();
        return files.Count > 1 ? files : new();
    }
}
