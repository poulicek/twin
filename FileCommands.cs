namespace Twin;

// Copy, move, delete, pack and paste between the panels, whatever kind of place they show: local folders (the shell does the work), ZIP
// archives (ZipOps) and OneDrive Online (OnlineDrive). The commands act on the active panel; `other` is null while only one panel is shown.
internal sealed class FileCommands
{
    private readonly Form _owner;
    private readonly Func<PaneView> _active;
    private readonly Func<PaneView?> _other;
    private readonly Action<IReadOnlyCollection<string>?> _refresh;      // both panels; the OneDrive items that are gone (search results there cannot look)

    public FileCommands(Form owner, Func<PaneView> active, Func<PaneView?> other, Action<IReadOnlyCollection<string>?> refresh) { _owner = owner; _active = active; _other = other; _refresh = refresh; }

    private readonly List<string> _gone = new();
    private void Refresh() { var gone = _gone.ToArray(); _gone.Clear(); _refresh(gone); }

    // ---- shared steps ------------------------------------------------------------------------------------------------
    private static string Names(List<Entry> items)
    {
        var names = string.Join("\n", items.Take(6).Select(i => (i.IsDir ? "▸ " : "   ") + i.Name));
        return items.Count > 6 ? names + $"\n… and {items.Count - 6} more" : names;
    }

    private static string Count(List<Entry> items) => items.Count == 1 ? "this item" : items.Count + " items";

    private Task Shell(int func, IEnumerable<string> from, string? to) { var h = _owner.Handle; return Task.Run(() => Native.FileOp(h, func, from, to)); }

    private Task Delete(IEnumerable<string> paths, bool recycle) { var h = _owner.Handle; return Task.Run(() => Native.FileOp(h, Native.FO_DELETE, paths, null, recycle, noConfirm: true)); }

    // The second half of a move that Twin does itself (into an archive, an upload): the originals go to the Recycle Bin.
    private Task RecycleSources(IEnumerable<string> paths) => Delete(paths, recycle: true);

    // Uploads, downloads or copies on the server; after a move the local originals are recycled (OneDrive ones are already gone).
    private async Task<List<string>> TransferOnline(List<OnlineDrive.Item> items, string to, bool move, PaneView reporter)
    {
        var done = await Task.Run(() => OnlineDrive.Transfer(items, to, move, t => _owner.BeginInvoke(() => reporter.ShowMessage(t))));
        if (move) _gone.AddRange(done.Where(OnlinePath.Is));
        var local = done.Where(p => !OnlinePath.Is(p)).ToList();
        if (move && local.Count > 0) await RecycleSources(local);
        return done;
    }

    // "name - Copy.ext", then "name - Copy (2).ext"… (like Explorer): the first one that is free
    public static string CopyName(string stem, string ext, Func<string, bool> taken)
    {
        for (int n = 1; ; n++)
        {
            var name = $"{stem} - Copy{(n > 1 ? $" ({n})" : "")}{ext}";
            if (!taken(name)) return name;
        }
    }

    // Copies of `paths` in the folder they are already in; returns the new paths.
    private Task<List<string>> Duplicate(IEnumerable<string> paths, string dir)
    {
        var h = _owner.Handle;
        return Task.Run(() =>
        {
            var made = new List<string>();
            foreach (var p in paths)
            {
                var src = p.TrimEnd('\\'); bool isDir = Directory.Exists(src);
                var name = CopyName(isDir ? Path.GetFileName(src) : Path.GetFileNameWithoutExtension(src), isDir ? "" : Path.GetExtension(src), n => Path.Exists(Path.Combine(dir, n)));
                var copy = Path.Combine(dir, name);
                if (Native.FileOp(h, Native.FO_COPY, new[] { p }, copy, false, true)) made.Add(copy);
            }
            return made;
        });
    }

