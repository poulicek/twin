namespace Twin;

// The search for duplicate files: what typed text asks for it, and the rules of its groups (Entry.Group: files with the same contents have the same number, 0 = none):
// how they are ordered, which copy stays, which files have no copy any more, what the status line says. Pure; the comparing is DuplicateFinder.
// Tests: tests/DuplicatesTests.cs.
internal static class Duplicates
{
    public const string Query = "duplicates:";      // (no name can have a ":"); what follows limits the files by name: "duplicates: *.jpg"
    public const string Label = "Duplicate files";
    public const string Refusal = "Duplicate files are looked for in a folder on a disk";
    public const string OnlyThere = "Only in the results of Duplicate files";

    public static bool Is(string text) => text.TrimStart().StartsWith(Query, StringComparison.OrdinalIgnoreCase);
    public static string Names(string text) => text.TrimStart()[Query.Length..].Trim();      // "" = all files

    // The bytes that are free again when one file of each group stays.
    private static long Waste(IReadOnlyCollection<Entry> group) => group.First().Size * (group.Count - 1);

    // When a copy came to be: a copied file keeps the time of its change and gets a new time of creation, other tools do the opposite.
    private static DateTime Made(Entry e) => e.Created == default || e.Time < e.Created ? e.Time : e.Created;

    // The first one is the one that stays: the oldest; of the same age the shorter name ("photo.jpg" before "photo (1).jpg"), then the shorter path.
    public static int ByAge(Entry a, Entry b)
    {
        int r = Made(a).CompareTo(Made(b));
        if (r == 0) r = a.Name.Length.CompareTo(b.Name.Length);
        if (r == 0) r = (a.Folder?.Length ?? 0).CompareTo(b.Folder?.Length ?? 0);
        if (r == 0) r = string.Compare(a.Folder, b.Folder, StringComparison.OrdinalIgnoreCase);
        return r != 0 ? r : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
    }

    // Groups stay together in every order of the list. The list's own order: the group with the most to free first, its oldest file first. Any other: `sorted`
    // is in that order, and a group stands where its first file does.
    public static void Arrange(List<Entry> sorted, bool own)
    {
        var groups = new Dictionary<int, List<Entry>>(); var order = new List<List<Entry>>(); var rest = new List<Entry>();
        foreach (var e in sorted)
        {
            if (e.Group == 0) { rest.Add(e); continue; }
            if (!groups.TryGetValue(e.Group, out var g)) { groups[e.Group] = g = new(); order.Add(g); }
            g.Add(e);
        }
        if (order.Count == 0) return;
        if (own)
        {
            foreach (var g in order) g.Sort(ByAge);
            order = order.OrderByDescending(Waste).ThenBy(g => g[0].Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(g => g[0].Group).ToList();
        }
        sorted.Clear(); sorted.AddRange(rest);
        foreach (var g in order) sorted.AddRange(g);
    }

    // All but the oldest of each group. there = the file is on the disk as it was when it was compared: one that is gone or has changed is neither marked nor
    // the one that stays, so a copy of everything marked is left.
    public static HashSet<Entry> Extra(IEnumerable<Entry> files, Func<Entry, bool> there)
    {
        var extra = new HashSet<Entry>();
        foreach (var g in files.Where(e => e.Group != 0).GroupBy(e => e.Group))
        {
            var left = g.Where(there).ToList(); left.Sort(ByAge);
            extra.UnionWith(left.Skip(1));
        }
        return extra;
    }

    // Which of the files to be deleted may go: nothing of a group of which no other copy is there any more, and no file that has changed since.
    public static List<Entry> Deletable(IEnumerable<Entry> files, IReadOnlyCollection<Entry> wanted, Func<Entry, bool> there)
    {
        var want = wanted.ToHashSet(); var stays = files.Where(e => !want.Contains(e) && there(e)).Select(e => e.Group).ToHashSet();
        return wanted.Where(e => stays.Contains(e.Group) && there(e)).ToList();
    }

    // Files whose copies are all gone.
    public static HashSet<Entry> Lone(IEnumerable<Entry> files) => files.Where(e => e.Group != 0).GroupBy(e => e.Group).Where(g => g.Count() == 1).Select(g => g.First()).ToHashSet();

    // working = how far the comparing is (null = it is finished).
    public static string Status(IReadOnlyCollection<Entry> files, string? working, int skipped, int unread)
    {
        static string N(long n, string one, string? more = null) => $"{n:N0} {(n == 1 ? one : more ?? one + "s")}";
        var groups = files.Where(e => e.Group != 0).GroupBy(e => e.Group).Select(g => g.ToList()).ToList();
        var marked = files.Where(e => e.Sel).ToList();
        string s = marked.Count > 0 ? $"{marked.Count:N0} of {N(files.Count, "file")} marked · {Native.FormatSize(marked.Sum(e => e.Size))} · {N(groups.Count, "group")}"
            : groups.Count > 0 ? $"{N(groups.Count, "group")} of {N(files.Count, "file")} · {Native.FormatSize(groups.Sum(g => Waste(g)))} in extra copies"
            : working == null ? "No duplicate files" : "";
        if (working != null) s = working + (s.Length > 0 ? " · " + s : "");
        if (skipped > 0) s += $" · {N(skipped, "online-only file")} skipped";
        if (unread > 0) s += $" · {N(unread, "file")} could not be read";
        if (working == null && groups.Count > 0 && marked.Count == 0) s += $" · {Commands.Key(Cmd.MarkCopies)} marks them";
        return s;
    }
}
