namespace Twin;

// Copy, move, delete, pack and paste between the panels, whatever kind of place they show: local folders (the shell does the work), ZIP
// archives (ZipOps) and OneDrive (OnlineDrive). The commands act on the active panel, or on what a menu was opened for (`Aim`: items never go without their panel); `other` is null while only one panel is shown.
internal sealed partial class FileCommands
{
    private readonly Form _owner;
    private readonly Func<PaneView> _active;
    private readonly Func<PaneView, PaneView?> _other;
    private readonly RunningWork _work;                                  // every command here is in it while it runs (closing the window waits)
    private readonly Action<IReadOnlyCollection<string>?> _refresh;      // both panels; the OneDrive items that are gone (search results there cannot look)

    public FileCommands(Form owner, Func<PaneView> active, Func<PaneView, PaneView?> other, Action<IReadOnlyCollection<string>?> refresh, RunningWork work) { _work = work; _owner = owner; _active = active; _other = other; _refresh = refresh; }

    public Func<(List<string> Folders, List<string> Files)>? Patterns;      // the remembered names (as for new items and renaming)
    public Action<string, bool>? PatternUsed, PatternForgotten;
    public required Settings Kept;      // the searches used last, "Skip existing" of a transfer with a filter
    // ---- favorites (FavoritesFolder): the list is edited, the folders stay where they are --------------------------------
    public Action<PaneView, IReadOnlyList<(string Path, bool IsDir)>>? AddFavorites;
    public Action<IReadOnlyList<string>>? RemoveFavorites;

    private void Refresh(IEnumerable<string>? gone = null) => _refresh(gone?.ToArray() ?? Array.Empty<string>());      // gone: the online items that were taken away (search results there cannot look)

    public readonly record struct Aim(PaneView Pane, List<Entry> Items);
    private Aim Of(Aim? given) => given ?? new(_active(), _active().Targets());

    // ---- shared steps ------------------------------------------------------------------------------------------------
    // The shell's copy / move / delete (with its own dialogs). False = cancelled, or not everything was done.
    private async Task<bool> Shell(int func, IReadOnlyCollection<string> from, string? to) { var h = _owner.Handle; using var free = func == Native.FO_MOVE ? FolderWatch.LetGo(from) : null; return await Task.Run(() => Native.FileOp(h, func, from, to)); }

    // The disk side of taking originals away (Originals): the Recycle Bin or, for good, with the folders let go of; Windows' own refusal of a name is a reason, not a crash.
    private sealed class LocalOriginals : Originals.ILocal
    {
        private readonly IntPtr _owner; private readonly bool _recycle;
        public LocalOriginals(Form owner, bool recycle) { _owner = owner.Handle; _recycle = recycle; }      // (the handle is read on the UI thread)
        public string? Unusable(string path) => _recycle && Native.Unusable(path) ? Native.WhyUnusable(path) : null;      // (for good, FileOp deletes such names itself)
        public bool Exists(string path) => Path.Exists(path);
        public bool Recycle(IReadOnlyList<string> paths) { var outer = CopyPlan.Outermost(paths); using var free = FolderWatch.LetGo(outer); return Native.FileOp(_owner, Native.FO_DELETE, outer, null, _recycle, noConfirm: true); }
    }

    // It did not work: the panel says so, and closing the window when finished does not hide it.
    private static void Failed(RunningWork.Token work, PaneView pane, Exception ex) { if (ex is not OperationCanceledException) work.Failed(ex.Message); pane.ShowMessage(ex); }

    // Work on an archive or with OneDrive, with the progress window of Windows (Cancel stops it with an OperationCanceledException).
    private Task<T> WithProgress<T>(ProgressWindow.Doing doing, string from, string to, int items, Func<IWorkProgress, T> work) => ProgressWindow.Run(_owner.Handle, doing, from, to, items, work);

