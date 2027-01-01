namespace Twin;

// PaneView: the sizes of folders, counted in the background when asked for (FolderSize).
internal sealed partial class PaneView
{
    private CancellationTokenSource _counting = new();      // folder sizes of the place that is shown
    private HashSet<string> _sizing = new(StringComparer.OrdinalIgnoreCase);      // the folders being counted

    public async void CalcDirSize(Entry e)
    {
        if (!e.IsDir || e.IsUp || e.IsDrive || InZip || InOnline || InFavorites || e.DirSize == FolderSize.Counting) return;
        var full = PathOf(e); var stop = _counting.Token; var sizing = _sizing;
        sizing.Add(full); e.DirSize = FolderSize.Counting; Invalidate();
        long total;
        try { total = await Task.Run(() => FolderSize.Of(full, stop), stop); } catch (OperationCanceledException) { return; }
        if (stop.IsCancellationRequested) return;
        sizing.Remove(full);
        if (_items.Find(x => x.IsDir && !x.IsUp && PathOf(x) == full) is { } now) now.DirSize = total;      // the list may have been read again since
        foreach (var x in _items) if (x.DirSize == FolderSize.Counting && !sizing.Contains(PathOf(x))) x.DirSize = -1;      // renamed meanwhile
        Invalidate();
    }

    public void CalcDirSizes(bool selectedOnly)
    {
        if (selectedOnly && !_items.Any(e => e.IsDir && e.Sel)) selectedOnly = false;
        foreach (var e in _items) if (e.IsDir && Selectable(e) && (!selectedOnly || e.Sel)) CalcDirSize(e);
    }
}