    // ---- copy / move to the other panel (F5 / F6) --------------------------------------------------------------------
    public async void CopyMove(bool move)
    {
        var src = _active();
        if (_other() is not { } dst) { if (!move) DuplicateSelected(); return; }
        var items = src.Targets();
        if (items.Count == 0) return;
        bool online = src.InOnline || dst.InOnline, zip = src.InZip || dst.InZip;
        if (online && zip) { src.ShowMessage("Archives and OneDrive Online cannot be combined"); return; }
        if (src.InZip && dst.InZip) { src.ShowMessage("Copying between archives is not supported"); return; }
        if (dst.Path.Length == 0) { src.ShowMessage("Open a folder in the other panel first"); return; }      // the source may be results found on all drives
        try
        {
            if (!await (online ? OnlineCopy(src, dst, items, move) : zip ? ZipCopy(src, dst, items, move) : LocalCopy(src, dst, items, move))) return;
        }
        catch (Exception ex) { src.ShowMessage(ex.Message); }
        src.ClearSelection();
        Refresh();
    }

    // Each returns false when the user said no.
    private async Task<bool> LocalCopy(PaneView src, PaneView dst, List<Entry> items, bool move)
    {
        string verb = move ? "Move" : "Copy";
        if (!DarkDialog.Confirm(_owner, verb, $"{verb} {Count(items)} to the other panel?\n\n" + Names(items), verb)) return false;
        await Shell(move ? Native.FO_MOVE : Native.FO_COPY, items.Select(src.PathOf).ToList(), dst.Path);
        return true;
    }

    private async Task<bool> OnlineCopy(PaneView src, PaneView dst, List<Entry> items, bool move)
    {
        string verb = move ? "Move" : "Copy", ing = move ? "Moving…" : "Copying…", to = dst.Path;
        using var busy1 = src.Busy(ing); using var busy2 = dst.Busy(ing);
        var clash = await Task.Run(() => OnlineDrive.Existing(to, items.Select(i => i.Name)));
        var head = $"{verb} {Count(items)} to the other panel?";
        if (clash.Count > 0) head += $"\n{clash.Count} item(s) already exist there and will be overwritten.";
        if (!DarkDialog.Confirm(_owner, verb, head + "\n\n" + Names(items), verb, clash.Count > 0)) return false;
        var done = await TransferOnline(OnlineItems(src, items), to, move, src);
        src.ShowMessage($"{done.Count} item(s) {(move ? "moved" : "copied")}");
        return true;
    }

    private async Task<bool> ZipCopy(PaneView src, PaneView dst, List<Entry> items, bool move)
    {
        if (src.ZipInfo is { } from)
        {
            var to = dst.Path; var list = ZipItems(items);
            var clash = ZipOps.Existing(to, items.Select(i => i.Name));
            if (clash.Count > 0 && !DarkDialog.Confirm(_owner, "Extract", $"{clash.Count} item(s) already exist in the destination and will be overwritten:\n\n" + string.Join("\n", clash.Take(6)), "Overwrite", true)) return false;
            await Task.Run(() => ZipOps.Extract(from.Zip, from.Inner, list, to));
            if (move) await Task.Run(() => ZipOps.Delete(from.Zip, from.Inner, list));
        }
        else if (dst.ZipInfo is { } into) await AddToZip(into, items.Select(src.PathOf).ToList(), move);
        return true;
    }

    private async Task AddToZip((string Zip, string Inner) at, List<string> paths, bool move)
    {
        await Task.Run(() => ZipOps.Add(at.Zip, at.Inner, paths));
        if (move) await RecycleSources(paths);
    }

    private static List<(string Name, bool IsDir)> ZipItems(List<Entry> items) => items.Select(i => (i.Name, i.IsDir)).ToList();
    private static List<OnlineDrive.Item> OnlineItems(PaneView pane, List<Entry> items) => items.Select(i => new OnlineDrive.Item(pane.PathOf(i), i.IsDir, i.Time)).ToList();

    // F5 with one panel: copy the item(s) next to the original ("name - Copy.ext"); a single copy goes straight into rename
    private async void DuplicateSelected()
    {
        var pane = _active(); var items = pane.Targets();
        if (pane.InOnline) { pane.ShowMessage(pane.Where.Refusal!); return; }
        if (items.Count == 0 || pane.InZip || pane.Path.Length == 0) return;
        var made = new List<string>();
        try { made = await Duplicate(items.Select(pane.PathOf).ToList(), pane.Path); }
        catch (Exception ex) { pane.ShowMessage(ex.Message); }
        if (made.Count == 1) pane.RefreshThenRename(Path.GetFileName(made[0])); else Refresh();
    }

