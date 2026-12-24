namespace Twin;

// New items of an online folder that the server may not list yet: shown from the moment they are named, while the request runs
// and until the server lists them too, for 90 s at most after the request finished. Pure: the clock comes in through the constructor.
internal sealed class PendingItems
{
    public sealed class Item { public string Dir = ""; public Entry E = null!; public long Done; }      // Done: when the request finished (0 = still running)

    private readonly Func<long> _now;
    private readonly long _keepMs;
    private readonly int _askMs;
    private readonly List<Item> _items = new();

    public PendingItems(Func<long>? clock = null, long keepMs = 90_000, int askAgainMs = 2500) { _now = clock ?? (() => Environment.TickCount64); _keepMs = keepMs; _askMs = askAgainMs; }

    public int Count => _items.Count;

    // A new item has been named in dir; the request is running.
    public Item Add(string dir, string name, bool isDir)
    {
        var e = new Entry { IsDir = isDir, Size = isDir ? -1 : 0, Time = DateTime.Now, Created = DateTime.Now }; e.Rename(name);
        var it = new Item { Dir = dir, E = e };
        _items.Add(it);
        return it;
    }

    public void Finished(Item it) => it.Done = _now();      // the request is done: the 90 s begin
    public void Remove(Item it) => _items.Remove(it);       // the request failed

    // What Twin deleted or moved away: those paths are no longer pending.
    public void Gone(IReadOnlyCollection<string> paths) => _items.RemoveAll(m => paths.Contains(OnlinePath.Join(m.Dir, m.E.Name)));

    // A listing of folder has come: pending items it already holds (by name, any case) or that are too old are forgotten, the rest of this folder
    // is added to the list. Result: ask again in this many ms (while a finished request waits for the server), or null.
    public int? Merge(string folder, List<Entry> listing)
    {
        long now = _now();
        _items.RemoveAll(m => PaneLocation.Same(m.Dir, folder) && listing.Any(x => x.Name.Equals(m.E.Name, StringComparison.OrdinalIgnoreCase)) || m.Done != 0 && now - m.Done > _keepMs);
        var here = _items.Where(m => PaneLocation.Same(m.Dir, folder)).ToList();
        listing.AddRange(here.Select(m => m.E));
        return here.Any(m => m.Done != 0) ? _askMs : null;
    }
}
