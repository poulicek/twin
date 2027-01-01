namespace Twin;

// What dropping on a panel means, as decisions on plain values: no window, no COM, no disk. PaneDrop (the OLE target) only reads the data object and the
// pointer into these values, asks here and does what the answer says. Two questions: PlaceAt = which place is under the pointer (a row of a folder, the
// '..' row, an archive file's row, a row inside an archive, the whole panel); Decide = given what is dragged, the place, the keys and the effects the
// source allows: the effect, who carries it out, and whether the row is lit. Whether a name is an archive is never asked of the disk here: a row says it
// (the panel listed an existing .zip file). Tests: tests/DropRulesTests.cs.
internal static class DropRules
{
    public enum RowKind { Other, Up, Folder, ArchiveFile }      // Folder: a folder or a drive; ArchiveFile: a .zip file of a folder (a place files can be added to)
    public enum Kind { None, Folder, ArchiveFile, ArchiveFolder, Online, Favorites }      // the place a drop would go to
    public enum Doer { Nobody, Shell, Transfer, ArchiveAdd }      // the shell's drop target of the folder / Twin's transfer (OneDrive, Drive) / Twin adds disk files to an archive

    // The panel: where it is. Parent = the folder above (null: none, "" = This PC). AtArchiveRoot: in an archive at its top (above it is a folder of the disk).
    public readonly record struct PanelFacts(string Path, string? Parent, bool InResults, bool InZip, bool InOnline, bool AtArchiveRoot, bool ReadOnly = false);
    // A row under the pointer; Path is what the row opens (folder, drive, archive file); not needed for the others.
    public readonly record struct DropRow(RowKind Kind, string Path = "", bool Archived = false, bool ReadOnly = false);      // Archived, ReadOnly: a favorite's folder is in an archive (7z, RAR)
    // The place a drop would go to: Dir is null when none is possible; OnRow: the highlighted row (else the whole panel).
    public readonly record struct DropPlace(string? Dir, Kind Kind, bool OnRow)
    {
        public static readonly DropPlace None = new(null, Kind.None, false);
    }

    // What is dragged: disk files, items of a Twin panel of an online service (KnownMount: every one is of a drive this window knows), or neither (virtual files).
    public sealed record Dragged(IReadOnlyList<string> Files, IReadOnlyList<(string Path, bool IsDir)> Online, bool KnownMount)
    {
        public static readonly Dragged Virtual = new(Array.Empty<string>(), Array.Empty<(string, bool)>(), false);
        public IEnumerable<LocationKind> Kinds => Online.Count > 0 ? (Files.Count > 0 ? new[] { LocationKind.Online, LocationKind.Folder } : new[] { LocationKind.Online }) : new[] { LocationKind.Folder };
    }

    // Mouse keys and the shift state of an OLE drag (MK_*).
    public readonly record struct DragKeys(bool Ctrl, bool Shift, bool Alt, bool Right)
    {
        public static readonly DragKeys None = new(false, false, false, false);
        public static DragKeys Of(uint mk) => new((mk & 8) != 0, (mk & 4) != 0, (mk & 32) != 0, (mk & 2) != 0);
        public bool Any => Ctrl || Alt || Right;      // (a key or the menu asks for something other than a plain move; Shift is the usual way to move)
    }

    // The answer. Effect is what is shown to the source (for the shell: what the source allows, the shell's own answer then decides); Lit: highlight the place.
    public readonly record struct Decision(Doer Who, DragDropEffects Effect, bool Lit, bool Move = false)
    {
        public static readonly Decision No = new(Doer.Nobody, DragDropEffects.None, false);
    }

    // The place under the pointer. A folder row, a drive and the '..' row are places; so is an archive file of a folder (not inside an archive or online);
    // a row of anything else is the panel's own place. This PC and search results are no place of their own.
    public static DropPlace PlaceAt(PanelFacts p, DropRow? row)
    {
        if (p.ReadOnly) return DropPlace.None;      // (7z, RAR, a device: nothing goes in)
        if (row is { } r)
        {
            string? dir = r.Kind switch
            {
                RowKind.Up => p.InResults ? null : p.InZip && p.AtArchiveRoot ? null : p.Parent,      // (above an archive's top is a folder of the disk: only the folder shown takes files)
                RowKind.Folder or RowKind.ArchiveFile => r.Path,
                _ => null,
            };
            if (!string.IsNullOrEmpty(dir)) return r.ReadOnly || OnlinePath.IsDevice(dir) ? DropPlace.None : new(dir, KindOf(p, dir, r.Kind == RowKind.ArchiveFile, r.Archived), true);
        }
        if (p.Path.Length == 0 || p.InResults) return DropPlace.None;
        return new(p.Path, KindOf(p, p.Path, false, false), false);
    }

    private static Kind KindOf(PanelFacts p, string dir, bool archiveFile, bool archived) =>
        FavoritesFolder.Is(dir) ? Kind.Favorites : OnlinePath.Is(dir) ? Kind.Online : p.InZip || archived ? Kind.ArchiveFolder : archiveFile ? Kind.ArchiveFile : Kind.Folder;

    // Twin does the work itself (an online folder is the place, or items of an online service are dragged to a place the shell would have to fetch them for).
    public static bool IsOwn(Dragged d, DropPlace place, DragKeys keys, bool panelInZip) =>
        place.Dir is { } dir && (FavoritesFolder.Is(dir) || OnlinePath.Is(dir) || d.Online.Count > 0 && !panelInZip && !keys.Right && d.KnownMount);

    // What to do with the drag over `place`. Twin does the work itself when OneDrive or Google Drive is on either side (the shell would fetch the items
    // while this window waits; the right button asks for the shell's menu, and a link this window does not know is fetched by the window it comes from);
    // files of the disk are added to an archive by Twin; the rest is the shell's.
    public static Decision Decide(Dragged d, DropPlace place, DragKeys keys, DragDropEffects allowed, bool panelInZip)
    {
        if (place.Dir is not { } dir) return Decision.No;
        if (place.Kind == Kind.Favorites)      // whatever the keys: a pointer is added, nothing is copied or moved
            return (d.Files.Count > 0 || d.Online.Count > 0) && allowed.HasFlag(DragDropEffects.Copy) ? new(Doer.Transfer, DragDropEffects.Copy, true) : Decision.No;
        if (IsOwn(d, place, keys, panelInZip))
        {
            if (!FileRoute.MayGo(d.Kinds, place.Kind == Kind.Online ? LocationKind.Online : place.Kind is Kind.ArchiveFile or Kind.ArchiveFolder ? LocationKind.Zip : LocationKind.Folder).Ok) return Decision.No;      // (online items do not go into an archive)
            var e = FileRoute.OnlineDrop(d.Online, d.Files.Count > 0, dir, keys.Ctrl, keys.Shift, allowed);
            return e == DragDropEffects.None ? Decision.No : new(Doer.Transfer, e, true, e == DragDropEffects.Move);
        }
        if (FileRoute.PointlessDrop(d.Files, dir, keys.Any)) return Decision.No;
        if (place.Kind is Kind.ArchiveFile or Kind.ArchiveFolder)
            return d.Files.Count == 0 || !allowed.HasFlag(DragDropEffects.Copy) || !FileRoute.MayGo(new[] { LocationKind.Folder }, LocationKind.Zip).Ok ? Decision.No
                : new(Doer.ArchiveAdd, DragDropEffects.Copy, true);      // (only files of the disk go into an archive)
        return new(Doer.Shell, allowed, true);
    }
}
