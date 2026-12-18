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
        // Nothing typed changed anything: the items keep their names and go straight into the fixed folder.
        public bool IsPlain(IReadOnlyList<Entry> items) => Dirs.All(d => d.Length == 0) && Names.Select((n, i) => n == items[i].Name).All(x => x);
        public string Path(int i) => Dirs[i].Length == 0 ? Names[i] : Dirs[i] + "\\" + Names[i];
    }

    private static readonly char[] Seps = { '\\', '/' };
    private const string Many = "[Name].[E]";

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

    // `root` is the fixed folder (its name is [F] while there is no folder of its own below it). Problem = what is wrong, Result is then null.
    public static (Result? Result, string? Problem) Resolve(string text, IReadOnlyList<Entry> items, string root)
    {
        var parts = text.Split(Seps);
        var mask = parts[^1];
        var dirs = new List<string>(); var names = new List<string>();
        for (int i = 0; i < items.Count; i++)
        {
            var dir = new List<string>(); string where = root;
            foreach (var raw in parts[..^1])
            {
                var d = RenameMask.Expand(raw, items[i], where, i).Trim();
                if (d.Length == 0) continue;
                if (Bad(d) is { } p) return (null, p);
                dir.Add(d); where = System.IO.Path.Combine(where, d);
            }
            var n = mask.Trim().Length == 0 ? items[i].Name : RenameMask.Expand(mask, items[i], where, i).Trim();
            if (n.Length == 0) return (null, "Empty name");
            if (Bad(n) is { } q) return (null, q);
            dirs.Add(string.Join("\\", dir)); names.Add(n);
        }
        var r = new Result(dirs, names);
        if (Enumerable.Range(0, items.Count).GroupBy(r.Path, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice) return (null, $"\"{twice.Key}\" would be used twice");
        return (r, null);
    }

    private static string? Bad(string part) =>
        part is "." or ".." ? "A name cannot be \"" + part + "\"" : part.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 ? "Invalid characters in name" : null;
}