    // Folder to folder. Search results can share a name: the second one arrives as "name (2).ext".
    private async Task<bool> ShellCopy(List<string> from, string to, bool move)
    {
        if (move) from = CopyPlan.Outermost(from);
        if (!await Task.Run(() => Directory.Exists(to))) throw new DirectoryNotFoundException("The folder is no longer there: " + to);      // Windows would make a file of that name
        int func = move ? Native.FO_MOVE : Native.FO_COPY;
        var gone = await Task.Run(() => from.Where(p => !Path.Exists(p)).ToList()); from = from.Except(gone).ToList();      // the others go on, then it is said
        var (first, again) = await Task.Run(() => CopyPlan.ShellBatches(from, Directory.Exists, n => Path.Exists(Path.Combine(to, n))));
        if (first.Count > 0 && !await Shell(func, first, to)) return false;
        foreach (var (p, name) in again) if (!await Shell(func, new[] { p }, Path.Combine(to, name))) return false;
        return gone.Count > 0 ? throw Native.Missing(gone) : true;
    }

    // Folder to folder, with names of their own (the ones that keep theirs go together). An existing folder is not merged into under another name.
    private async Task<bool> ShellCopyAs(List<string> from, List<string> names, string to, bool move)
    {
        var (keep, other) = CopyPlan.ShellNames(from, names, move);
        if (keep.Count > 0 && !await ShellCopy(keep, to, move)) return false;
        int func = move ? Native.FO_MOVE : Native.FO_COPY;
        foreach (var (p, name) in other)
        {
            var target = Path.Combine(to, name);
            if (await Task.Run(() => CopyPlan.NameTaken(Directory.Exists(target), Path.Exists(target), Directory.Exists(p)))) throw new IOException("Already exists: " + name);
            if (!await Shell(func, new[] { p }, target)) return false;
        }
        return true;
    }

    // Everything else: to or from an archive or OneDrive. `question` is asked in any case, otherwise only when files would be overwritten.
    // null = the user said no. Throws when nothing could be done.
    private async Task<Transfer.Result?> Carry(List<OnlineItem> items, string to, bool move, PaneView pane, string title, string? question = null, string names = "", Func<OnlineItem, string>? name = null, ItemPlaces? places = null)
    {
        var plan = await Task.Run(() => Transfer.Plan(items, to, move, null, name, places));
        if (plan.Empty) { pane.ShowMessage("Already there"); return new(); }
        var clash = plan.Clashes; bool? overwrite = true;
        if (clash.Count > 0)
        {
            overwrite = DarkDialog.Ask(_owner, title, CopyPlan.ClashQuestion(clash, question), "Overwrite", "Skip these", true);
        }
        else if (question != null && !DarkDialog.Confirm(_owner, title, question + "\n\n" + names, title)) overwrite = null;
        if (overwrite is not { } yes) return null;
        Action<string> say = t => _owner.BeginInvoke(() => pane.ShowMessage(t));
        Transfer.Result r; var local = new LocalOriginals(_owner, recycle: true);
        try { r = await WithProgress(ProgressWindow.Doing.Copying, PaneLocation.ParentOf(items[0].Path) ?? "", to, items.Count, p => plan.Run(yes, say, p, local)); }
        catch (OperationCanceledException) { pane.ShowMessage("Cancelled, the archive is as it was"); return null; }
        r.ForgetStopped();
        _owner.BeginInvoke(() => pane.ShowMessage(r.Summary(move)));      // after the progress texts
        if (r.Failed.Count > 0) DarkDialog.Info(_owner, title, CopyPlan.Problems(r.Failed));
        return r;
    }

    // Copies of `paths`, each in the folder it is already in; returns the new paths.
    private Task<List<string>> Duplicate(IEnumerable<string> paths)
    {
        var h = _owner.Handle;
        return Task.Run(() =>
        {
            var made = new List<string>(); var gone = new List<string>();
            foreach (var p in paths)
            {
                if (!Path.Exists(p)) { gone.Add(p); continue; }
                var src = p.TrimEnd('\\'); bool isDir = Directory.Exists(src); var dir = Path.GetDirectoryName(src)!;
                var name = CopyPlan.CopyName(Path.GetFileName(src), isDir, n => Path.Exists(Path.Combine(dir, n)));
                var copy = Path.Combine(dir, name);
                if (Native.FileOp(h, Native.FO_COPY, new[] { p }, copy, false, true)) made.Add(copy);
            }
            return gone.Count > 0 ? throw Native.Missing(gone) : made;
        });
    }

