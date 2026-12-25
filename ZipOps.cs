using System.IO.Compression;

namespace Twin;

// Archives as folders (ZIP read and changed, 7z and RAR only read: ArchiveFormats). A path inside an archive is the archive's path plus the inner path: "C:\a\b.zip\docs\x" (the
// archive file is the "drive", inner folders use '\' on screen and '/' inside the archive).
internal static class ZipPath
{
    // Looks at the disk (an archive is a ".zip" file that exists); tests replace it to count the probes.
    internal static Func<string, bool> Exists = File.Exists;

    // "C:\a\b.zip\x\y" -> ("C:\a\b.zip", "x/y"); null when no part of the path is an existing archive file (ArchiveFormats).
    public static ArchiveAddress? Split(string path)
    {
        for (int end = 1; end <= path.Length; end++)
        {
            if (end < path.Length && path[end] != '\\' || !ArchiveFormats.Named(path.AsSpan(0, end))) continue;
            var z = path[..end];
            try { if (Exists(z)) return new(z, ArchiveAddress.ToEntry(path[end..])); } catch { }
        }
        return null;
    }

    // The address of an item that lies INSIDE an archive; null for the archive file itself (an item of its folder) and for anything else.
    public static ArchiveAddress? Inside(string itemPath) => Split(itemPath) is { IsRoot: false } a ? a : null;
}

// Names are the same when they differ only in upper / lower case, as on the disk. An archive may still hold such pairs ("a.txt" and "A.txt"):
// each stays an entry of its own, found by its exact name first. A change happens in place (nothing but the changed part is written, see
// ZipIndex.cs) and can be stopped: adding leaves the archive as it was, deleting leaves what was not deleted yet. When Twin or the computer stops
// dead while adding, the old list is still in the archive, and opening it again brings everything back.
internal static class ZipOps
{
    // Every archive is opened here: ZIP by .NET (and mended when an add was cut off), 7z and RAR by Windows' libarchive.
    private static ArchiveSource Open(string zip)
    {
        if (ArchiveFormats.ReadOnly(zip)) return new PackedSource(zip);
        return new ZipSource(OpenRead(zip));
    }

    private static ZipArchive OpenRead(string zip)
    {
        try
        {
            var za = Load(zip);
            if (za.Entries.Count > 0 || new FileInfo(zip).Length <= 22) return za;
            za.Dispose();      // empty, but there is something in it: the end mark may be a torn one
        }
        catch (InvalidDataException) when (ZipIndex.Mend(zip)) { return Load(zip); }
        ZipIndex.Mend(zip); return Load(zip);
    }

