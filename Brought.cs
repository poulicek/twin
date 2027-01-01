namespace Twin;

// What a transfer with a filter (F5 / F6 on "..", an import) brought, shown after it as results in the folder it went to (SearchQuery.Brought, PaneView.ShowBrought).
// Word = "Copied", "Moved" or "Imported": what the box says then; another text there is an ordinary search. Files = their full paths, all somewhere below that folder.
// Tests: tests/BroughtTests.cs.
internal sealed class Brought(string word, IReadOnlyList<string> files)
{
    public string Word => word;
    public IReadOnlyList<string> Files => files;
    public bool OnlyMedia { get; } = files.Count > 0 && files.All(Media.Is);      // pictures and videos and nothing else: shown as tiles

    // Which panel shows them: one that is in that folder already, else the other one as for any copy, unless it shows where they came from.
    public static bool InOther(string active, string other, string from, string to)
    {
        if (Within(active, to)) return false;
        return Within(other, to) || Within(active, from) || !Within(other, from);
    }
    private static bool Within(string path, string dir) => (path.TrimEnd('\\') + "\\").StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    // Copied by Windows, which does not tell what arrived: the files that are there in full. Reads the disk.
    public static List<string> There(IEnumerable<(string Path, long Size)> meant) =>
        meant.Where(m => new FileInfo(m.Path) is { Exists: true } f && f.Length == m.Size).Select(m => m.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    // The files by their folder relative to `root` ("" = the root itself).
    public Dictionary<string, HashSet<string>> ByFolder(string root)
    {
        int skip = root.TrimEnd('\\').Length + 1;
        return files.Where(f => f.Length > skip).Select(f => f[skip..]).GroupBy(f => f[..Math.Max(0, f.LastIndexOf('\\'))], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(f => f[(f.LastIndexOf('\\') + 1)..]).ToHashSet(StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
    }
}