    // ---- copy / move to the other panel (F5 / F6) --------------------------------------------------------------------
    public async void CopyMove(bool move, Aim? given = null)
    {
        using var work = _work.Start(move ? "moving" : "copying");
        var (src, items) = Of(given);
        if (_other(src) is not { } dst) { if (!move) DuplicateSelected(src, items); return; }
        if (items.Count == 0) { if (given == null) await CopyMoveFiltered(work, move, src, dst); return; }
        if (dst.InFavorites) { AddFavorites?.Invoke(src, items.Select(i => (src.PathOf(i), i.IsDir)).ToList()); src.ClearSelection(); return; }
        string verb = move ? "Move" : "Copy", root = dst.Path, question = CopyPlan.Question(move, items);
        var from = Items(src, items);      // paths are fixed here: the panels may show something else by the time of the copy
        // where to and under which names: the other panel's folder, then what is typed below it (TransferDialog)
        // a pair of places that takes no plain copy (archive to archive, archive <-> OneDrive) is said before the dialog, which then only offers the archive
        var places = new ItemPlaces(); var kinds = places.KindsOf(from); var toKind = places.Place(root).Kind;      // (asked once: the rules, the dialog and the transfer below share the answers)
        string? zipOnly = FileRoute.MayGo(kinds, toKind) is { Ok: false } plain && FileRoute.MayGo(kinds, toKind, asZip: true).Ok ? plain.Why : null;
        if (TransferDialog.Show(_owner, new(verb, question, items, root, Shown(root))
            {
                Patterns = Patterns, Used = PatternUsed, Forgotten = PatternForgotten, ZipBase = Path.GetFileName(src.Path.TrimEnd('\\')), ZipOnly = zipOnly, PathOf = src.PathOf,
            }) is not { } answer) return;
        if (dst.InBrought) dst.EndSearch(true);      // (the folder itself again: what comes now would not be among what came before)
        var where = answer.Where;
        if (where.Zip is { } zipRel) { await CopyMoveAsZip(work, src, dst, items, from, root, zipRel, move, places); return; }
        if (answer.Skip) { await CarrySkipping(work, src, from, items.Select(i => i.Size).ToList(), where, root, move, places); src.ClearSelection(); return; }
        await CarryOut(work, src, dst, items, from, where, root, move, places);
        src.ClearSelection();
    }

    // The ordinary transfer: one for each folder the items go to, Windows asks about what is there already. Returns where the items arrived, without those Windows copied (it does not tell).
    private async Task<List<string>> CarryOut(RunningWork.Token work, PaneView src, PaneView dst, List<Entry> items, List<OnlineItem> from, TransferName.Result where, string root, bool move, ItemPlaces places)
    {
        var kinds = places.KindsOf(from); var toKind = places.Place(root).Kind; string verb = move ? "Move" : "Copy";
        bool toOnline = toKind == LocationKind.Online, online = toOnline || kinds.Contains(LocationKind.Online), zip = toKind == LocationKind.Zip || kinds.Contains(LocationKind.Zip);
        var gone = new List<string>(); var arrived = new List<string>();
        try
        {
            if (FileRoute.MayGo(kinds, toKind, where.Dirs.Any(d => d.Length > 0)) is { Ok: false } no) throw new IOException(no.Why);
            using var busy1 = online || zip ? src.Busy(move ? "Moving…" : "Copying…") : null; using var busy2 = online ? dst.Busy(move ? "Moving…" : "Copying…") : null;
            // the folders can differ from item to item ([D] is each one's date): one transfer for each folder
            foreach (var g in CopyPlan.Groups(from.Select(f => f.Path).ToList(), items.Select(i => i.Name).ToList(), where.Dirs, where.Names, root, toOnline, online || zip))
            {
                await MakeFolder(g.Make);
                switch (g.Engine)
                {
                    case CopyPlan.Engine.Carry:
                        var byPath = g.Paths.Zip(g.Names).ToDictionary(x => x.First, x => x.Second, StringComparer.OrdinalIgnoreCase);
                        var r = await Carry(g.At.Select(i => from[i]).ToList(), g.To, move, src, verb, null, "", g.Plain ? null : i => byPath[i.Path], places);
                        if (r != null) { gone.AddRange(r.Gone); arrived.AddRange(r.Targets); }
                        if (r is null or { Cancelled: true }) goto done;      // (said no or cancelled: what was carried before is still shown and unmarked)
                        break;
                    case CopyPlan.Engine.Shell: if (!await ShellCopy(g.Paths, g.To, move)) goto done; break;
                    default: if (!await ShellCopyAs(g.Paths, g.Names, g.To, move)) goto done; break;
                }
            }
            done:;
        }
        catch (Exception ex) { Failed(work, src, ex); }
        Refresh(gone);
        return arrived;
    }

