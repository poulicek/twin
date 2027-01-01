namespace Twin;

// FileCommands: a copy / move with "Skip existing" (no question, whatever is there already), and F5 / F6 on "..", where a filter says which files of the folder are meant.
internal sealed partial class FileCommands
{
    private static string Shown(string path) => OnlinePath.Is(path) ? OnlineServices.Of(path).DisplayName(path) : path;

    // The cursor is on ".." and nothing is marked: the files of this folder and its subfolders that a filter finds.
    private async Task CopyMoveFiltered(RunningWork.Token work, bool move, PaneView src, PaneView dst)
    {
        if (src.InResults || src.Current is not { IsUp: true } || dst.Target.Kind == LocationKind.Favorites || dst.InResults && !dst.InBrought) return;
        string root = dst.Target.Path, source = src.Path, verb = move ? "Move" : "Copy";
        if (FileRoute.Nested(source, root)) { src.ShowMessage(FileRoute.NestedWhy); return; }
        var places = new ItemPlaces();
        if (FileRoute.MayGo(new[] { src.Where.Kind }, dst.Target.Kind) is { Ok: false } no) { src.ShowMessage(no.Why); return; }
        var answer = TransferDialog.Show(_owner, new(verb, "to the other panel:", new(), root, Shown(root))
        {
            Patterns = Patterns, Used = PatternUsed, Forgotten = PatternForgotten, Skip = Kept.SkipInFilter,
            Files = new(source, Shown(source), Kept.ShowHidden, () => Kept.RecentSearches,
                t => Kept.Change(s => SearchSuggestions.Record(s.RecentSearches, t)), t => Kept.Change(s => SearchSuggestions.Forget(s.RecentSearches, t))),
        });
        if (answer is not { Found: { } found }) return;
        if (answer.Skip != Kept.SkipInFilter) Kept.Change(s => s.SkipInFilter = answer.Skip);
        Reveal(source, root, move ? "Moved" : "Copied", await CarryFound(work, src, dst, found, answer, root, move, places));
    }

    // What arrived is shown together, whatever folders it went to.
    private void Reveal(string from, string root, string word, List<string> arrived)
    {
        if (arrived.Count == 0 || _owner.IsDisposed) return;
        var now = _active(); var other = _other(now);      // (the panels as they are now: it may have taken long)
        (other != null && Brought.InOther(now.Path, other.Path, from, root) ? other : now).ShowBrought(root, new(word, arrived));
    }

    // The files a filter found, with or without questions as the dialog was answered. Returns the full paths of the files that arrived.
    private async Task<List<string>> CarryFound(RunningWork.Token work, PaneView src, PaneView dst, List<(Entry File, string Path)> found, TransferDialog.Answer answer, string root, bool move, ItemPlaces places)
    {
        var from = found.Select(f => new OnlineItem(f.Path, false, f.File.Time)).ToList();
        if (answer.Skip) return await CarrySkipping(work, src, from, found.Select(f => f.File.Size).ToList(), answer.Where, root, move, places);
        var arrived = await CarryOut(work, src, dst, found.Select(f => f.File).ToList(), from, answer.Where, root, move, places);
        if (places.Place(root).Kind != LocationKind.Folder || places.KindsOf(from).Any(k => k != LocationKind.Folder)) return arrived;
        return await Task.Run(() => Brought.There(found.Select((f, i) => (Path.Combine(root, answer.Where.Path(i)), f.File.Size))));
    }

    // The files of a card, to the folder chosen in the dialog, which is never made: a drive that is away stays away.
    public async void Import(string card, TransferDialog.Answer answer)
    {
        using var work = _work.Start("importing");
        var (pane, root, found) = (_active(), answer.Root, answer.Found!);
        if (!await Task.Run(() => Directory.Exists(root))) { pane.ShowMessage("The folder is no longer there: " + root); work.Failed("The folder is no longer there: " + root); return; }
        Reveal(card, root, "Imported", await CarryFound(work, pane, pane, found, answer, root, false, new ItemPlaces()));
    }

