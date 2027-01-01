namespace Twin;

// Copy / Move (F5 / F6): where the items go and under which names, from the text typed after the fixed folder (the other panel's):
// "Photos\[D:yyyyMMdd]\[Name] [C:2].[E]". The last part is the name (a mask, as in renaming), the parts before it are folders below the
// fixed one (made when missing). Both are worked out for every item with that item as the reference: its date, its name, its number in
// the order. Nothing can lead out of the fixed folder.
internal static class TransferName
{
    // Dirs[i] / Names[i]: where item i goes below the fixed folder ("" = straight into it) and its name there.
    public sealed record Result(List<string> Dirs, List<string> Names)
    {
        // "Copy as ZIP": the one archive that holds the items, below the fixed folder ("dirs\name.zip"); Dirs / Names are then empty.
        public string? Zip { get; init; }
        // Nothing typed changed anything: the items keep their names and go straight into the fixed folder.
        public bool IsPlain(IReadOnlyList<Entry> items) => Dirs.All(d => d.Length == 0) && Names.Select((n, i) => n == items[i].Name).All(x => x);
        public string Path(int i) => Dirs[i].Length == 0 ? Names[i] : Dirs[i] + "\\" + Names[i];
    }

    private static readonly char[] Seps = { '\\', '/' };
    public const string Many = "[Name].[E]";

    // What the field starts with: the name of the one item, or a mask that keeps the names of several.
    public static string Default(IReadOnlyList<Entry> items) => items.Count == 1 ? items[0].Name : Many;
    // ... and what is selected of it, to be typed over: the name without its extension
    public static (int Start, int Length) Selection(IReadOnlyList<Entry> items) => (0, items.Count == 1 ? (items[0].IsDir ? items[0].Name.Length : items[0].Stem.Length) : Many.Length);

    // The part of the text the caret is in: [Start, End) between the separators; Last = the name.
    public static (int Start, int End, bool Last) Segment(string text, int caret)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        int start = caret == 0 ? 0 : text.LastIndexOfAny(Seps, caret - 1) + 1;
        int end = text.IndexOfAny(Seps, caret) is var e and >= 0 ? e : text.Length;
        return (start, end, end == text.Length);
    }

    // twice = items may come to the same path ("Skip existing" numbers the second one, or leaves it out).
    // `root` is the fixed folder (its name is [F] while there is no folder of its own below it). Problem = what is wrong, Result is then null.
    public static (Result? Result, string? Problem) Resolve(string text, IReadOnlyList<Entry> items, string root, DateTime? now = null, bool twice = false)
    {
        var parts = text.Split(Seps);
        var mask = parts[^1];
        var dirs = new List<string>(); var names = new List<string>();
        for (int i = 0; i < items.Count; i++)
        {
            var (dir, where, problem) = Folders(parts[..^1], items[i], root, i, now);
            if (problem != null) return (null, problem);
            var n = mask.Trim().Length == 0 ? items[i].Name : RenameMask.Expand(mask, items[i], where, i, now).Trim();
            if (n.Length == 0) return (null, "Empty name");
            if (Bad(n) is { } q) return (null, q);
            dirs.Add(string.Join("\\", dir)); names.Add(n);
        }
        var r = new Result(dirs, names);
        if (!twice && Enumerable.Range(0, items.Count).GroupBy(r.Path, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } two) return (null, $"\"{two.Key}\" would be used twice");
        return (r, null);
    }

    // ---- as a ZIP -------------------------------------------------------------------------------------------------
    // The archive's name when the field was left as it started: that of the one item, else that of the folder the items are in.
    public static string ZipDefault(IReadOnlyList<Entry> items, string zipBase)
    {
        string n = items.Count == 1 ? (items[0].IsDir ? items[0].Name : items[0].Stem) : zipBase.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? zipBase[..^4] : zipBase;      // (items of an archive: not "pack.zip.zip")
        return string.IsNullOrWhiteSpace(n) ? "Archive" : n;
    }

    // "Copy as ZIP": the text is the archive's path below the fixed folder (folders, then the name; ".zip" is added when missing; the item's own
    // ending is dropped, since the field starts with the item's name). Worked out with the first item as the reference. Path = "dirs\name.zip".
    public static (string? Path, string? Problem) ResolveZip(string text, IReadOnlyList<Entry> items, string root, string zipBase, DateTime? now = null)
    {
        if (items.Count == 0) return (null, "Nothing to pack");
        var parts = text == Default(items) ? new[] { ZipDefault(items, zipBase) } : text.Split(Seps);
        var (dir, where, problem) = Folders(parts[..^1], items[0], root, 0, now);
        if (problem != null) return (null, problem);
        var mask = parts[^1];
        var n = mask.Trim().Length == 0 ? ZipDefault(items, zipBase) : RenameMask.Expand(mask, items[0], where, 0, now).Trim();
        if (items.Count == 1 && !items[0].IsDir && items[0].Ext.Length > 0 && n.EndsWith("." + items[0].Ext, StringComparison.OrdinalIgnoreCase)) n = n[..^(items[0].Ext.Length + 1)];
        if (n.Length == 0) return (null, "Empty name");
        if (!n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) n += ".zip";
        if (Bad(n) is { } q) return (null, q);
        return (string.Join("\\", dir.Append(n)), null);
    }

    // The folder parts worked out for one item: the ones that are left (empty ones drop out), the folder they lead to, or what is wrong.
    private static (List<string> Dir, string Where, string? Problem) Folders(string[] parts, Entry item, string root, int index, DateTime? now)
    {
        var dir = new List<string>(); string where = root;
        foreach (var raw in parts)
        {
            var d = RenameMask.Expand(raw, item, where, index, now).Trim();
            if (d.Length == 0) continue;
            if (Bad(d) is { } p) return (dir, where, p);
            dir.Add(d); where = System.IO.Path.Combine(where, d);
        }
        return (dir, where, null);
    }

    private static string? Bad(string part) =>
        part is "." or ".." ? "A name cannot be \"" + part + "\"" : part.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 ? "Invalid characters in name" : null;
}