    // F5 / F6 "as ZIP", from any place to any place: the items become one archive named `rel` below the other panel's folder. Items that are not on the disk are
    // copied to a temporary folder first (Transfer.Pack); on a disk an archive of that name is never overwritten ("name (2).zip"), elsewhere the archive is carried
    // like any file (clashes are asked). A move takes the originals away (like F8) only once the archive has arrived; a stopped or failed pack leaves them.
    private async Task CopyMoveAsZip(RunningWork.Token work, PaneView src, PaneView dst, List<Entry> items, List<OnlineItem> from, string root, string rel, bool move, ItemPlaces places)
    {
        string verb = move ? "Move" : "Copy", text = move ? "Moving…" : "Copying…";
        var toKind = places.Place(root).Kind; bool toDisk = toKind == LocationKind.Folder; var plan = CopyPlan.AsZip(root, rel, toDisk, dst.InOnline); string dir = plan.Dir, name = plan.Name;
        var takeAway = move ? TakeAway(src, items, from.Select(i => i.Path).ToList(), permanent: false) : null;      // fixed now: the panels may show something else later
        string? stage = null, temp = null, made = null; bool arrived = false; var gone = new List<string>();
        using var busy1 = src.Busy(text); using var busy2 = dst != src && !toDisk ? dst.Busy(text) : null;
        try
        {
            if (FileRoute.MayGo(places.KindsOf(from), toKind, dir.Length > 0, asZip: true) is { Ok: false } no) throw new IOException(no.Why);
            stage = TempCopies.Default.NewFolder("transfer");
            string target, into;
            if (toDisk)
            {
                into = plan.Into; await MakeFolder(plan.Make);
                target = Path.Combine(into, Transfer.FreeName(name, false, n => Path.Exists(Path.Combine(into, n)), first: true));
            }
            else { into = plan.Into; target = Path.Combine(temp = TempCopies.Default.NewFolder("transfer"), name); }
            await WithProgress(ProgressWindow.Doing.Copying, PaneLocation.ParentOf(from[0].Path) ?? "", into, from.Count, p => { Transfer.Pack(from, stage, target, null, p, places); return true; });
            if (toDisk) { made = target; arrived = true; }
            else
            {
                await MakeFolder(plan.Make);
                var r = await Carry(new() { new OnlineItem(target, false, DateTime.Now) }, plan.Into, false, src, verb, null, "", _ => name);
                if (r != null) gone.AddRange(r.Gone);
                arrived = r is { Done: > 0 } && r.Failed.Count == 0;      // (the user said no, or it did not arrive: the originals stay)
            }
            if (arrived && takeAway != null) { var o = await takeAway(); gone.AddRange(o.Gone); StillThere(work, src, o); }
        }
        catch (Exception ex) { Failed(work, src, ex); }
        finally { await Task.Run(() => { foreach (var d in new[] { stage, temp }) try { if (d != null) Directory.Delete(d, true); } catch { } }); }
        if (arrived) src.ClearSelection();
        Refresh(gone);
        if (made != null && PaneLocation.Same(Path.GetDirectoryName(made) ?? "", dst.Path)) dst.Arrived(made);
    }

    // What taking these items away from where they are means (F8, and a move as ZIP): the Recycle Bin, the trash of the service, the archive; Originals decides, a
    // failure is a reason in its result, never an exception. Decided now, done when called.
    private Func<Task<Originals.Result>> TakeAway(PaneView src, List<Entry> items, List<string> paths, bool permanent)
    {
        var zip = src.ZipInfo; var local = new LocalOriginals(_owner, recycle: !permanent);
        var what = items.Select((e, i) => new Originals.Item(paths[i], e.IsDir, e.Name, Entry: zip is { } z ? (z.Zip, z.EntryOf(e)) : null)).ToList();
        if (zip is { } zz) return () => WithProgress(ProgressWindow.Doing.Deleting, zz.Zip, "", what.Count, p => Originals.Remove(what, OnlineServices.Cloud, local, p, deleting: true));
        return () => Task.Run(() => Originals.Remove(what, OnlineServices.Cloud, local, null, deleting: true));
    }