    private static ZipArchive Load(string zip)
    {
        var fs = new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.Read);
        try { var za = new ZipArchive(fs, ZipArchiveMode.Read, false, ZipNames.Any); _ = za.Entries; return za; } catch { fs.Dispose(); throw; }
    }

    private static string N(ZipArchiveEntry e)      // some tools write backslashes, some "./" before every name
    {
        var n = e.FullName.Replace('\\', '/');
        while (n.StartsWith("./")) n = n[2..];
        return n;
    }

    // The file entry of this name. An archive can hold the very same name twice; the later one counts.
    private static ZipArchiveEntry? Find(ZipArchive za, string name) =>
        za.Entries.LastOrDefault(x => N(x) == name) ?? za.Entries.LastOrDefault(x => string.Equals(N(x), name, StringComparison.OrdinalIgnoreCase));

    private static ArchiveItem? Find(ArchiveSource a, string name) =>
        a.Items.LastOrDefault(x => x.Name == name) ?? a.Items.LastOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));

    // Mark of the Web: a downloaded archive carries a Zone.Identifier stream; files extracted from it get the same stream
    // (like Explorer does), so SmartScreen and Office Protected View still treat them as coming from the internet.
    private static string? Zone(string zip)
    {
        try { var ads = zip + ":Zone.Identifier"; return File.Exists(ads) ? File.ReadAllText(ads) : null; } catch { return null; }
    }

    [System.Runtime.InteropServices.DllImport("ntdll.dll")] private static extern uint RtlComputeCrc32(uint initial, byte[] data, int size);      // the CRC of ZIP files (RtlCrc32 is another one)

    private static void Put(ArchiveSource a, ArchiveItem en, string target, string? zone, Meter? meter = null)
    {
        var part = Transfer.Part(target);      // a damaged entry must not cost the file it was to replace
        try
        {
            uint crc = 0; long size = 0;
            using (var from = a.Open(en)) using (var to = File.Create(part))
            {
                var buf = new byte[1 << 17];
                for (int n; (n = from.Read(buf)) > 0; size += n) { if (en.Crc != null) crc = RtlComputeCrc32(crc, buf, n); to.Write(buf, 0, n); meter?.Add(n); }
            }
            if (size != en.Length || en.Crc is { } expected && crc != expected) throw new InvalidDataException("Damaged in the archive");      // .NET does not check; moving would then delete the only good trace of it
            try { File.SetLastWriteTime(part, en.Time); } catch { }
            File.Move(part, target, true);
        }
        catch { try { File.Delete(part); } catch { } throw; }
        if (zone != null) try { File.WriteAllText(target + ":Zone.Identifier", zone); } catch { }
    }

    // Is this folder in the archive? (Folders are implied by the entry names.) false also when the archive cannot be read.
    public static bool HasFolder(string zip, string inner)
    {
        if (inner.Length == 0) return true;
        try { using var a = Open(zip); return a.Items.Any(e => e.Name.StartsWith(inner + "/", StringComparison.OrdinalIgnoreCase)); } catch { return false; }
    }

    // What is at this path in the archive: 'd' a folder (also one the names only imply), 'f' a file, '-' nothing (also when it cannot be read).
    public static char Kind(string zip, string inner)
    {
        if (inner.Length == 0) return 'd';
        try
        {
            using var a = Open(zip); bool file = false;
            foreach (var e in a.Items)
            {
                if (e.Name.StartsWith(inner + "/", StringComparison.OrdinalIgnoreCase)) return 'd';
                if (string.Equals(e.Name, inner, StringComparison.OrdinalIgnoreCase)) file = true;
            }
            return file ? 'f' : '-';
        }
        catch { return '-'; }
    }

    // Which of these are in the archive (all of them when it cannot be read).
    public static List<(string Name, bool IsDir)> Still(string zip, List<(string Name, bool IsDir)> items)
    {
        try { using var a = Open(zip); return items.Where(i => i.IsDir ? a.Items.Any(e => e.Name.StartsWith(i.Name + "/", StringComparison.OrdinalIgnoreCase)) : Find(a, i.Name) != null).ToList(); }
        catch { return items; }
    }

    // Entries of one folder inside the archive (folders are implied by the entry names).
    public static List<Entry> Read(string zip, string inner, System.Text.RegularExpressions.Regex? filter)
    {
        using var a = Open(zip);
        string prefix = inner.Length == 0 ? "" : inner + "/"; bool there = inner.Length == 0;
        var dirs = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        var files = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var en in a.Items)
        {
            var full = en.Name;
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var rest = full[prefix.Length..]; there = true;
            if (rest.Length == 0) continue;
            int s = rest.IndexOf('/');
            if (s >= 0)
            {
                var dn = rest[..s];
                if (dn.Length > 0 && !dirs.ContainsKey(dn)) dirs[dn] = en.Time;
                continue;
            }
            if (filter != null && !filter.IsMatch(rest)) continue;
            var e = new Entry { Size = en.Length, Time = en.Time };
            e.Rename(rest); files[rest] = e;
        }
        if (!there) throw new DirectoryNotFoundException("No longer in the archive: " + inner);
        return files.Values.Concat(dirs.Select(d => new Entry { Name = d.Key, Stem = d.Key, IsDir = true, Time = d.Value })).ToList();
    }

    // Everything at or below a folder of the archive (folders are implied by the entry names), for a search. `visit` gets each folder once and each file
    // with a way to read it; Folder is relative to `inner` ('\\' separators). It returns false to stop. Without `sub` only the first level is seen.
    public static void Walk(string zip, string inner, bool sub, Func<Entry, Func<Stream>?, bool> visit)
    {
        using var a = Open(zip);
        string prefix = inner.Length == 0 ? "" : inner + "/"; bool there = inner.Length == 0;
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var en in a.Items)
        {
            var full = en.Name;
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var parts = full[prefix.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries); there = true;
            if (parts.Length == 0) continue;
            bool isDir = full.EndsWith('/');
            int folders = isDir ? parts.Length : parts.Length - 1;
            for (int i = 0; i < folders && (sub || i == 0); i++)
            {
                var at = string.Join('\\', parts, 0, i);
                if (!dirs.Add(at.Length == 0 ? parts[i] : at + "\\" + parts[i])) continue;
                var d = new Entry { Name = parts[i], Stem = parts[i], IsDir = true, Time = en.Time, Folder = at };
                if (!visit(d, null)) return;
            }
            if (isDir || !sub && parts.Length > 1) continue;
            var e = new Entry { Size = en.Length, Time = en.Time, Folder = string.Join('\\', parts, 0, parts.Length - 1) };
            e.Rename(parts[^1]);
            if (!visit(e, () => a.Open(en))) return;
        }
        if (!there) throw new DirectoryNotFoundException("No longer in the archive: " + inner);
    }

    private static string SafeTarget(string destDir, string rel)
    {
        var root = Path.GetFullPath(destDir).TrimEnd('\\') + "\\";
        var full = Path.GetFullPath(Path.Combine(destDir, rel.Replace('/', '\\')));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException("Unsafe path in archive: " + rel);
        return full;
    }

    // Extracts files and folders (with everything below), each to Dir\Name; an existing file there is replaced. One answer for each: null = done,
    // else what went wrong (the others are still extracted). Where each file goes is settled first; they are then written in the order of the
    // archive, so a solid one is unpacked only once.
    public static List<string?> Extract(string zip, IReadOnlyList<(string Entry, bool IsDir, string Dir, string Name)> items, IWorkProgress? progress = null)
    {
        using var a = Open(zip);
        var zone = Zone(zip);
        var work = new List<(int Item, ArchiveItem En, string To, string Label)>();
        var first = new string?[items.Count]; var problems = new int[items.Count];
        void Fail(int i, string problem) { first[i] ??= problem; problems[i]++; }
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < items.Count; i++)
        {
            var (entry, isDir, dir, name) = items[i];
            try
            {
                if (progress?.Cancelled == true) throw new OperationCanceledException("Cancelled");
                var target = SafeTarget(dir, name);
                if (!isDir) { Directory.CreateDirectory(dir); work.Add((i, Find(a, entry) ?? throw new FileNotFoundException("No longer in the archive"), target, "")); continue; }
                Directory.CreateDirectory(target);
                var prefix = entry + "/";
                foreach (var same in a.Items.Where(x => x.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && x.Name.Length > prefix.Length).GroupBy(x => x.Name))
                {
                    var rel = same.Key[prefix.Length..];
                    try
                    {
                        var to = SafeTarget(target, rel);
                        if (rel.EndsWith('/')) { Directory.CreateDirectory(to); continue; }
                        var into = Path.GetDirectoryName(to)!;
                        Directory.CreateDirectory(into);
                        if (!taken.Add(to)) { to = Path.Combine(into, Transfer.FreeName(Path.GetFileName(to), false, n => Path.Exists(Path.Combine(into, n)) || taken.Contains(Path.Combine(into, n)))); taken.Add(to); }
                        work.Add((i, same.Last(), to, rel + ": "));
                    }
                    catch (Exception ex) { Fail(i, rel + ": " + ex.Message); }
                }
            }
            catch (Exception ex) { Fail(i, ex.Message); }
        }
        var meter = new Meter(progress, work.Sum(w => w.En.Length));
        var written = a.Watch(progress) ? null : meter;
        foreach (var w in work.OrderBy(w => w.En.Index))
            try { meter.Check(); Put(a, w.En, w.To, zone, written); }
            catch (Exception ex) { Fail(w.Item, w.Label + ex.Message); }
        return first.Select((p, i) => p == null || problems[i] == 1 ? p : p + $" (and {problems[i] - 1} more)").ToList();
    }

    // The content of one file of the archive, read from its start (to show a text of it).
    public static T Reading<T>(string zip, string innerFile, Func<Stream, T> read)
    {
        using var a = Open(zip);
        using var s = a.Open(Find(a, innerFile) ?? throw new FileNotFoundException("No longer in the archive"));
        return read(s);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> Copying = new(StringComparer.OrdinalIgnoreCase);

    // One file of the archive as a temporary copy (to open it with its program, or to show it). Two that ask for the same one take turns.
    public static string CopyToOpen(string zip, string innerFile, IWorkProgress? progress = null)
    {
        var source = $"{zip}|{File.GetLastWriteTimeUtc(zip).Ticks}|{innerFile}";
        lock (Copying.GetOrAdd(source, _ => new()))
            return TempCopies.Default.ToOpen(source, innerFile[(innerFile.LastIndexOf('/') + 1)..], target =>
            {
                using var a = Open(zip);
                var en = Find(a, innerFile) ?? throw new FileNotFoundException(innerFile);
                var meter = new Meter(progress, en.Length);
                Put(a, en, target, Zone(zip), a.Watch(progress) ? null : meter);
            });
    }

    // ---- changing an archive -----------------------------------------------------------------------------------------
    // The files below `path` (null = a folder), all open for reading: one that cannot be read stops everything before anything is written.
    private static void Gather(string path, string name, List<(string Name, FileStream? File)> into)
    {
        if (!Directory.Exists(path)) { into.Add((name, new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1))); return; }      // sharing like Explorer: a document open in its program can be read
        into.Add((name + "/", null));
        foreach (var f in Directory.EnumerateFileSystemEntries(path)) Gather(f, name + "/" + Path.GetFileName(f), into);
    }

    private static void Write(ZipArchive za, List<(string Name, FileStream? File)> files, Meter meter)
    {
        var buf = new byte[1 << 17];
        foreach (var (name, file) in files)
        {
            var en = za.CreateEntry(name, CompressionLevel.Optimal);
            if (file == null) { en.Open().Dispose(); continue; }      // (its header is written now, not together with the list)
            var time = File.GetLastWriteTime(file.Name);
            en.LastWriteTime = time.Year is < 1980 or > 2107 ? new DateTime(1980, 1, 1) : time;
            using var to = en.Open();
            for (int n; (n = file.Read(buf)) > 0;) { to.Write(buf, 0, n); meter.Add(n); }
        }
    }

    // Without a buffer (1): what a refused write leaves in a buffer is written again by the next call, so a full disk would also spoil the undo.
    internal static FileStream OpenToChange(string zip, FileShare share = FileShare.None) => new(zip, FileMode.Open, FileAccess.ReadWrite, share, bufferSize: 1);

    // The list of the archive, and which of its records are the entries `which` picks.
    private static (ZipIndex Index, HashSet<ZipIndex.Record> Picked) Look(Stream fs, Func<ZipArchive, IEnumerable<ZipArchiveEntry>> which)
    {
        var index = ZipIndex.Read(fs); fs.Position = 0;
        using var za = new ZipArchive(fs, ZipArchiveMode.Read, true, ZipNames.Any);
        if (za.Entries.Count != index.Records.Count) throw new InvalidDataException("The archive is damaged, it was not changed");
        var at = za.Entries.Select((e, i) => (e, i)).ToDictionary(x => x.e, x => x.i);
        return (index, which(za).Select(e => index.Records[at[e]]).ToHashSet());
    }

    // Only ZIP is written.
    private static void Changeable(string zip) { if (ArchiveFormats.ReadOnly(zip)) throw new IOException(ArchiveFormats.ReadOnlyText); }

    // Adds files and folders under the given full names; replace = instead of the file of that name. Stopped or failed = the archive is as it was.
    public static void Add(string zip, IReadOnlyList<(string Path, string Name, bool Replace)> items, IWorkProgress? progress = null, Func<string, Stream>? open = null)      // open: tests
    {
        Changeable(zip);
        var files = new List<(string Name, FileStream? File)>();
        try
        {
            foreach (var (path, name, _) in items) Gather(path.TrimEnd('\\'), name, files);
            long need = files.Sum(f => f.File?.Length ?? 0);
            if (Path.GetPathRoot(Path.GetFullPath(zip)) is { Length: > 0 } root && !root.StartsWith(@"\\") && new DriveInfo(root).AvailableFreeSpace < need) throw new IOException("Not enough free space for the archive");
            OpenRead(zip).Dispose();      // (mends it if need be)
            using var fs = open?.Invoke(zip) ?? OpenToChange(zip);
            var (index, old) = Look(fs, za => items.Where(i => i.Replace).Select(i => Find(za, i.Name)).OfType<ZipArchiveEntry>().SelectMany(o => za.Entries.Where(x => N(x) == N(o))));
            var meter = new Meter(progress, need + index.Moves(old));
            try
            {
                fs.Position = index.Room(fs);      // behind the old list: that one counts until the new one is complete
                var behind = new ListApart(fs);
                using (var za = new ZipArchive(behind, ZipArchiveMode.Create, leaveOpen: true)) { Write(za, files, meter); behind.Part(); }
                var added = ZipIndex.Parse(behind.List!.ToArray());
                (fs as FileStream)?.Flush(true);
                index.Write(fs, index.Records.Where(r => !old.Contains(r)).Concat(added).ToList(), fs.Length);
                (fs as FileStream)?.Flush(true);
                index.Retire(fs);
            }
            catch { index.Restore(fs); throw; }
            if (old.Count > 0) { index.StillThere(old); index.Remove(fs, old, meter, replaced: true); }      // the new files are in: only the room of the old ones is taken back
        }
        finally { foreach (var (_, file) in files) file?.Dispose(); }
    }

    // The files go into the archive, the list .NET writes for them (after Part) does not: an archive with only that list would have lost the others.
    private sealed class ListApart(Stream s) : Stream
    {
        public MemoryStream? List; private long _at;
        public void Part() { _at = s.Position; List = new(); }
        public override bool CanRead => false; public override bool CanSeek => true; public override bool CanWrite => true;
        public override long Length => List != null ? _at + List.Length : s.Length;
        public override long Position { get => List != null ? _at + List.Position : s.Position; set { if (List != null) List.Position = value - _at; else s.Position = value; } }
        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => Position + offset, _ => Length + offset };
        public override void Write(byte[] buffer, int offset, int count) => (List ?? s).Write(buffer, offset, count);
        public override void Write(ReadOnlySpan<byte> buffer) => (List ?? s).Write(buffer);
        public override void Flush() => s.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    // Removes files and folders (with everything below), given by their full names. Stopped = the ones not reached yet stay in the archive.
    public static void Delete(string zip, IReadOnlyList<(string Name, bool IsDir)> items, IWorkProgress? progress = null)
    {
        Changeable(zip);
        OpenRead(zip).Dispose();
        using var fs = OpenToChange(zip);
        var (index, gone) = Look(fs, za => items.SelectMany(i =>
        {
            if (i.IsDir) return za.Entries.Where(x => N(x).StartsWith(i.Name + "/", StringComparison.OrdinalIgnoreCase));
            var exact = Find(za, i.Name) is { } e ? N(e) : null;
            return za.Entries.Where(x => N(x) == exact);
        }));
        if (gone.Count > 0 && !index.Remove(fs, gone, new Meter(progress, index.Moves(gone)))) throw new OperationCanceledException("Cancelled");
    }

    // An archive at exactly this path (never overwrites an existing file). Stopped or failed = no archive.
    public static void CreateAt(string target, IReadOnlyList<string> paths, IWorkProgress? progress = null)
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
            Write(za, files, new Meter(progress, files.Sum(f => f.File?.Length ?? 0)));
        }
        catch { if (made) try { File.Delete(target); } catch { } throw; }
        finally { foreach (var (_, file) in files) file?.Dispose(); }
    }

    // A new archive next to the items: "<name>.zip" for one item, "<folder name>.zip" for several; never overwrites.
    public static string Compress(IReadOnlyList<string> paths, IWorkProgress? progress = null)
    {
        var first = paths[0].TrimEnd('\\');
        var dir = Path.GetDirectoryName(first)!;
        string baseName = paths.Count == 1 ? (Directory.Exists(first) ? Path.GetFileName(first) : Path.GetFileNameWithoutExtension(first)) : Path.GetFileName(dir.TrimEnd('\\'));
        if (string.IsNullOrEmpty(baseName)) baseName = "Archive";
        var target = Path.Combine(dir, Transfer.FreeName(baseName + ".zip", false, n => Path.Exists(Path.Combine(dir, n)), first: true));
        CreateAt(target, paths, progress);
        return target;
    }

    // Folder name for "extract to folder": the archive name without .zip, made unique.
    public static string FolderFor(string zip)
    {
        var dir = Path.GetDirectoryName(zip)!;
        return Path.Combine(dir, Transfer.FreeName(Path.GetFileNameWithoutExtension(zip), true, n => Path.Exists(Path.Combine(dir, n)), first: true));
    }
}