    // ---- delete --------------------------------------------------------------------------------------------------------
    public async void DeleteItems(bool permanent, List<Entry>? only = null)
    {
        var src = _active();
        var items = only ?? src.Targets();
        if (items.Count == 0) return;
        var (head, button) = src.InOnline ? ("Delete from OneDrive? The items go to the OneDrive recycle bin.", "Delete")
            : src.InZip ? ("Delete from the archive? This cannot be undone.", "Delete")
            : permanent ? ($"Permanently delete {Count(items)}? This cannot be undone.", "Delete")
            : ($"Move {Count(items)} to the Recycle Bin?", "Recycle");
        if (!DarkDialog.Confirm(_owner, "Delete", head + "\n\n" + Names(items), button, true)) return;
        var paths = items.Select(src.PathOf).ToList();
        using var busy = src.InOnline ? src.Busy("Deleting…") : null;
        try
        {
            if (src.InOnline) foreach (var p in paths) { await Task.Run(() => OnlineDrive.Delete(p)); _gone.Add(p); }
            else if (src.ZipInfo is { } zip) await Task.Run(() => ZipOps.Delete(zip.Zip, zip.Inner, ZipItems(items)));
            else await Delete(paths, recycle: !permanent);
        }
        catch (Exception ex) { src.ShowMessage(ex.Message); }
        Refresh();
    }

    // ---- ZIP archives --------------------------------------------------------------------------------------------------
    // Alt+F5: pack the marked items into a new .zip next to them
    public async void Compress(List<Entry>? only = null)
    {
        var src = _active();
        if (src.InZip || src.Path.Length == 0) { src.ShowMessage("Open a normal folder first"); return; }
        var items = only ?? src.Targets();
        if (items.Count == 0) return;
        var paths = items.Select(src.PathOf).ToList();
        src.ShowMessage("Compressing…");
        try
        {
            var made = await Task.Run(() => ZipOps.Compress(paths));
            src.ClearSelection();
            Refresh();
            src.Navigate(src.Path, Path.GetFileName(made), false);
            src.RenameWhenLoaded(Path.GetFileName(made));
        }
        catch (Exception ex) { src.ShowMessage(ex.Message); }
    }

    public static bool IsZip(Entry e) => !e.IsDir && !e.IsUp && !e.IsDrive && e.Ext.Equals("zip", StringComparison.OrdinalIgnoreCase);

    // Alt+F9: unpack the marked .zip files (or the open archive) into a folder named after the archive; `here` = into the current folder
    public async void Extract(bool here, List<Entry>? only = null)
    {
        var src = _active(); var zips = new List<string>(); string? dirHere;
        if (src.ZipInfo is { } zi) { zips.Add(zi.Zip); dirHere = Path.GetDirectoryName(zi.Zip); }
        else
        {
            foreach (var e in only ?? src.Targets()) if (IsZip(e)) zips.Add(src.PathOf(e));
            dirHere = src.Path;
        }
        if (zips.Count == 0) { src.ShowMessage("Select a .zip file first"); return; }
        src.ShowMessage("Extracting…");
        string? last = null;
        try
        {
            await Task.Run(() =>
            {
                foreach (var z in zips)
                {
                    var dest = here ? dirHere! : ZipOps.FolderFor(z);
                    ZipOps.ExtractAll(z, dest); last = dest;
                }
            });
        }
        catch (Exception ex) { src.ShowMessage(ex.Message); return; }
        src.ClearSelection();
        Refresh();
        if (!here && last != null && !src.InZip) src.Navigate(src.Path, Path.GetFileName(last), false);
        src.ShowMessage("Extracted");
    }

