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

    // The shell's copy / move / delete (with its own dialogs). False = cancelled, or not everything was done.
    private Task<bool> Shell(int func, IEnumerable<string> from, string? to) { var h = _owner.Handle; return Task.Run(() => Native.FileOp(h, func, from, to)); }

    private Task<bool> Delete(IEnumerable<string> paths, bool recycle) { var h = _owner.Handle; return Task.Run(() => Native.FileOp(h, Native.FO_DELETE, paths, null, recycle, noConfirm: true)); }

    // Folder to folder. Search results can share a name: the second one arrives as "name (2).ext".
    private async Task<bool> ShellCopy(List<string> from, string to, bool move)
    {
        int func = move ? Native.FO_MOVE : Native.FO_COPY;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var first = new List<string>(); var again = new List<string>();
        foreach (var p in from) (names.Add(OnlinePath.Leaf(p)) ? first : again).Add(p);
        if (!await Shell(func, first, to)) return false;
        foreach (var p in again)
        {
            var name = Transfer.FreeName(OnlinePath.Leaf(p), Directory.Exists(p), n => names.Contains(n) || Path.Exists(Path.Combine(to, n))); names.Add(name);
            if (!await Shell(func, new[] { p }, Path.Combine(to, name))) return false;
        }
        return true;
    }

    // Everything else: to or from an archive or OneDrive. `question` is asked in any case, otherwise only when files would be overwritten.
    // null = the user said no. Throws when nothing could be done.
    private async Task<Transfer.Result?> Carry(List<OnlineDrive.Item> items, string to, bool move, PaneView pane, string title, string? question = null, string names = "")
    {
        var plan = await Task.Run(() => Transfer.Plan(items, to, move));
        if (plan.Empty) { pane.ShowMessage("Already there"); return new(); }
        var clash = plan.Clashes; bool? overwrite = true;
        if (clash.Count > 0)
        {
            var list = string.Join("\n", clash.Take(6).Select(c => "   " + c)) + (clash.Count > 6 ? $"\n… and {clash.Count - 6} more" : "");
            overwrite = DarkDialog.Ask(_owner, title, (question == null ? "" : question + "\n\n") + (clash.Count == 1 ? "This file already exists there:" : $"{clash.Count} files already exist there:") + "\n\n" + list, "Overwrite", "Skip these", true);
        }
        else if (question != null && !DarkDialog.Confirm(_owner, title, question + "\n\n" + names, title)) overwrite = null;
        if (overwrite is not { } yes) return null;
        var r = await Task.Run(() => plan.Run(yes, t => _owner.BeginInvoke(() => pane.ShowMessage(t))));
        _gone.AddRange(r.Gone);
        if (r.Originals.Count > 0 && !await Delete(r.Originals, recycle: true)) r.Failed.Add(("Originals", "copied, but not all of them were removed"));
        _owner.BeginInvoke(() => pane.ShowMessage($"{r.Done} item(s) {(move ? "moved" : "copied")}" + (r.Skipped > 0 ? $", {r.Skipped} skipped" : "")));      // after the progress texts
        if (r.Failed.Count > 0) DarkDialog.Info(_owner, title, $"{r.Failed.Count} item(s) had a problem:\n\n" + string.Join("\n", r.Failed.Take(8).Select(x => $"   {x.Name}: {x.Problem}")) + (r.Failed.Count > 8 ? $"\n… and {r.Failed.Count - 8} more" : ""));
        return r;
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

    // Copies of `paths`, each in the folder it is already in; returns the new paths.
    private Task<List<string>> Duplicate(IEnumerable<string> paths)
    {
        var h = _owner.Handle;
        return Task.Run(() =>
        {
            var made = new List<string>();
            foreach (var p in paths)
            {
                var src = p.TrimEnd('\\'); bool isDir = Directory.Exists(src); var dir = Path.GetDirectoryName(src)!;
                var name = CopyName(isDir ? Path.GetFileName(src) : Path.GetFileNameWithoutExtension(src), isDir ? "" : Path.GetExtension(src), n => Path.Exists(Path.Combine(dir, n)));
                var copy = Path.Combine(dir, name);
                if (Native.FileOp(h, Native.FO_COPY, new[] { p }, copy, false, true)) made.Add(copy);
            }
            return made;
        });
    }

    // ---- copy / move to the other panel (F5 / F6) --------------------------------------------------------------------
    public async void CopyMove(bool move, List<Entry>? only = null)
    {
        var src = _active();
        if (_other() is not { } dst) { if (!move) DuplicateSelected(); return; }
        var items = only ?? src.Targets();
        if (items.Count == 0) return;
        if (dst.Path.Length == 0) { src.ShowMessage("Open a folder in the other panel first"); return; }      // the source may be results found on all drives
        string verb = move ? "Move" : "Copy", to = dst.Path, question = $"{verb} {Count(items)} to the other panel?";
        bool online = src.InOnline || dst.InOnline, zip = src.InZip || dst.InZip;
        var from = Items(src, items);      // paths are fixed here: the panels may show something else by the time of the copy
        try
        {
            if (online || zip)
            {
                using var busy1 = src.Busy(move ? "Moving…" : "Copying…"); using var busy2 = online ? dst.Busy(move ? "Moving…" : "Copying…") : null;
                if (await Carry(from, to, move, src, verb, online ? question : null, Names(items)) == null) return;
            }
            else
            {
                if (!DarkDialog.Confirm(_owner, verb, question + "\n\n" + Names(items), verb)) return;
                await ShellCopy(from.Select(i => i.Path).ToList(), to, move);
            }
        }
        catch (Exception ex) { src.ShowMessage(ex.Message); }
        src.ClearSelection();
        Refresh();
    }

    private static List<OnlineDrive.Item> Items(PaneView pane, List<Entry> items) => items.Select(i => new OnlineDrive.Item(pane.PathOf(i), i.IsDir, i.Time)).ToList();

    // F5 with one panel: copy the item(s) next to the original ("name - Copy.ext"); a single copy goes straight into rename
    private async void DuplicateSelected()
    {
        var pane = _active(); var items = pane.Targets();
        if (pane.InOnline) { pane.ShowMessage(pane.Where.Refusal!); return; }
        if (items.Count == 0 || pane.InZip || pane.Path.Length == 0) return;
        var made = new List<string>();
        try { made = await Duplicate(items.Select(pane.PathOf).ToList()); }
        catch (Exception ex) { pane.ShowMessage(ex.Message); }
        if (made.Count == 1 && PaneLocation.Same(Path.GetDirectoryName(made[0])!, pane.Path)) pane.RefreshThenRename(Path.GetFileName(made[0])); else Refresh();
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
        var paths = items.Select(src.PathOf).ToList(); var zip = src.ZipInfo; bool online = src.InOnline;      // fixed before the question
        if (!DarkDialog.Confirm(_owner, "Delete", head + "\n\n" + Names(items), button, true)) return;
        using var busy = online ? src.Busy("Deleting…") : null;
        try
        {
            if (online) foreach (var p in paths) { await Task.Run(() => OnlineDrive.Delete(p)); _gone.Add(p); }
            else if (zip is { } z) await Task.Run(() => ZipOps.Delete(z.Zip, items.Select(i => (z.Inner.Length == 0 ? i.Name : z.Inner + "/" + i.Name, i.IsDir)).ToList()));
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

    // Alt+F9: unpack the marked .zip files (or the open archive) into a folder named after the archive; `here` = into the folder the archive is in
    public async void Extract(bool here, List<Entry>? only = null)
    {
        var src = _active();
        var zips = src.ZipInfo is { } zi ? new List<string> { zi.Zip } : (only ?? src.Targets()).Where(IsZip).Select(src.PathOf).ToList();
        if (zips.Count == 0) { src.ShowMessage("Select a .zip file first"); return; }
        bool inside = src.InZip; var at = src.Path; string? last = null;
        src.ShowMessage("Extracting…");
        try
        {
            foreach (var zip in zips)
            {
                var items = await Task.Run(() => PaneLocation.Of(zip).List(true, null).Items.Select(e => new OnlineDrive.Item(zip + "\\" + e.Name, e.IsDir, e.Time)).ToList());
                var to = here ? Path.GetDirectoryName(zip)! : ZipOps.FolderFor(zip);
                if (!here) Directory.CreateDirectory(to);
                if (await Carry(items, to, false, src, "Extract") == null) break;
                last = to;
            }
        }
        catch (Exception ex) { src.ShowMessage(ex.Message); Refresh(); return; }
        if (last == null) { src.ShowMessage("Nothing extracted"); return; }
        src.ClearSelection();
        Refresh();
        if (!here && !inside && src.Path == at) src.Navigate(at, Path.GetFileName(last), false);
    }

    // ---- clipboard -----------------------------------------------------------------------------------------------------
    public void Copy(bool cut, List<Entry>? only = null)
    {
        var src = _active();
        var items = only ?? src.Targets();
        if (items.Count == 0) return;
        if (src.InOnline) Clip.SetOnline(Items(src, items), cut);
        else if (src.InZip)
        {
            // from an archive: unpack to a temp folder and put those files on the clipboard (always a copy)
            cut = false;
            try
            {
                var tmp = TempCopies.Default.NewFolder("clip");
                var r = Transfer.Plan(Items(src, items), tmp, false).Run(true);
                if (r.Failed.Count > 0) { src.ShowMessage($"{r.Failed[0].Name}: {r.Failed[0].Problem}"); return; }
                Clip.SetFiles(r.Targets, cut);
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
        if (pane.InOnline || pane.InZip || clip.Online != null)
        {
            if (await PasteItems(pane, pane.Path, clip.Items, clip.Cut) is not { } r || !clip.Cut) return;
            // what did not arrive stays cut
            if (r.Left.Count == 0) Clip.Clear(); else if (clip.Online != null) Clip.SetOnline(r.Left, true); else Clip.SetFiles(r.Left.Select(i => i.Path), true);
            return;
        }
        var made = new List<string>(); bool onlyCopies = false, all = false;
        try
        {
            // copying into the folder the item is already in makes a copy ("name - Copy.ext") instead of asking to overwrite; moving there does nothing
            var here = clip.Paths.ToLookup(f => PaneLocation.Same(Path.GetDirectoryName(f.TrimEnd('\\')) ?? "", pane.Path));
            var from = here[false].ToList(); onlyCopies = from.Count == 0;
            all = from.Count == 0 || await ShellCopy(from, pane.Path, clip.Cut);
            if (!clip.Cut) made = await Duplicate(here[true]);
        }
        catch (Exception ex) { pane.ShowMessage(ex.Message); }
        if (clip.Cut)
        {
            var left = all ? new() : clip.Paths.Where(Path.Exists).ToList();
            if (left.Count == 0) Clip.Clear(); else Clip.SetFiles(left, true);
        }
        if (onlyCopies && made.Count == 1) { pane.RefreshThenRename(Path.GetFileName(made[0])); _other()?.Refresh2(); } else Refresh();
    }

    // Items dropped on a OneDrive folder or an open archive, `dir`.
    public async void Drop(PaneView pane, string dir, List<OnlineDrive.Item> items, bool move) => await PasteItems(pane, dir, items, move);

    // From or to OneDrive or an archive. null = the user said no, or it failed.
    private async Task<Transfer.Result?> PasteItems(PaneView pane, string to, List<OnlineDrive.Item> items, bool move)
    {
        using var busy = pane.Busy((move ? "Moving" : "Copying") + "…");
        Transfer.Result? r = null;
        try
        {
            // copying into the folder an online item is already in makes "name - Copy.ext" instead of doing nothing
            var here = items.ToLookup(i => !move && OnlinePath.Is(i.Path) && PaneLocation.Same(OnlinePath.Parent(i.Path), to));
            var rest = here[false].ToList(); var same = here[true].ToList();
            if (same.Count > 0) { await Task.Run(() => same.ForEach(s => OnlineDrive.Duplicate(s))); pane.ShowMessage($"{same.Count} item(s) copied"); }
            r = rest.Count == 0 ? new() : await Carry(rest, to, move, pane, "Paste");
        }
        catch (Exception ex) { pane.ShowMessage(ex.Message); }
        Refresh();
        return r;
    }
}
