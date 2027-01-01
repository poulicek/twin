using System.Text.RegularExpressions;

namespace Twin;

// PaneView: what opening a row does, wherever the panel is, and the favorites as they are listed and aimed at.
internal sealed partial class PaneView
{
    // Read on the window's thread: it is the settings that are listed (and a favorite that is gone is taken out of them).
    private async Task<(List<Entry> Items, long Free)> ListFavorites(Regex? filter)
    {
        await Task.Yield();
        var items = FavoritesFolder.Entries(Favorites?.Invoke() ?? new());
        if (filter != null) items.RemoveAll(e => !filter.IsMatch(e.Name));
        return (items, -1);
    }

    // Enter and "Open": the marked files together when the cursor is on one of them (Opening), else the item.
    public void OpenAim(Entry? e)
    {
        var files = Opening.Several(e, _list.Marked.ToList(), !InOnline && !InZip && !InFavorites);
        if (files.Count == 0) { Open(e); return; }
        if (files.Count > Opening.AskAbove && !DarkDialog.Confirm(FindForm()!, "Open files", $"Open all {files.Count} marked files?", "Open")) return;
        foreach (var path in files.Select(PathOf).ToList())
            try { Native.Open(path, System.IO.Path.GetDirectoryName(path)); }
            catch (Exception ex) { ShowMessage(ex); }
    }

    // A shortcut to a folder is gone to here; Windows would open it in File Explorer. A target that does not answer is left to Windows.
    private bool FollowedToFolder(Entry e, string path)
    {
        if (!e.Ext.Equals("lnk", StringComparison.OrdinalIgnoreCase)) return false;
        var target = Promptly.Ask(new[] { path }, p => Native.ShortcutTarget(p) is var t && Directory.Exists(t) ? t : "", late: "", failed: "", wait: 1500)[0];
        if (target.Length == 0) return false;
        if (_viewer != null) LeaveView();
        Navigate(target, "..");
        return true;
    }

    public void Open(Entry? e)
    {
        if (e == null) return;
        if (e.IsUp) { if (_viewer != null) LeaveView(); GoUp(); return; }
        if (e.IsAdd) { NewText(); return; }
        var full = PathOf(e);
        // Going somewhere with the view open (its button, Enter while it is the active one): the list that changes is the active one then.
        if (_viewer != null && (e.IsDir || !InOnline && !InZip && Commands.IsArchive(e))) LeaveView();
        if (e.IsDir) { Navigate(full, "..", view: e.Target != null ? FavoriteView?.Invoke(full) : null); return; }
        if (e.Target != null) { OpenTarget(full); return; }
        if (InOnline) { OpenOnlineFile(e, full); return; }
        if (!InZip && Commands.IsArchive(e)) { Navigate(full, ".."); return; }
        if (ZipInfo is { } zi) { ExtractToOpen(e, full, zi); return; }
        if (FollowedToFolder(e, full)) return;
        try { Native.Open(full, _path); }
        catch (Exception ex) { ShowMessage(ex); }
    }

    // A favorite file, wherever it is: an archive opens as a folder, the rest with its program (from online or an archive as a temporary copy).
    public void OpenTarget(string path)
    {
        var e = new Entry(); e.Rename(OnlinePath.Leaf(path));
        if (OnlinePath.Is(path)) OpenOnlineFile(e, path);
        else if (ZipPath.Split(path) is { Inner.Length: > 0 } z) FetchToOpen(e, path, "Extracting", z.Zip, progress => ZipOps.CopyToOpen(z.Zip, z.Inner, progress));
        else if (Commands.IsArchive(e)) { if (_viewer != null) LeaveView(); Navigate(path, ".."); }
        else if (!FollowedToFolder(e, path)) try { Native.Open(path, System.IO.Path.GetDirectoryName(path)!); }
            catch (Exception ex) { ShowMessage(ex); }
    }

    // What Ctrl+D is about: paths of the marked items or the one under the cursor; none = this folder.
    public List<(string Path, bool IsDir)> FavoriteAim() => FavoritesFolder.Aim(Current, _list.Marked).Select(e => (PathOf(e), e.IsDir)).ToList();
}
