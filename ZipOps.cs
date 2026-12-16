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

// Names are the same when they differ only in upper / lower case, as on the disk. An archive may still hold such pairs ("a.txt" and "A.txt"):
// each stays an entry of its own, found by its exact name first. A change happens in place (nothing but the changed part is written) and
// either completely or not at all: whatever can fail is done before the first byte of the archive changes.
internal static class ZipOps
{
    private static string N(ZipArchiveEntry e) => e.FullName.Replace('\\', '/');      // some tools write backslashes

    // The file entry of this name. An archive can hold the very same name twice; the later one counts.
    private static ZipArchiveEntry? Find(ZipArchive za, string name) =>
        za.Entries.LastOrDefault(x => N(x) == name) ?? za.Entries.LastOrDefault(x => string.Equals(N(x), name, StringComparison.OrdinalIgnoreCase));

    // Mark of the Web: a downloaded archive carries a Zone.Identifier stream; files extracted from it get the same stream
    // (like Explorer does), so SmartScreen and Office Protected View still treat them as coming from the internet.
    private static string? Zone(string zip)
    {
        try { var ads = zip + ":Zone.Identifier"; return File.Exists(ads) ? File.ReadAllText(ads) : null; } catch { return null; }
    }

    [System.Runtime.InteropServices.DllImport("ntdll.dll")] private static extern uint RtlComputeCrc32(uint initial, byte[] data, int size);      // the CRC of ZIP files (RtlCrc32 is another one)

    private static void Put(ZipArchiveEntry en, string target, string? zone)
    {
        var part = target + ".part";      // a damaged entry must not cost the file it was to replace
        try
        {
            uint crc = 0; long size = 0;
            using (var from = en.Open()) using (var to = File.Create(part))
            {
                var buf = new byte[1 << 17];
                for (int n; (n = from.Read(buf)) > 0; size += n) { crc = RtlComputeCrc32(crc, buf, n); to.Write(buf, 0, n); }
            }
            if (size != en.Length || crc != en.Crc32) throw new InvalidDataException("Damaged in the archive");      // .NET does not check; moving would then delete the only good trace of it
            try { File.SetLastWriteTime(part, en.LastWriteTime.DateTime); } catch { }
            File.Move(part, target, true);
        }
        catch { try { File.Delete(part); } catch { } throw; }
        if (zone != null) try { File.WriteAllText(target + ":Zone.Identifier", zone); } catch { }
    }