    // The outcome of taking away, said when something stayed (the panel shows it, closing the window does not hide it).
    private static void StillThere(RunningWork.Token work, PaneView pane, Originals.Result r)
    {
        if (r.Failed.Count == 0) return;
        Failed(work, pane, new IOException(r.Failed[0].Name + ": " + r.Failed[0].Problem + (r.Failed.Count > 1 ? $" (and {r.Failed.Count - 1} more)" : "")));
    }

    // The folders an item's new name asks for, made before it arrives.
    private static Task MakeFolder(CopyPlan.Folder? f) => f == null ? Task.CompletedTask
        : f.Online ? Task.Run(() => OnlineServices.Of(f.Root).EnsureFolders(f.Root, f.Parts)) : Task.Run(() => Directory.CreateDirectory(f.Path));

    private static List<OnlineItem> Items(PaneView pane, List<Entry> items) => items.Select(i => new OnlineItem(pane.PathOf(i), i.IsDir, i.Time)).ToList();

    // F5 with one panel: copy the item(s) next to the original ("name - Copy.ext"); a single copy goes straight into rename
    private async void DuplicateSelected(PaneView pane, List<Entry> items)
    {
        using var work = _work.Start("copying");
        if (pane.InOnline) { await PasteItems(pane, pane.Path, Items(pane, items), false, new()); return; }      // (pasting where they are: copies)
        var made = new List<string>();
        try { made = await Duplicate(items.Select(pane.PathOf).ToList()); }
        catch (Exception ex) { Failed(work, pane, ex); }
        Refresh();
        if (made.Count == 1) pane.Arrived(made[0], rename: true);
    }

    // ---- delete --------------------------------------------------------------------------------------------------------
    public async void DeleteItems(bool permanent, Aim? given = null)
    {
        using var work = _work.Start("deleting");
        var (src, items) = Of(given);
        if (items.Count == 0) return;
        if (src.InFavorites)
        {
            var pointed = items.Select(src.PathOf).ToList();
            if (DarkDialog.Confirm(_owner, "Favorites", "Remove from favorites? The folders and files stay where they are.\n\n" + CopyPlan.Names(items), "Remove", false)) RemoveFavorites?.Invoke(pointed);
            return;
        }
        var (head, button) = src.InOnline ? FileRoute.Delete(LocationKind.Online, permanent, CopyPlan.Count(items), OnlineServices.Of(src.Path).Name, OnlineServices.Of(src.Path).DeleteGoesTo)
            : FileRoute.Delete(src.InZip ? LocationKind.Zip : LocationKind.Folder, permanent, CopyPlan.Count(items));
        var paths = items.Select(src.PathOf).ToList(); bool online = src.InOnline; var takeAway = TakeAway(src, items, paths, permanent);      // fixed before the question
        if (!DarkDialog.Confirm(_owner, "Delete", head + "\n\n" + CopyPlan.Names(items), button, true)) return;
        using var busy = online ? src.Busy("Deleting…") : null;
        var gone = new List<string>();
        try { var r = await takeAway(); gone.AddRange(r.Gone); StillThere(work, src, r); }
        catch (Exception ex) { Failed(work, src, ex); }
        Refresh(gone);
    }

    // ---- ZIP archives --------------------------------------------------------------------------------------------------
    // Alt+F5: pack the marked items into a new .zip next to them
    public async void Compress(Aim? given = null)
    {
        var (src, items) = Of(given);
        var paths = items.Select(src.PathOf).ToList();
        if (await Pack(src, paths, p => ZipOps.Compress(paths, p), "Compressing…") is not { } made) return;
        if (items.Any(i => i.Target == null)) src.ClearSelection();      // (the folder that is shown, from "..": the marks in it stay)
        Refresh();
        src.Arrived(made, rename: true);
    }