    // The whole transfer without a question: folder to folder in one go (SkipCopy), else one Transfer for each folder. What came of it is said once, for all of it.
    // Returns the full paths of what arrived.
    private async Task<List<string>> CarrySkipping(RunningWork.Token work, PaneView pane, List<OnlineItem> from, List<long> sizes, TransferName.Result where, string root, bool move, ItemPlaces places)
    {
        var gone = new List<string>(); var arrived = new List<string>(); string? said = null; List<(string Name, string Problem)> failed = new();
        try
        {
            var toKind = places.Place(root).Kind; var kinds = places.KindsOf(from);
            if (FileRoute.MayGo(kinds, toKind, where.Dirs.Any(d => d.Length > 0)) is { Ok: false } no) throw new IOException(no.Why);
            if (toKind == LocationKind.Folder && kinds.All(k => k == LocationKind.Folder))
            {
                if (!await Task.Run(() => Directory.Exists(root))) throw new DirectoryNotFoundException("The folder is no longer there: " + root);
                var items = from.Select((f, i) => new SkipCopy.Item(f.Path, f.IsDir, Path.Combine(root, where.Path(i)))).ToList();
                if (move) { var outer = CopyPlan.Outermost(from.Select(f => f.Path).ToList()).ToHashSet(StringComparer.OrdinalIgnoreCase); items.RemoveAll(i => !outer.Contains(i.From)); }      // (results can hold a folder and things inside it)
                using var free = move ? FolderWatch.LetGo(from.Select(f => f.Path).ToList()) : null;
                var r = await WithProgress(ProgressWindow.Doing.Copying, PaneLocation.ParentOf(from[0].Path) ?? "", root, items.Count, p => SkipCopy.Run(items, move, p));
                arrived = r.Arrived; failed = r.Failed; said = CopyPlan.Summary(move, r.Done, r.Skipped, r.Renamed, failed.Count, r.Left, r.Cancelled);
            }
            else
            {
                bool online = OnlinePath.Is(root), cancelled = false; int done = 0, skipped = 0, renamed = 0;
                using var busy = pane.Busy(move ? "Moving…" : "Copying…");
                var known = Enumerable.Range(0, from.Count).ToDictionary(i => from[i].Path, i => sizes[i], StringComparer.OrdinalIgnoreCase);
                var names = Enumerable.Range(0, from.Count).ToDictionary(i => from[i].Path, i => where.Names[i], StringComparer.OrdinalIgnoreCase);
                foreach (var g in Enumerable.Range(0, from.Count).GroupBy(i => where.Dirs[i], StringComparer.OrdinalIgnoreCase))
                {
                    await MakeFolder(CopyPlan.Make(root, g.Key, online));
                    var items = g.Select(i => from[i]).ToList(); var to = CopyPlan.FolderIn(root, g.Key, online); var local = new LocalOriginals(_owner, recycle: true);
                    var plan = await Task.Run(() => Transfer.Plan(items, to, move, null, i => names[i.Path], places, known));
                    Action<string> say = t => _owner.BeginInvoke(() => pane.ShowMessage(t));
                    var r = await WithProgress(ProgressWindow.Doing.Copying, PaneLocation.ParentOf(items[0].Path) ?? "", to, items.Count, p => plan.Run(false, say, p, local));
                    done += r.Done; skipped += r.Skipped; renamed += r.Renamed; gone.AddRange(r.Gone); arrived.AddRange(r.Targets);
                    r.ForgetStopped(); failed.AddRange(r.Failed);
                    if (r.Cancelled) { cancelled = true; break; }
                }
                said = CopyPlan.Summary(move, done, skipped, renamed, failed.Count, 0, cancelled);
            }
        }
        catch (OperationCanceledException) { said = "Cancelled"; }
        catch (Exception ex) { Failed(work, pane, ex); }
        Refresh(gone);
        if (said != null) _owner.BeginInvoke(() => pane.ShowMessage(said));      // (after the progress texts)
        if (failed.Count > 0) { work.Failed(CopyPlan.Problems(failed)); DarkDialog.Info(_owner, move ? "Move" : "Copy", CopyPlan.Problems(failed)); }
        return arrived;
    }
}