    // Entries of one folder inside the archive (folders are implied by the entry names).
    public static List<Entry> Read(string zip, string inner, System.Text.RegularExpressions.Regex? filter)
    {
        using var za = ZipFile.OpenRead(zip);
        string prefix = inner.Length == 0 ? "" : inner + "/";
        var dirs = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        var files = new Dictionary<string, Entry>(StringComparer.Ordinal);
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
            var e = new Entry { Size = en.Length, Time = en.LastWriteTime.LocalDateTime };
            e.Rename(rest); files[rest] = e;
        }
        return files.Values.Concat(dirs.Select(d => new Entry { Name = d.Key, Stem = d.Key, IsDir = true, Time = d.Value })).ToList();
    }

    private static string SafeTarget(string destDir, string rel)
    {
        var root = Path.GetFullPath(destDir).TrimEnd('\\') + "\\";
        var full = Path.GetFullPath(Path.Combine(destDir, rel.Replace('/', '\\')));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException("Unsafe path in archive: " + rel);
        return full;
    }

    // Extracts files and folders (with everything below), each to Dir\Name; an existing file there is replaced. One answer for each: null = done,
    // else what went wrong (the others are still extracted).
    public static List<string?> Extract(string zip, IReadOnlyList<(string Entry, bool IsDir, string Dir, string Name)> items)
    {
        using var za = ZipFile.OpenRead(zip);
        var zone = Zone(zip); var answers = new List<string?>();
        foreach (var (entry, isDir, dir, name) in items)
            try
            {
                var target = SafeTarget(dir, name);
                if (isDir) ExtractFolder(za, entry + "/", target, zone);
                else { Directory.CreateDirectory(dir); Put(Find(za, entry) ?? throw new FileNotFoundException("No longer in the archive"), target, zone); }
                answers.Add(null);
            }
            catch (Exception ex) { answers.Add(ex.Message); }
        return answers;
    }

    private static void ExtractFolder(ZipArchive za, string prefix, string target, string? zone)
    {
        Directory.CreateDirectory(target);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Transfer.Each(za.Entries.Where(x => N(x).StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && N(x).Length > prefix.Length).GroupBy(N).ToList(), same => same.Key[prefix.Length..], same =>
        {
            var en = same.Last(); var rel = same.Key[prefix.Length..];
            var to = SafeTarget(target, rel);
            if (rel.EndsWith('/')) { Directory.CreateDirectory(to); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            if (!taken.Add(to)) { to = Path.Combine(Path.GetDirectoryName(to)!, Transfer.FreeName(Path.GetFileName(to), false, n => Path.Exists(Path.Combine(Path.GetDirectoryName(to)!, n)))); taken.Add(to); }
            Put(en, to, zone);
        });
    }

    // One file of the archive as a temporary copy (to open it with its program).
    public static string CopyToOpen(string zip, string innerFile) =>
        TempCopies.Default.ToOpen($"{zip}|{File.GetLastWriteTimeUtc(zip).Ticks}|{innerFile}", innerFile[(innerFile.LastIndexOf('/') + 1)..], target =>
        {
            using var za = ZipFile.OpenRead(zip);
            Put(Find(za, innerFile) ?? throw new FileNotFoundException(innerFile), target, Zone(zip));
        });

    // ---- changing an archive -----------------------------------------------------------------------------------------
    // The files below `path` (null = a folder), all open for reading: one that cannot be read stops everything before anything is written.
    private static void Gather(string path, string name, List<(string Name, FileStream? File)> into)
    {
        if (!Directory.Exists(path)) { into.Add((name, new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1))); return; }      // sharing like Explorer: a document open in its program can be read
        into.Add((name + "/", null));
        foreach (var f in Directory.EnumerateFileSystemEntries(path)) Gather(f, name + "/" + Path.GetFileName(f), into);
    }

    private static void Write(ZipArchive za, List<(string Name, FileStream? File)> files)
    {
        foreach (var (name, file) in files)
        {
            var en = za.CreateEntry(name, CompressionLevel.Optimal);
            if (file == null) continue;
            var time = File.GetLastWriteTime(file.Name);
            en.LastWriteTime = time.Year is < 1980 or > 2107 ? new DateTime(1980, 1, 1) : time;
            using var to = en.Open(); file.CopyTo(to);
        }
    }

    // The archive is written only when `change` succeeded (closing the ZipArchive does it); without that the file is closed as it was.
    private static void Change(string zip, Action<ZipArchive> change)
    {
        using var fs = new FileStream(zip, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var za = new ZipArchive(fs, ZipArchiveMode.Update, leaveOpen: true);
        change(za);
        za.Dispose();
    }

    // Adds files and folders under the given full names; replace = instead of the file of that name.
    public static void Add(string zip, IReadOnlyList<(string Path, string Name, bool Replace)> items)
    {
        var files = new List<(string Name, FileStream? File)>();
        try
        {
            foreach (var (path, name, _) in items) Gather(path.TrimEnd('\\'), name, files);
            long need = files.Sum(f => f.File?.Length ?? 0);
            if (Path.GetPathRoot(Path.GetFullPath(zip)) is { Length: > 0 } root && !root.StartsWith(@"\\") && new DriveInfo(root).AvailableFreeSpace < need) throw new IOException("Not enough free space for the archive");
            Change(zip, za =>
            {
                foreach (var (_, name, _) in items.Where(i => i.Replace)) if (Find(za, name) is { } old) foreach (var en in za.Entries.Where(x => N(x) == N(old)).ToList()) en.Delete();
                Write(za, files);
            });
        }
        finally { foreach (var (_, file) in files) file?.Dispose(); }
    }

    // Removes files and folders (with everything below), given by their full names.
    public static void Delete(string zip, IReadOnlyList<(string Name, bool IsDir)> items) => Change(zip, za =>
    {
        foreach (var (name, isDir) in items)
        {
            var exact = isDir ? null : Find(za, name)?.FullName.Replace('\\', '/');
            foreach (var en in za.Entries.Where(x => isDir ? N(x).StartsWith(name + "/", StringComparison.OrdinalIgnoreCase) : N(x) == exact).ToList()) en.Delete();
        }
    });

    // An archive at exactly this path (never overwrites an existing file).
    public static void CreateAt(string target, IReadOnlyList<string> paths)
    {
        var files = new List<(string Name, FileStream? File)>(); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase); bool made = false;
        try
        {
            foreach (var p in paths.Select(p => p.TrimEnd('\\')))
            {
                var name = Transfer.FreeName(Path.GetFileName(p), Directory.Exists(p), names.Contains, first: true); names.Add(name);      // search results can share a name
                Gather(p, name, files);
            }
            using var fs = new FileStream(target, FileMode.CreateNew); made = true;
            using var za = new ZipArchive(fs, ZipArchiveMode.Create);
            Write(za, files);
        }
        catch { if (made) try { File.Delete(target); } catch { } throw; }
        finally { foreach (var (_, file) in files) file?.Dispose(); }
    }

    // A new archive next to the items: "<name>.zip" for one item, "<folder name>.zip" for several; never overwrites.
    public static string Compress(IReadOnlyList<string> paths)
    {
        var first = paths[0].TrimEnd('\\');
        var dir = Path.GetDirectoryName(first)!;
        string baseName = paths.Count == 1 ? Path.GetFileNameWithoutExtension(first) : Path.GetFileName(dir.TrimEnd('\\'));
        if (string.IsNullOrEmpty(baseName)) baseName = "Archive";
        var target = Path.Combine(dir, Transfer.FreeName(baseName + ".zip", false, n => Path.Exists(Path.Combine(dir, n)), first: true));
        CreateAt(target, paths);
        return target;
    }

    // Folder name for "extract to folder": the archive name without .zip, made unique.
    public static string FolderFor(string zip)
    {
        var dir = Path.GetDirectoryName(zip)!;
        return Path.Combine(dir, Transfer.FreeName(Path.GetFileNameWithoutExtension(zip), true, n => Path.Exists(Path.Combine(dir, n)), first: true));
    }
}
