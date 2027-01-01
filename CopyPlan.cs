namespace Twin;

// What an F5 / F6 or a paste will do, worked out before anything is touched: which items go to which folder under which names, which engine carries each group
// (the shell, the shell with names of its own, Transfer, or one archive), which folders must be made first, what stays cut on the clipboard after a
// partial paste, and the texts the dialogs and the panel show. Pure, no window, no disk (what a name would meet there is asked through functions).
// FileCommands keeps the dialogs, the progress and the carrying out, as FileRoute does for drops. Tests: tests/CopyPlanTests.cs.
internal static class CopyPlan
{
    // Shell = folder to folder under their own names; ShellAs = folder to folder under other names; Carry = Transfer (an archive or an online service is on one side);
    // Pack = the items become one archive (As ZIP).
    public enum Engine { Shell, ShellAs, Carry, Pack }

    public static Engine EngineFor(bool asZip, bool cloudOrArchive, bool plain) => asZip ? Engine.Pack : cloudOrArchive ? Engine.Carry : plain ? Engine.Shell : Engine.ShellAs;

    // A folder to make below `Root` before the items arrive: online by the service (all parts), on the disk in one go.
    public sealed record Folder(bool Online, string Root, string[] Parts, string Path);

    // `dir` is relative to the other panel's folder ("" = that folder itself); the parts are of one name each.
    public static string FolderIn(string root, string dir, bool online) => dir.Length == 0 ? root : online ? OnlinePath.Join(root, dir) : System.IO.Path.Combine(root, dir);
    public static Folder? Make(string root, string dir, bool online) => dir.Length == 0 ? null : new(online, root, dir.Split('\\'), FolderIn(root, dir, online));

    // One transfer: the items at `At` (their places in the list the user chose from) go to `To` = the folder `Dir` below the root.
    public sealed record Group(string Dir, string To, IReadOnlyList<int> At, List<string> Paths, List<string> Names, bool Plain, Engine Engine, Folder? Make);

    // The folders can differ from item to item ([D] is each one's date): one group for each folder, in the order the folders first appear. `own` = each item's own name;
    // plain = they all keep it and go straight into the root (the shell needs no names then).
    public static List<Group> Groups(IReadOnlyList<string> paths, IReadOnlyList<string> own, IReadOnlyList<string> dirs, IReadOnlyList<string> names, string root, bool toOnline, bool cloudOrArchive) =>
        Enumerable.Range(0, paths.Count).GroupBy(i => dirs[i], StringComparer.OrdinalIgnoreCase).Select(g =>
        {
            var at = g.ToList(); bool plain = g.Key.Length == 0 && at.All(i => names[i] == own[i]);
            return new Group(g.Key, FolderIn(root, g.Key, toOnline), at, at.Select(i => paths[i]).ToList(), at.Select(i => names[i]).ToList(), plain, EngineFor(false, cloudOrArchive, plain), Make(root, g.Key, toOnline));
        }).ToList();

    // As ZIP: the archive is `rel` below the root. On a disk it goes next to the others in its folder (never overwriting: FreeName); elsewhere it is made in a temporary
    // folder and carried (into the root, or the folder `Dir` of an online drive).
    public sealed record ZipTarget(string Dir, string Name, string Into, Folder? Make);
    public static ZipTarget AsZip(string root, string rel, bool toDisk, bool toOnline)
    {
        string dir = System.IO.Path.GetDirectoryName(rel) ?? "", name = System.IO.Path.GetFileName(rel);
        return toDisk ? new(dir, name, System.IO.Path.Combine(root, dir), new(false, root, dir.Length == 0 ? Array.Empty<string>() : dir.Split('\\'), System.IO.Path.Combine(root, dir)))
            : new(dir, name, FolderIn(root, dir, toOnline), Make(root, dir, toOnline));
    }

    // ---- folder to folder ----------------------------------------------------------------------------------------------
    // Search results can hold a folder and things inside it: those go with the folder.
    public static List<string> Outermost(IReadOnlyList<string> paths)
    {
        var all = paths.Select(p => p.TrimEnd('\\')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return paths.Where(p => { for (var d = System.IO.Path.GetDirectoryName(p.TrimEnd('\\')); d != null; d = System.IO.Path.GetDirectoryName(d)) if (all.Contains(d)) return false; return true; }).ToList();
    }

    // Search results can share a name: the first of a name goes with the others in one go, each further one arrives as "name (2).ext" (the first free name, asked
    // of the folder through `taken`). From the order of `from`.
    public static (List<string> First, List<(string From, string Name)> Again) ShellBatches(IEnumerable<string> from, Func<string, bool> isDir, Func<string, bool> taken)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var first = new List<string>(); var again = new List<string>();
        foreach (var p in from) (names.Add(OnlinePath.Leaf(p)) ? first : again).Add(p);
        var renamed = new List<(string, string)>();
        foreach (var p in again)
        {
            var name = Transfer.FreeName(OnlinePath.Leaf(p), isDir(p), n => names.Contains(n) || taken(n)); names.Add(name); renamed.Add((p, name));
        }
        return (first, renamed);
    }

