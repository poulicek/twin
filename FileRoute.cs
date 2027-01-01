namespace Twin;

// The rules for where items may go and what a copy, move, paste, drop or delete then means, for every kind of place: pure, no window.
// FileCommands (keys, menus, clipboard) and the drop target (PaneDrop) ask here; they keep the dialogs and the carrying out. Tests: tests/FileRouteTests.cs.
internal static class FileRoute
{
    // Is the item already in that folder (local or online)?
    public static bool AlreadyIn(string item, string folder) => PaneLocation.ParentOf(item) is { } p && PaneLocation.Same(p, folder);

    // Would a folder go into itself or below itself?
    public static bool IntoItself(string item, bool isDir, string folder)
    {
        if (!isDir) return false;
        string a = item.TrimEnd('\\'), b = folder.TrimEnd('\\');
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase);
    }

    // Is one of these places the other one, or below it? What is looked for in the one would then be found in the other, too.
    public static bool Nested(string a, string b) => IntoItself(a, true, b) || IntoItself(b, true, a);
    public const string NestedWhy = "One of the two folders is inside the other. Open another folder in the other panel";

    // Pasting or copying into the folder an item is already in makes a copy of it ("name - Copy.ext"), never asks to overwrite it; moving there does nothing.
    // Here: those that are copied next to themselves; Others: those that go there as usual.
    public static (List<T> Here, List<T> Others) Split<T>(IEnumerable<T> items, Func<T, string> path, string folder, bool move)
    {
        var here = new List<T>(); var rest = new List<T>();
        foreach (var i in items) (!move && AlreadyIn(path(i), folder) ? here : rest).Add(i);
        return (here, rest);
    }

    // May items from places of these kinds go into a place of kind `to`, with the folders their new names ask for (subFolders)? The one answer for the key, the dialog,
    // the transfer and the drop target. asZip: the items become one archive, which any place can take (only folders below the target still need a place that has them).
    // Why is said to the user. The kinds are those of the places the items are in (an archive file lying in a folder is an item of a Folder).
    public readonly record struct Verdict(bool Ok, string Why = "");
    public static Verdict MayGo(IEnumerable<LocationKind> from, LocationKind to, bool subFolders = false, bool asZip = false)
    {
        if (to == LocationKind.ThisPc) return new(false, "Open a folder first");
        if (subFolders && to == LocationKind.Zip) return new(false, "A folder cannot be added inside an archive here");
        if (!asZip)
            foreach (var kind in from.Distinct())
                if (to == LocationKind.Zip && kind == LocationKind.Zip) return new(false, "Copying between archives is not supported");
                else if ((to, kind) is (LocationKind.Zip, LocationKind.Online) or (LocationKind.Online, LocationKind.Zip)) return new(false, "Archives and online drives cannot be combined");
        return new(true);
    }

    // Items of an online service dragged from a Twin panel, or local files dragged onto an online folder (`online` empty), dropped into `dir`:
    // nothing into itself, nothing moved to where it is (Ctrl copies there), otherwise Ctrl copies, Shift moves, and without a key items of one account move
    // within it and everything else is copied (to another account or drive, like Explorer between drives). From a device everything is copied, whatever the keys. Copy / Move as allowed by the source.
    public static DragDropEffects OnlineDrop(IReadOnlyList<(string Path, bool IsDir)> online, bool anyFiles, string dir, bool ctrl, bool shift, DragDropEffects allowed)
    {
        if (!anyFiles && online.Count == 0) return DragDropEffects.None;
        if (online.Any(o => IntoItself(o.Path, o.IsDir, dir))) return DragDropEffects.None;
        if (!ctrl && online.Count > 0 && online.All(o => AlreadyIn(o.Path, dir))) return DragDropEffects.None;
        var want = ctrl || online.Any(o => OnlinePath.IsDevice(o.Path)) ? DragDropEffects.Copy : shift ? DragDropEffects.Move
            : online.Count > 0 && OnlinePath.Is(dir) && online.All(o => OnlineServices.AccountOf(o.Path) == OnlineServices.AccountOf(dir)) ? DragDropEffects.Move : DragDropEffects.Copy;
        return allowed.HasFlag(want) ? want : allowed.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    // Local files dropped on a local folder: a folder on itself never; moving them all to the folder they are in is pointless, unless a key or the right
    // button asks for something else there (a copy, a shortcut, the menu).
    public static bool PointlessDrop(IReadOnlyList<string> files, string dir, bool keyOrMenu) =>
        files.Any(f => PaneLocation.Same(f, dir)) || !keyOrMenu && files.Count > 0 && files.All(f => AlreadyIn(f, dir));

    // What deleting asks, by the place: online = the service's bin or trash; an archive and "for good" cannot be undone.
    public static (string Question, string Button) Delete(LocationKind kind, bool permanent, string count, string service = "", string goesTo = "") => kind switch
    {
        LocationKind.Online => ($"Delete from {service}? The items go to its {goesTo}.", "Delete"),
        LocationKind.Zip => ("Delete from the archive? This cannot be undone.", "Delete"),
        _ when permanent => ($"Permanently delete {count}? This cannot be undone.", "Delete"),
        _ => ($"Move {count} to the Recycle Bin?", "Recycle"),
    };
}