    // F7 with marked items: they become an archive of the typed name.
    public async void PackAs(PaneView pane, string target, List<string> paths)
    {
        if (await Pack(pane, paths, p => { ZipOps.CreateAt(target, paths, p); return target; }, "Compressing…") is { } made) { Refresh(); pane.Arrived(made); }
    }

    // null = stopped or failed: there is no archive then
    private async Task<string?> Pack(PaneView pane, List<string> paths, Func<IWorkProgress, string> make, string text)
    {
        using var work = _work.Start("compressing"); using var busy = pane.Busy(text);
        var dir = Path.GetDirectoryName(paths[0].TrimEnd('\\')) ?? "";
        try { return await WithProgress(ProgressWindow.Doing.Copying, dir, dir, paths.Count, make); }
        catch (Exception ex) { Failed(work, pane, ex); return null; }
    }

    // Alt+F9: unpack the marked .zip files (or the open archive) into a folder named after the archive; `here` = into the folder the archive is in
    public async void Extract(bool here, Aim? given = null)
    {
        var (src, marked) = Of(given);
        var zips = src.ZipInfo is { } zi ? new List<string> { zi.Zip } : marked.Where(Commands.IsArchive).Select(src.PathOf).ToList();
        bool inside = src.InZip; string? last = null;
        using var work = _work.Start("extracting"); using var busy = src.Busy("Extracting…");
        try
        {
            foreach (var zip in zips)
            {
                var items = await Task.Run(() => PaneLocation.Of(zip).List(true, null).Items.Select(e => new OnlineItem(ArchiveAddress.Root(zip).DisplayOf(e.Name), e.IsDir, e.Time)).ToList());
                var to = here ? Path.GetDirectoryName(zip)! : ZipOps.FolderFor(zip);
                if (!here) Directory.CreateDirectory(to);
                var r = await Carry(items, to, false, src, "Extract");
                if (r is not { Done: > 0 }) { if (!here) try { Directory.Delete(to); } catch { } }      // (only while it is empty)
                else last = to;
                if (r is null or { Cancelled: true }) break;
            }
        }
        catch (Exception ex) { Failed(work, src, ex); Refresh(); return; }
        if (last == null) { src.ShowMessage("Nothing extracted"); Refresh(); return; }
        src.ClearSelection();
        Refresh();
        if (!here && !inside) src.Arrived(last);
    }

    // ---- clipboard -----------------------------------------------------------------------------------------------------
    public async void Copy(bool cut, Aim? given = null)
    {
        var (src, items) = Of(given);
        if (items.Count == 0) return;
        if (src.InOnline) Clip.SetOnline(Items(src, items), cut);
        else if (src.InZip)
        {
            // from an archive: unpack to a temp folder and put those files on the clipboard (always a copy)
            cut = false;
            using var busy = src.Busy("Copying…"); using var work = _work.Start("copying");
            try
            {
                var tmp = TempCopies.Default.NewFolder("clip"); var from = Items(src, items);
                var r = await WithProgress(ProgressWindow.Doing.Copying, src.ZipInfo!.Value.Zip, tmp, from.Count, p => Transfer.Plan(from, tmp, false).Run(true, null, p));
                if (r.Cancelled && r.Left.Count > 0) { src.ShowMessage("Cancelled"); return; }
                if (r.Failed.Count > 0) { src.ShowMessage($"{r.Failed[0].Name}: {r.Failed[0].Problem}"); return; }
                Clip.SetFiles(r.Targets, cut);
            }
            catch (Exception ex) { Failed(work, src, ex); return; }
        }
        else Clip.SetFiles(items.Select(src.PathOf), cut);
        src.ShowMessage(CopyPlan.OnClipboard(cut, items.Count, src.InOnline ? OnlinePath.TitleOf(src.Path) : null));
    }

    // Salamander: Ctrl+V with a path on the clipboard (and no files) goes there; null = nothing of the kind.
    public (string Dir, string? Focus)? PathCopied()
    {
        var pane = _active();
        return Clip.HasItems || pane.Path.Length == 0 || Clip.TextLine() is not { } text ? null : Places.Resolve(text, pane.Path);
    }

