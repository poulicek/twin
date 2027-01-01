namespace Twin;

// The import of photos and videos from a card: where they go (the folders used last, the first one again), what is wrong with a folder, and what is kept of the last import.
// Pure but for There; the values are in Settings (ImportTo, ImportName, ImportSkip, ImportOffer). Tests: tests/ImportPresetTests.cs.
internal static class ImportPreset
{
    public const int Most = 8;

    public static void Record(List<string> used, string to) { Forget(used, to); used.Insert(0, Plain(to)); if (used.Count > Most) used.RemoveRange(Most, used.Count - Most); }
    public static void Forget(List<string> used, string to) => used.RemoveAll(u => Same(u, to));

    // What an import that was started leaves behind. A name only the filter asked for is not one for the next card.
    public static void Keep(Settings s, string to, string name, bool skip) { Record(s.ImportTo, to); s.ImportName = name; s.ImportSkip = skip; }

    public static string Name(Settings s) => s.ImportName.Trim() is { Length: > 0 } n ? n : TransferFilter.MediaName;

    // Offered below the field: the folders used last and Pictures, without the one that is in it; what is typed narrows them (nothing typed yet, or one of them: all).
    public static List<string> Rows(IReadOnlyList<string> used, string? pictures, string text)
    {
        var all = used.Concat(pictures is { Length: > 0 } && !used.Any(u => Same(u, pictures)) ? [pictures] : Array.Empty<string>()).ToList();
        if (text.Trim().Length == 0) return all;
        return all.Any(a => Same(a, text)) ? all.Where(a => !Same(a, text)).ToList() : all.Where(a => a.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
    }

    // null = the files can go there. The folder is never made: a drive that is away would otherwise get a folder of its name somewhere else, or the typing error one of its own.
    public static string? Problem(string to, string card, Func<string, bool> exists)
    {
        to = Plain(to);
        if (to.Length == 0) return "Choose a folder";
        if (!Path.IsPathFullyQualified(to) || PaneLocation.Of(to).Kind != LocationKind.Folder) return "Not a folder on a disk";
        if (FileRoute.Nested(card, to)) return "On the card itself";
        return exists(to) ? null : "Folder not found";
    }

    // Which panel shows what was imported: one that is in that folder already, else the other one as for any copy, unless it shows the card.
    public static bool InOther(string active, string other, string card, string to)
    {
        if (Within(active, to)) return false;
        return Within(other, to) || Within(active, card) || !Within(other, card);
    }
    private static bool Within(string path, string dir) => (Plain(path).TrimEnd('\\') + "\\").StartsWith(Plain(dir).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    // Copied by Windows, which does not tell what arrived: the files that are there in full. Reads the disk.
    public static List<string> There(IEnumerable<(string Path, long Size)> meant) =>
        meant.Where(m => new FileInfo(m.Path) is { Exists: true } f && f.Length == m.Size).Select(m => m.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public static string Plain(string path) { path = path.Trim().Trim('"').Replace('/', '\\'); return path.Length > 3 ? path.TrimEnd('\\') : path; }
    private static bool Same(string a, string b) => Plain(a).TrimEnd('\\').Equals(Plain(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
}
