using System.IO.Enumeration;
using System.Text.RegularExpressions;

namespace Twin;

internal enum LocationKind { ThisPc, Folder, Zip, Online, Favorites }

// Where a panel is. A panel's path is a plain string; this is the one place that knows which kind of place it names and what follows from
// that: what is above it, its root, its breadcrumbs, how to list it, whether it can be watched and why a command cannot run there.
// An immutable value made from the path (Of may look at the disk: an archive is a ".zip" file that exists).
internal sealed class PaneLocation
{
    public static readonly PaneLocation ThisPc = new("", LocationKind.ThisPc, null);

    public string Path { get; }
    public LocationKind Kind { get; }
    public ArchiveAddress? Archive { get; }      // the archive file and the folder inside it ('/' separators)

    private PaneLocation(string path, LocationKind kind, ArchiveAddress? archive) { Path = path; Kind = kind; Archive = archive; }

    public static PaneLocation Of(string path) => Make(path.StartsWith(@"\\?\") ? Native.Exact(path) : path);      // (leaving a folder with an odd name: back to normal paths)
    private static PaneLocation Make(string path) =>
        path.Length == 0 ? ThisPc
        : FavoritesFolder.Is(path) ? new(path, LocationKind.Favorites, null)
        : OnlinePath.Is(path) ? new(path, LocationKind.Online, null)
        : ZipPath.Split(path) is { } zip ? new(path, LocationKind.Zip, zip)
        : new(path, LocationKind.Folder, null);

    // The favorites are a list of pointers, not a folder that could be searched.
    public bool CanSearch => Kind != LocationKind.Favorites;
    // Its rows are no files of this PC that the shell or Git could work on (the favorites point elsewhere).
    public bool TakesNewText => !ReadOnly && Kind is LocationKind.Folder or LocationKind.Online;      // the plain list offers one here
    public bool NoShellItems => Kind is LocationKind.Online or LocationKind.Favorites;

    public bool IsDevice => OnlinePath.IsDevice(Path);      // a camera or phone (Devices)

    // Inside a 7z or RAR archive, or on a device: nothing is changed there. Why = what is said.
    public bool ReadOnly => IsDevice || Archive?.ReadOnly == true;
    public string ReadOnlyWhy => IsDevice ? Devices.ReadOnlyText : ArchiveFormats.ReadOnlyText;

    // Two paths naming the same folder (a trailing '\' and the case do not matter).
    public static bool Same(string a, string b) => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    // The folder above: "" = This PC, null = nothing above (This PC itself, the roots of OneDrive).
    public static string? ParentOf(string path) =>
        OnlinePath.IsDevice(path) && OnlinePath.IsRoot(path) ? ""
        : path.Length == 0 || FavoritesFolder.Is(path) || OnlinePath.IsRoot(path) ? null
        : OnlinePath.Is(path) ? OnlinePath.Parent(path)
        : System.IO.Path.GetDirectoryName(path.TrimEnd('\\')) ?? "";

    // Can this folder be opened? (Looks at the disk, for a folder in an archive also into the archive; OneDrive is not asked.)
    public static bool Exists(string path) => Of(path) is var l && l.Kind switch { LocationKind.Folder => Directory.Exists(path), LocationKind.Zip => ZipOps.HasFolder(l.Archive!.Value.Zip, l.Archive.Value.Inner), _ => true };

    // The nearest folder above `path` that exists; null when not even its drive is there (it may come back).
    public static string? Nearest(string path)
    {
        if (path.Length == 0 || OnlinePath.Is(path)) return null;
        for (var up = ParentOf(path); up is { Length: > 0 }; up = ParentOf(up)) if (Exists(up)) return up;
        return null;
    }

    public string? Parent => ParentOf(Path);

    // The path of an item listed or found here: where a favorite points, a drive, else by the item's folder below this place and its name. On a disk as
    // Windows has to be given it ("note." is not "note"), also for what was found from This PC.
    public string PathOf(Entry e)
    {
        if (e.Target != null) return e.Target;
        if (e.IsDrive) return e.Name;
        var p = System.IO.Path.Combine(Path, e.Folder ?? "", e.Name);
        return Kind is LocationKind.Folder or LocationKind.ThisPc ? Native.Exact(p) : p;
    }

    // The folder itself as an item, for the menu of ".."; null for what is no folder of the disk and for the root of a drive or share (that is not copied or packed).
    public Entry? Itself()
    {
        if (Kind != LocationKind.Folder || System.IO.Path.GetDirectoryName(Path.TrimEnd('\\')) == null) return null;
        var e = new Entry { IsDir = true, Target = Native.Exact(Path.TrimEnd('\\')) };
        e.Rename(System.IO.Path.GetFileName(e.Target));
        return e;
    }

    public string? Root => Kind switch
    {
        LocationKind.ThisPc or LocationKind.Favorites => null,
        LocationKind.Online => OnlinePath.RootFor(Path),
        _ => System.IO.Path.GetPathRoot(Path) is { Length: > 0 } r ? r : null,
    };

    // Only real folders report changes.
    public bool CanWatch => Kind == LocationKind.Folder;

    // What to tell the user when a command needs real files; null = everything works here.
    public string? Refusal => Kind switch
    {
        LocationKind.Online => "Not available in " + OnlinePath.TitleOf(Path),
        LocationKind.Zip => "Not available inside an archive",
        LocationKind.Favorites => "Not available in Favorites",
        _ => null,
    };

    public static string TitleOf(string path)
    {
        if (path.Length == 0) return "This PC";
        if (FavoritesFolder.Is(path)) return FavoritesFolder.Name;
        var leaf = OnlinePath.Leaf(path);
        return leaf.Length > 0 ? leaf : OnlineServices.For(path)?.RootName() ?? path;
    }

    // Address bar segments, outermost first. A folder opened from a sharing link starts with itself.
    public List<(string Label, string Path)> Crumbs()
    {
        var parts = new List<(string, string)>();
        if (Kind == LocationKind.ThisPc) { parts.Add(("This PC", "")); return parts; }
        if (Kind == LocationKind.Favorites) { parts.Add((FavoritesFolder.Name, Path)); return parts; }
        if (Kind == LocationKind.Online)
        {
            if (OnlinePath.Split(Path).Mount == null) parts.Add((OnlineServices.Of(Path).RootName(), OnlinePath.RootFor(Path)));
            var at = OnlineServices.Of(Path).Root;
            foreach (var s in OnlinePath.Segments(Path)) { at = OnlinePath.Join(at, s); parts.Add((OnlinePath.Leaf(at), at)); }
            return parts;
        }
        var plain = Native.Plain(Path); var root = System.IO.Path.GetPathRoot(plain) ?? "";
        parts.Add((root.TrimEnd('\\').Length > 0 ? root.TrimEnd('\\') : root, root));
        var acc = root;
        foreach (var s in plain[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries)) { acc = System.IO.Path.Combine(acc, s); parts.Add((s, Native.Exact(acc))); }
        return parts;
    }

    // ---- listing (pool thread) ---------------------------------------------------------------------------------------
    // The items here, unsorted and without the ".." row; free = free bytes of the drive, -1 when that means nothing.
    public (List<Entry> Items, long Free) List(bool showHidden, Regex? filter) => Kind switch
    {
        LocationKind.Zip => (ZipOps.Read(Archive!.Value.Zip, Archive.Value.Inner, filter), -1),
        LocationKind.Online => (OnlineServices.Of(Path).Read(Path, filter), -1),
        LocationKind.ThisPc => (Drives(), -1),
        LocationKind.Favorites => (new(), -1),      // (the panel lists the settings itself)
        _ => Files(showHidden, filter),
    };

    private static List<Entry> Drives()
    {
        var list = new List<Entry>();
        foreach (var d in DriveInfo.GetDrives())
        {
            var e = new Entry { IsDir = true, IsDrive = true, Name = d.Name, Ext = "" };
            try
            {
                if (d.IsReady) { e.Stem = d.Name + "  " + d.VolumeLabel; e.Size = d.TotalSize; }
                else e.Stem = d.Name;
            }
            catch { e.Stem = d.Name; }
            list.Add(e);
        }
        foreach (var root in Promptly.Ask([Devices.Shared], d => d.Roots(), late: new(), failed: new(), wait: 3000)[0])
            list.Add(new Entry { IsDir = true, IsDrive = true, Name = root, Stem = OnlinePath.Leaf(root), Ext = "" });
        return list;
    }

    private (List<Entry>, long) Files(bool showHidden, Regex? filter)
    {
        var list = new List<Entry>(256);
        var opt = new EnumerationOptions
        {
            IgnoreInaccessible = false, RecurseSubdirectories = false, ReturnSpecialDirectories = false,
            AttributesToSkip = showHidden ? 0 : (FileAttributes.Hidden | FileAttributes.System),
        };
        foreach (var e in new FileSystemEnumerable<Entry>(Path, static (ref FileSystemEntry fe) => Make(ref fe), opt))
            if (filter == null || e.IsDir || filter.IsMatch(e.Name)) list.Add(e);
        if (Places.IsCloud(Path) && SyncStates.InSync(Path) is { Count: > 0 } settled) foreach (var e in list) e.InSync = settled.Contains(e.Name);
        long free = -1;
        try { var root = System.IO.Path.GetPathRoot(Path); if (!string.IsNullOrEmpty(root)) free = new DriveInfo(root).AvailableFreeSpace; } catch { }
        return (list, free);
    }

    public static Entry Make(ref FileSystemEntry fe)
    {
        bool dir = fe.IsDirectory;
        var e = new Entry { IsDir = dir, Size = dir ? -1 : fe.Length, Attr = fe.Attributes, Hidden = (fe.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0, Time = fe.LastWriteTimeUtc.LocalDateTime, Created = fe.CreationTimeUtc.LocalDateTime };
        e.Rename(fe.FileName.ToString());
        return e;
    }
}