    // Under names of their own: the ones that keep theirs go together (Keep); a move leaves out what lies inside another moved item.
    public static (List<string> Keep, List<(string From, string Name)> Other) ShellNames(IReadOnlyList<string> from, IReadOnlyList<string> names, bool move)
    {
        var keep = new List<string>(); var other = new List<(string From, string Name)>();
        for (int i = 0; i < from.Count; i++) { if (names[i] == OnlinePath.Leaf(from[i])) keep.Add(from[i]); else other.Add((from[i], names[i])); }
        if (move) { var outer = Outermost(from).ToHashSet(StringComparer.OrdinalIgnoreCase); keep = keep.Where(outer.Contains).ToList(); other = other.Where(o => outer.Contains(o.From)).ToList(); }
        return (keep, other);
    }

    // An existing folder is not merged into under another name; nor is a folder put over a file of that name.
    public static bool NameTaken(bool targetIsDir, bool targetExists, bool sourceIsDir) => targetIsDir || sourceIsDir && targetExists;

    // ---- paste -------------------------------------------------------------------------------------------------------------
    // Pasting or dropping into the folder an online item is already in copies it next to itself (the service does it); only an online service does that here.
    public static (List<OnlineItem> Duplicates, List<OnlineItem> Others) NextToOriginal(IEnumerable<OnlineItem> items, string to, bool move)
    {
        var (same, rest) = FileRoute.Split(items, i => i.Path, to, move);
        rest.AddRange(same.Where(s => !OnlinePath.Is(s.Path))); same.RemoveAll(s => !OnlinePath.Is(s.Path));
        return (same, rest);
    }

    // Does the paste go through Transfer (an archive or an online service is the place, or the clipboard holds online items) or the shell?
    public static bool PasteCarried(bool placeIsOnline, bool placeIsZip, bool clipHoldsOnline) => placeIsOnline || placeIsZip || clipHoldsOnline;

    // Why virtual files (Clip.HasVirtual) cannot be pasted here; null = they can. Windows makes them, and only in a folder of the disk.
    public static string? NoVirtualPaste(LocationKind place, bool favorites) => place == LocationKind.Folder && !favorites ? null : "These files are not on the disk yet. Paste them into a folder first";

    // What stays cut on the clipboard after a paste: what was not done (the shell said so: everything not there any more is done, the rest stays); nothing = clear it.
    public static List<string> StillCutAfterShell(bool all, IEnumerable<string> clip, Func<string, bool> exists) => all ? new() : clip.Where(exists).ToList();
    public static List<string> StillCutAfterTransfer(Transfer.Result r) => r.Left.Select(i => i.Path).ToList();

    // ---- what is said --------------------------------------------------------------------------------------------------------
    // "name - Copy.ext", then "name - Copy (2).ext"… (like Explorer): the first one that is free. A folder, and a name that is all ending (".gitignore"), take it at the end.
    public static string CopyName(string leaf, bool isDir, Func<string, bool> taken)
    {
        int dot = isDir ? -1 : leaf.LastIndexOf('.');
        string stem = dot > 0 ? leaf[..dot] : leaf, ext = dot > 0 ? leaf[dot..] : "";
        for (int n = 1; ; n++)
            if ($"{stem} - Copy{(n > 1 ? $" ({n})" : "")}{ext}" is var name && !taken(name)) return name;
    }

    public static string Names(IReadOnlyList<Entry> items)
    {
        var names = string.Join("\n", items.Take(6).Select(i => (i.IsDir ? "▸ " : "   ") + i.Name));
        return items.Count > 6 ? names + $"\n… and {items.Count - 6} more" : names;
    }

    public static string Count(IReadOnlyList<Entry> items) => items.Count == 1 ? "this item" : items.Count + " items";

    // The question when files would be overwritten (`question`: what was asked about the whole transfer, may be null).
    public static string ClashQuestion(IReadOnlyList<string> clash, string? question) =>
        (question == null ? "" : question + "\n\n") + (clash.Count == 1 ? "This file already exists there:" : $"{clash.Count} files already exist there:") + "\n\n"
        + string.Join("\n", clash.Take(6).Select(c => "   " + c)) + (clash.Count > 6 ? $"\n… and {clash.Count - 6} more" : "");

    public static string Problems(IReadOnlyList<(string Name, string Problem)> failed) =>
        $"{failed.Count} item(s) had a problem:\n\n" + string.Join("\n", failed.Take(8).Select(x => $"   {x.Name}: {x.Problem}")) + (failed.Count > 8 ? $"\n… and {failed.Count - 8} more" : "");

    // What came of a transfer with "Skip existing".
    public static string Summary(bool move, int done, int skipped, int renamed, int failed = 0, int left = 0, bool cancelled = false)
    {
        static string N(int n) => n.ToString("N0");
        return (cancelled ? "Cancelled: " : "") + $"{N(done)} {(move ? "moved" : "copied")}, {N(skipped)} skipped (already there)" + (renamed > 0 ? $", {N(renamed)} under a numbered name" : "")
            + (failed > 0 ? $", {N(failed)} failed" : "") + (left > 0 ? $", {N(left)} left" : "");
    }

    public static string Question(bool move, IReadOnlyList<Entry> items) => $"{(move ? "Move" : "Copy")} {Count(items)} to the other panel:";
    public static string Copied(int n) => $"{n} item(s) copied";
    public static string OnClipboard(bool cut, int n, string? fromOnline) => $"{(cut ? "Cut" : "Copied")} {n} item(s)" + (fromOnline == null ? "" : " from " + fromOnline);
}
