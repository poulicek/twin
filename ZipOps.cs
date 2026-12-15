using System.IO.Compression;

namespace Twin;

// ZIP archives as folders. A path inside an archive is the archive's path plus the inner path: "C:\a\b.zip\docs\x" (the
// archive file is the "drive", inner folders use '\' on screen and '/' inside the archive).
internal static class ZipPath
{
    // "C:\a\b.zip\x\y" -> ("C:\a\b.zip", "x/y"); null when no part of the path is an existing .zip file.
    public static (string Zip, string Inner)? Split(string path)
    {
        if (path.Length < 5) return null;
        int i = 0;
        while ((i = path.IndexOf(".zip", i, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            int end = i + 4;
            if (end == path.Length || path[end] == '\\')
            {
                var z = path[..end];
                try { if (File.Exists(z)) return (z, path[end..].Trim('\\').Replace('\\', '/')); } catch { }
            }
            i = end;
        }
        return null;
    }
}

internal static class ZipOps
{
    private static string N(ZipArchiveEntry e) => e.FullName.Replace('\\', '/');      // some tools write backslashes

    // Mark of the Web: a downloaded archive carries a Zone.Identifier stream; files extracted from it get the same stream
    // (like Explorer does), so SmartScreen and Office Protected View still treat them as coming from the internet.
    private static string? Zone(string zip)
    {
        try { var ads = zip + ":Zone.Identifier"; return File.Exists(ads) ? File.ReadAllText(ads) : null; } catch { return null; }
    }

    private static void Put(ZipArchiveEntry en, string target, string? zone)
    {
        en.ExtractToFile(target, true);
        if (zone != null) try { File.WriteAllText(target + ":Zone.Identifier", zone); } catch { }
    }
    // Entries of one folder inside the archive (folders are implied by the entry names).
    public static List<Entry> Read(string zip, string inner, System.Text.RegularExpressions.Regex? filter)
    {
        var list = new List<Entry>();
        using var za = ZipFile.OpenRead(zip);
        string prefix = inner.Length == 0 ? "" : inner + "/";
        var dirs = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        foreach (var en in za.Entries)
        {
            var full = N(en);
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var rest = full[prefix.Length..];
            if (rest.Length == 0) continue;
            int s = rest.IndexOf('/');
            if (s >= 0)
            {
                var dn = rest[..s];
                if (dn.Length > 0 && !dirs.ContainsKey(dn)) dirs[dn] = en.LastWriteTime.LocalDateTime;
                continue;
            }
            if (filter != null && !filter.IsMatch(rest)) continue;
            var e = new Entry { Name = rest, Stem = rest, Size = en.Length, Time = en.LastWriteTime.LocalDateTime };
            int d = rest.LastIndexOf('.');
            if (d > 0 && d < rest.Length - 1) { e.Stem = rest[..d]; e.Ext = rest[(d + 1)..]; }
            list.Add(e);
        }
        foreach (var (name, t) in dirs) list.Add(new Entry { Name = name, Stem = name, IsDir = true, Time = t });
        return list;
    }

    private static string Name(string inner, string name) => inner.Length == 0 ? name : inner + "/" + name;

    private static string SafeTarget(string destDir, string rel)
    {
        var root = Path.GetFullPath(destDir).TrimEnd('\\') + "\\";
        var full = Path.GetFullPath(Path.Combine(destDir, rel.Replace('/', '\\')));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException("Unsafe path in archive: " + rel);
        return full;
    }

    // Which of the selected names already exist in the destination folder?
    public static List<string> Existing(string destDir, IEnumerable<string> names) =>
        names.Where(n => File.Exists(Path.Combine(destDir, n)) || Directory.Exists(Path.Combine(destDir, n))).ToList();

    // Extracts the chosen items (files by name, folders with everything below) of one archive folder into destDir.
    public static int Extract(string zip, string inner, IEnumerable<(string Name, bool IsDir)> items, string destDir)
    {
        int n = 0;
        using var za = ZipFile.OpenRead(zip);
        var zone = Zone(zip);
        Directory.CreateDirectory(destDir);
        foreach (var (name, isDir) in items)
        {
            string full = Name(inner, name);
            if (isDir)
            {
                string prefix = full + "/";
                foreach (var en in za.Entries.Where(x => N(x).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                {
                    var rel = name + "/" + N(en)[prefix.Length..];
                    var target = SafeTarget(destDir, rel);
                    if (N(en).EndsWith('/')) { Directory.CreateDirectory(target); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    Put(en, target, zone); n++;
                }
                Directory.CreateDirectory(SafeTarget(destDir, name));
            }
            else if (za.Entries.FirstOrDefault(x => string.Equals(N(x), full, StringComparison.OrdinalIgnoreCase)) is { } en)
            {
                var target = SafeTarget(destDir, name);
                Put(en, target, zone); n++;
            }
        }
        return n;
    }

    public static void ExtractAll(string zip, string destDir)
    {
        using var za = ZipFile.OpenRead(zip);
        var zone = Zone(zip);
        Directory.CreateDirectory(destDir);
        foreach (var en in za.Entries)
        {
            var target = SafeTarget(destDir, en.FullName);
            if (N(en).EndsWith('/')) { Directory.CreateDirectory(target); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Put(en, target, zone);
        }
    }

    // One file of the archive into a temp folder (to open it with its program).
    public static string ExtractToTemp(string zip, string innerFile)
    {
        var stamp = File.GetLastWriteTimeUtc(zip).Ticks ^ zip.GetHashCode();
        var dir = Path.Combine(Path.GetTempPath(), "Twin", "zip", stamp.ToString("X"));
        var target = SafeTarget(dir, innerFile);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var za = ZipFile.OpenRead(zip);
        Put(za.Entries.FirstOrDefault(x => string.Equals(N(x), innerFile, StringComparison.OrdinalIgnoreCase)) ?? throw new FileNotFoundException(innerFile), target, Zone(zip));
        return target;
    }

    private static void AddTree(ZipArchive za, string path, string entryName, bool replace = true)
    {
        if (Directory.Exists(path))
        {
            if (replace) za.GetEntry(entryName + "/")?.Delete();
            za.CreateEntry(entryName + "/");
            foreach (var f in Directory.EnumerateFileSystemEntries(path))
                AddTree(za, f, entryName + "/" + Path.GetFileName(f), replace);
        }
        else
        {
            if (replace) za.GetEntry(entryName)?.Delete();
            za.CreateEntryFromFile(path, entryName, CompressionLevel.Optimal);
        }
    }

    // Adds files / folders to a folder inside an existing archive.
    public static void Add(string zip, string inner, IEnumerable<string> paths)
    {
        using var za = ZipFile.Open(zip, ZipArchiveMode.Update);
        foreach (var p in paths) AddTree(za, p.TrimEnd('\\'), Name(inner, Path.GetFileName(p.TrimEnd('\\'))));
    }

    // Removes files (by name) and folders (with everything below) from a folder inside the archive.
    public static void Delete(string zip, string inner, IEnumerable<(string Name, bool IsDir)> items)
    {
        using var za = ZipFile.Open(zip, ZipArchiveMode.Update);
        foreach (var (name, isDir) in items)
        {
            string full = Name(inner, name);
            if (isDir)
            {
                string prefix = full + "/";
                foreach (var en in za.Entries.Where(x => N(x).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList()) en.Delete();
            }
            else za.Entries.FirstOrDefault(x => string.Equals(N(x), full, StringComparison.OrdinalIgnoreCase))?.Delete();
        }
    }

    // An archive at exactly this path (never overwrites an existing file).
    public static void CreateAt(string target, IReadOnlyList<string> paths)
    {
        try
        {
            using (var za = ZipFile.Open(target, ZipArchiveMode.Create))
                foreach (var p in paths) AddTree(za, p.TrimEnd('\\'), Path.GetFileName(p.TrimEnd('\\')), false);
        }
        catch { try { File.Delete(target); } catch { } throw; }
    }

    // A new archive next to the items: "<name>.zip" for one item, "<folder name>.zip" for several; never overwrites.
    public static string Compress(IReadOnlyList<string> paths)
    {
        var first = paths[0].TrimEnd('\\');
        var dir = Path.GetDirectoryName(first)!;
        string baseName = paths.Count == 1 ? Path.GetFileNameWithoutExtension(first) : Path.GetFileName(dir.TrimEnd('\\'));
        if (string.IsNullOrEmpty(baseName)) baseName = "Archive";
        string target = Path.Combine(dir, baseName + ".zip");
        for (int i = 2; File.Exists(target); i++) target = Path.Combine(dir, $"{baseName} ({i}).zip");
        try
        {
            using (var za = ZipFile.Open(target, ZipArchiveMode.Create))
                foreach (var p in paths) AddTree(za, p.TrimEnd('\\'), Path.GetFileName(p.TrimEnd('\\')), false);
        }
        catch { try { File.Delete(target); } catch { } throw; }
        return target;
    }

    // Folder name for "extract to folder": the archive name without .zip, made unique.
    public static string FolderFor(string zip)
    {
        var dir = Path.GetDirectoryName(zip)!;
        var target = Path.Combine(dir, Path.GetFileNameWithoutExtension(zip));
        for (int i = 2; Directory.Exists(target) || File.Exists(target); i++) target = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(zip)} ({i})");
        return target;
    }
}