    public async void Paste(PaneView? into = null)
    {
        var pane = into ?? _active(); var dir = pane.Path;      // the panel may show something else by the time the copy is done
        if (dir.Length == 0) return;
        using var work = _work.Start("pasting");
        if (Clip.Get() is not { } clip)
        {
            if (!Clip.HasVirtual) return;
            try
            {
                if (CopyPlan.NoVirtualPaste(PaneLocation.Of(dir).Kind, pane.InFavorites) is { } why) throw new IOException(why);
                Clip.PasteVirtual(_owner.Handle, dir);
            }
            catch (Exception ex) { Failed(work, pane, ex); }
            Refresh();
            return;
        }
        if (pane.InFavorites) { AddFavorites?.Invoke(pane, clip.Online != null ? clip.Items.Select(i => (i.Path, i.IsDir)).ToList() : clip.Paths.Select(p => (p, Directory.Exists(p))).ToList()); return; }
        if (CopyPlan.PasteCarried(pane.InOnline, pane.InZip, clip.Online != null))
        {
            var places = new ItemPlaces();
            if (FileRoute.MayGo(places.KindsOf(clip.Items), places.Place(dir).Kind) is { Ok: false } no) { Failed(work, pane, new IOException(no.Why)); return; }      // (said before anything is planned; the clipboard stays as it is)
            if (await PasteItems(pane, dir, clip.Items, clip.Cut, places) is not { } r || !clip.Cut) return;
            // what did not arrive stays cut
            if (!Clip.Holds(clip)) return;
            if (CopyPlan.StillCutAfterTransfer(r).Count == 0) Clip.Clear(); else if (clip.Online != null) Clip.SetOnline(r.Left, true); else Clip.SetFiles(CopyPlan.StillCutAfterTransfer(r), true);
            return;
        }
        var made = new List<string>(); bool onlyCopies = false, all = false;
        try
        {
            // copying into the folder the item is already in makes a copy ("name - Copy.ext") instead of asking to overwrite; moving there does nothing
            var (here, from) = FileRoute.Split(clip.Paths, f => f, dir, move: false);      // (cut and pasted into its own folder: nothing happens to it)
            onlyCopies = from.Count == 0;
            all = from.Count == 0 || await ShellCopy(from, dir, clip.Cut);
            if (!clip.Cut) made = await Duplicate(here);
        }
        catch (Exception ex) { Failed(work, pane, ex); }
        if (clip.Cut && Clip.Holds(clip))
        {
            var left = CopyPlan.StillCutAfterShell(all, clip.Paths, Path.Exists);
            if (left.Count == 0) Clip.Clear(); else Clip.SetFiles(left, true);
        }
        Refresh();
        if (onlyCopies && made.Count == 1) pane.Arrived(made[0], rename: true);
    }

    // Items dropped on a OneDrive folder or an open archive, `dir`.
    public async void Drop(PaneView pane, string dir, List<OnlineItem> items, bool move)
    {
        if (FavoritesFolder.Is(dir)) { AddFavorites?.Invoke(pane, items.Select(i => (i.Path, OnlinePath.Is(i.Path) ? i.IsDir : Directory.Exists(i.Path))).ToList()); return; }
        await PasteItems(pane, dir, items, move, new());
    }

    // From or to OneDrive or an archive. null = the user said no, or it failed.
    private async Task<Transfer.Result?> PasteItems(PaneView pane, string to, List<OnlineItem> items, bool move, ItemPlaces places)
    {
        using var busy = pane.Busy((move ? "Moving" : "Copying") + "…"); using var work = _work.Start(move ? "moving" : "copying");
        Transfer.Result? r = null; var gone = new List<string>();
        try
        {
            // copying into the folder an online item is already in makes "name - Copy.ext" instead of doing nothing
            var (same, rest) = CopyPlan.NextToOriginal(items, to, move);
            if (same.Count > 0) { await Task.Run(() => same.ForEach(s => OnlineServices.Of(s.Path).Duplicate(s))); pane.ShowMessage(CopyPlan.Copied(same.Count)); }
            r = rest.Count == 0 ? new() : await Carry(rest, to, move, pane, "Paste", null, "", null, places);
            if (r != null) gone.AddRange(r.Gone);
        }
        catch (Exception ex) { Failed(work, pane, ex); }
        Refresh(gone);
        return r;
    }
}
