namespace Twin;

// Tells a panel that something changed in the folder it shows. Watching holds the folder: Windows then refuses to rename, move or delete any folder
// above it. So whoever is about to do that to some items calls LetGo first; every watch at or below them pauses until the work is done.
// The owner and LetGo are on the UI thread; `changed` comes from any thread.
internal sealed class FolderWatch(Action changed) : IDisposable
{
    private static readonly List<FolderWatch> All = new();
    private string? _folder; private int _paused; private long _broke = long.MinValue / 2;
    private FileSystemWatcher? _w;
    private readonly Action _changed = changed;

    public bool On => _w != null;

    // null = nothing to watch. Watching the same folder again is fine (after it broke off).
    public void Show(string? folder)
    {
        Stop(); if (folder != _folder) _broke = long.MinValue / 2; _folder = folder;
        if (folder == null) { All.Remove(this); return; }
        if (!All.Contains(this)) All.Add(this);
        if (_paused == 0) Begin();
    }

    private void Begin()
    {
        FileSystemWatcher? w = null;
        try
        {
            w = new FileSystemWatcher(_folder!)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite | NotifyFilters.Attributes,
                IncludeSubdirectories = false,
            };
            w.Created += (_, _) => _changed(); w.Deleted += (_, _) => _changed(); w.Changed += (_, _) => _changed(); w.Renamed += (_, _) => _changed();
            w.Error += (_, e) => Broke(w, e.GetException());
            _w = w; w.EnableRaisingEvents = true;
        }
        catch { w?.Dispose(); _w = null; }
    }

    // Too many changes at once: it goes on, but what happened is not known. Anything else (the folder is gone, the network was away) ends it; the
    // next refresh starts a new one. A place where that fails at once must not be refreshed again and again.
    private void Broke(FileSystemWatcher w, Exception ex)
    {
        if (ex is not InternalBufferOverflowException)
        {
            if (Interlocked.CompareExchange(ref _w, null, w) == w) w.Dispose();
            long now = Environment.TickCount64; if (now - Interlocked.Exchange(ref _broke, now) < 5000) return;
        }
        _changed();
    }

    private void Stop() => Interlocked.Exchange(ref _w, null)?.Dispose();

    public static IDisposable LetGo(IReadOnlyCollection<string> paths)
    {
        var held = All.Where(x => paths.Any(p => Within(x._folder!, p))).ToList();
        foreach (var x in held) { x._paused++; x.Stop(); }
        return new Again(held);
    }

    private static bool Within(string folder, string path) => (folder.TrimEnd('\\') + "\\").StartsWith(path.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    private sealed class Again(List<FolderWatch> held) : IDisposable
    {
        public void Dispose()
        {
            foreach (var x in held) if (--x._paused == 0 && x._folder != null && All.Contains(x)) { if (!x.On) x.Begin(); x._changed(); }      // what happened meanwhile was not seen
            held.Clear();
        }
    }

    public void Dispose() => Show(null);
}
