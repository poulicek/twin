namespace Twin;

// "Skip existing": what it means that a file is there already, and the name one gets that is not. Same name and same content: skipped. Same name, other content: the first free
// numbered name, so nothing is overwritten and nothing is lost. SkipCopy carries it out between folders, Transfer with archives and online services. Tests: tests/SkipExistingTests.cs.
internal static class SkipExisting
{
    public readonly record struct Fate(string Name, bool Skip, bool Renamed);

    // `taken` = something of that name is there, `same` = it is a file with the same content. A copy that arrived under a number before is found too, also with the
    // numbers other programs give ("a_1.jpg"): the second time nothing arrives again.
    public static Fate Of(string name, Func<string, bool> taken, Func<string, bool> same)
    {
        if (!taken(name)) return new(name, false, false);
        if (same(name)) return new(name, true, false);
        int dot = name.LastIndexOf('.');
        string stem = dot > 0 ? name[..dot] : name, ext = dot > 0 ? name[dot..] : "";
        for (int i = 1; $"{stem}_{i}{ext}" is var n && taken(n); i++) if (same(n)) return new(n, true, false);
        for (int i = 2; ; i++)
        {
            var n = $"{stem} ({i}){ext}";
            if (!taken(n)) return new(n, false, true);
            if (same(n)) return new(n, true, false);
        }
    }

    // How many of these would arrive, told by name and size alone (nothing is read). `there` = the files of a folder with their sizes. Two of one name in the same transfer both count:
    // whether they are the same is seen only when they are compared. Null = it took too long.
    public static int? CountNew(IEnumerable<(string Dir, string Name, long Size)> files, Func<string, IReadOnlyDictionary<string, long>> there, Func<bool> stop)
    {
        int fresh = 0; var folders = new Dictionary<string, (IReadOnlyDictionary<string, long> There, HashSet<string> Added)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (dir, name, size) in files)
        {
            if (stop()) return null;
            if (!folders.TryGetValue(dir, out var f)) folders[dir] = f = (there(dir), new(StringComparer.OrdinalIgnoreCase));
            var fate = Of(name, n => f.There.ContainsKey(n) || f.Added.Contains(n), n => f.There.TryGetValue(n, out var s) && s == size);
            if (fate.Skip) continue;
            f.Added.Add(fate.Name); fresh++;
        }
        return fresh;
    }

    // ---- two files on the disk ----
    private const int Samples = 8, Sample = 4096;

    // The size and eight samples from the start to the end (all of a file up to 32 KB). A file that is only online is never read, that would download it: there the size decides.
    public static bool Same(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        FileInfo x = new(a), y = new(b);
        if (!x.Exists || !y.Exists || x.Length != y.Length) return false;
        if (x.Length == 0 || NotRead(x.Attributes) || NotRead(y.Attributes)) return true;
        using FileStream f = Open(a), g = Open(b);
        byte[] p = new byte[Sample], q = new byte[Sample];
        for (int i = 0; i < Samples; i++)
        {
            f.Position = g.Position = Math.Max(0, x.Length - Sample) * i / (Samples - 1);
            int n = f.ReadAtLeast(p, Sample, false);
            if (n != g.ReadAtLeast(q, Sample, false) || !p.AsSpan(0, n).SequenceEqual(q.AsSpan(0, n))) return false;
        }
        return true;
    }

    private static bool NotRead(FileAttributes a) => CloudRule.OnlineOnly(a) || CloudRule.SlowStorage(a);
    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
}