    // ---- clipboard -----------------------------------------------------------------------------------------------------
    public void Copy(bool cut, List<Entry>? only = null)
    {
        var src = _active();
        var items = only ?? src.Targets();
        if (items.Count == 0) return;
        if (src.InOnline) Clip.SetOnline(OnlineItems(src, items), cut);
        else if (src.ZipInfo is { } zi)
        {
            // from an archive: unpack to a temp folder and put those files on the clipboard (always a copy)
            cut = false;
            try
            {
                var tmp = Path.Combine(Path.GetTempPath(), "Twin", "clip", Guid.NewGuid().ToString("N"));
                ZipOps.Extract(zi.Zip, zi.Inner, ZipItems(items), tmp);
                Clip.SetFiles(items.Select(i => Path.Combine(tmp, i.Name)), cut);
            }
            catch (Exception ex) { src.ShowMessage(ex.Message); return; }
        }
        else Clip.SetFiles(items.Select(src.PathOf), cut);
        src.ShowMessage($"{(cut ? "Cut" : "Copied")} {items.Count} item(s)" + (src.InOnline ? " from OneDrive" : ""));
    }

    public async void Paste()
    {
        var pane = _active();
        if (pane.Path.Length == 0) return;
        if (Clip.Get() is not { } clip)
        {
            // Salamander: Ctrl+V with a path on the clipboard goes there
            if (!pane.InZip && Clip.TextLine() is { } text && Places.Resolve(text, pane.Path) is { } r) pane.Navigate(r.Dir, r.Focus);
            return;
        }
        if (pane.InOnline || clip.Online != null)
        {
            if (!pane.InZip && await PasteOnline(pane, pane.Path, clip.Items, clip.Cut) && clip.Cut) Clip.Clear();
            return;
        }
        var made = new List<string>(); bool onlyCopies = false;
        try
        {
            if (pane.ZipInfo is { } zip) await AddToZip(zip, clip.Paths, clip.Cut);
            else
            {
                // copying into the folder the item is already in makes a copy ("name - Copy.ext") instead of asking to overwrite; moving there does nothing
                var here = clip.Paths.ToLookup(f => PaneLocation.Same(Path.GetDirectoryName(f.TrimEnd('\\')) ?? "", pane.Path));
                var from = here[false].ToList(); onlyCopies = from.Count == 0;
                string to = pane.Path;
                if (from.Count > 0) await Shell(clip.Cut ? Native.FO_MOVE : Native.FO_COPY, from, to);
                if (!clip.Cut) made = await Duplicate(here[true], to);
            }
        }
        catch (Exception ex) { pane.ShowMessage(ex.Message); }
        if (clip.Cut) Clip.Clear();
        if (onlyCopies && made.Count == 1) { pane.RefreshThenRename(Path.GetFileName(made[0])); _other()?.Refresh2(); } else Refresh();
    }

    // Items dropped on a OneDrive folder `dir` of a panel (local files are uploaded, OneDrive items copied or moved on the server).
    public async void DropOnline(PaneView pane, string dir, List<OnlineDrive.Item> items, bool move) => await PasteOnline(pane, dir, items, move);

    // From OneDrive to `to`, or anything into a OneDrive folder. False when the user said no or it failed.
    private async Task<bool> PasteOnline(PaneView pane, string to, List<OnlineDrive.Item> items, bool move)
    {
        using var busy = pane.Busy((move ? "Moving" : "Copying") + "…");
        bool ok = false;
        try
        {
            // copying into the folder an online item is already in makes "name - Copy.ext" instead of doing nothing
            var here = items.ToLookup(i => !move && OnlinePath.Is(i.Path) && PaneLocation.Same(OnlinePath.Parent(i.Path), to));
            var rest = here[false].ToList(); var same = here[true].ToList();
            if (OnlinePath.Is(to))
            {
                var clash = await Task.Run(() => OnlineDrive.Existing(to, rest.Select(i => OnlinePath.Leaf(i.Path))));
                if (clash.Count > 0 && !DarkDialog.Confirm(_owner, "Paste", $"{clash.Count} item(s) already exist there and will be overwritten.\n\n" + string.Join("\n", clash.Take(6).Select(c => "   " + c)), "Overwrite", true)) return false;
            }
            if (same.Count > 0) await Task.Run(() => same.ForEach(s => OnlineDrive.Duplicate(s)));
            int done = same.Count + (rest.Count == 0 ? 0 : (await TransferOnline(rest, to, move, pane)).Count);
            pane.ShowMessage(done == 0 ? "Nothing to paste here" : $"{done} item(s) {(move ? "moved" : "copied")}");
            ok = true;
        }
        catch (Exception ex) { pane.ShowMessage(ex.Message); }
        Refresh();
        return ok;
    }
}
