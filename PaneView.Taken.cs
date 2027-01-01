namespace Twin;

// PaneView: the day pictures and videos were taken (rules: TakenDate), read in the background for what needs it - the shown file, the list by month, a renaming - and the command that
// gives the chosen files that day as their date of creation. Tests: tests/PairPanelTests.cs.
internal sealed partial class PaneView
{
    private readonly HashSet<Entry> _takenAsked = new();
    private readonly List<(Entry E, string Path)> _takenNext = new();      // (the one asked for last is read first: it is the one being looked at)
    private bool _takenRuns;

    private void NeedTaken(IEnumerable<Entry> entries)
    {
        bool disk = !InZip && !InOnline;
        foreach (var e in entries)
        {
            if (TakenDate.Settled(e)) continue;
            if (!disk) { e.TakenKnown = true; continue; }      // (an online drive has said it in its listing)
            if (_takenAsked.Add(e)) _takenNext.Add((e, PathOf(e)));
        }
        if (!_takenRuns && _takenNext.Count > 0) ReadTaken();
    }

    // The list by month needs it of every file.
    private void TakenForList() { if (_list.Filter == PlainFilter.Media) NeedTaken(_list.All.ToList()); }

    private async void ReadTaken()
    {
        _takenRuns = true;
        try
        {
            bool moved = false;
            while (_takenNext.Count > 0)
            {
                int n = Math.Min(32, _takenNext.Count);
                var batch = _takenNext.GetRange(_takenNext.Count - n, n); _takenNext.RemoveRange(_takenNext.Count - n, n);
                var read = await Task.Run(() => batch.Select(b => TakenDate.Read(b.Path)).ToList());
                if (IsDisposed) return;
                for (int i = 0; i < n; i++)
                {
                    var e = batch[i].E; _takenAsked.Remove(e);
                    if (!e.TakenKnown) { (e.Taken, e.TakenKnown) = (read[i], true); moved |= read[i] != default; }
                }
                Invalidate(); Across?.Invoke()?.Invalidate();      // (the header of the view may wait for it)
                if (_takenNext.Count > 0) { var here = _list.All.ToHashSet(); _takenNext.RemoveAll(x => !here.Contains(x.E) && _takenAsked.Remove(x.E)); }      // (another place is open)
                if (_takenNext.Count > 0 || !moved) continue;
                while (_edit.Visible) { await Task.Delay(200); if (IsDisposed) return; }      // (the rows stay where they are while a name is typed)
                moved = false; Resort();
            }
        }
        finally { _takenRuns = false; }
    }

    // A date has changed: the rows follow where they are ordered by it.
    private void Resort()
    {
        if (!PlainList.ByCreation(_list.Filter) && SortKey != ColumnSet.SortKey(Col.Date)) return;
        _list.Sort(); _view.Keep(); Invalidate();
    }

    internal static Func<IWin32Window?, string, bool> AskTaken = (owner, question) => DarkDialog.Confirm(owner!, "Date created", question, "Change");

    public async Task CreatedByTaken(List<Entry> targets)
    {
        var paths = targets.Select(PathOf).ToList();
        try
        {
            TakenDate.Plan plan;
            using (Busy("Reading the dates…")) plan = await Task.Run(() => TakenDate.Look(paths));
            if (IsDisposed) return;
            if (plan.Nothing is { } why) { ShowMessage(why); return; }
            if (!AskTaken(FindForm(), plan.Question)) return;
            List<(string Path, DateTime Taken)> done; string? problem;
            using (Busy("Changing the dates…")) (done, problem) = await Task.Run(() => TakenDate.Carry(plan));
            if (IsDisposed) return;
            var now = done.ToDictionary(d => d.Path, d => d.Taken, StringComparer.OrdinalIgnoreCase);
            foreach (var pane in new[] { this, Across?.Invoke() }.OfType<PaneView>().Distinct())
            {
                if (pane.InOnline || pane.InZip) continue;
                foreach (var e in pane._list.All.Where(e => e.IsItem)) if (now.TryGetValue(pane.PathOf(e), out var t)) e.Created = t;
                pane.Resort(); pane.Invalidate();
            }
            ShowMessage(TakenDate.Said(done.Count, plan.Files.Count, problem));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { if (!IsDisposed) ShowMessage("Dates not changed: " + ex.Message); }
    }
}
