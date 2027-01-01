namespace Twin;

// Where a panel is, where it is going and where it was. Places are read in the background and can be slow, so requests overlap:
//   - what the user asks for wins over a refresh; a refresh asked for meanwhile waits for it
//   - of two things the user asks for, the later one counts
//   - refreshes never pile up or start over: one asked for while one is running comes after it
//   - while a name is being typed (Hold) the list stays as it is; the refresh comes when that is over
// Back / Forward change only when the place has really opened. No window needed; everything is called and answers on one thread.
internal sealed class Navigation(Func<string, Task<(List<Entry> Items, long Free)>> list, Func<string, Task<string?>> nearest)
{
    // A visited place: a folder or the results of a search in it.
    public sealed record Visit(string Path, SearchQuery? Search = null, string? Focus = null)
    {
        public string Label => Search?.Title ?? (Path.Length == 0 ? "This PC" : Path);
    }

    // Refreshed: the same place read again. Visit: where Back / Forward went. Rename: start renaming the item in Focus.
    public sealed record Arrival(string Path, List<Entry> Items, long Free, string? Focus, bool Refreshed, Visit? Visit, bool Rename);

    public string Path { get; private set; } = "";
    public bool Started { get; private set; }            // has shown a place at least once (Path is also set while the first one is on its way)
    public event Action<Arrival>? Arrived;
    public event Action<string>? Failed;                 // text for the user; the panel stays where it is
    public event Action<string>? Refused;                // a place the user asked for that did not open (after Failed)
    public event Action<string?>? Waiting;               // the place being read, null = nothing any more

    private readonly Stack<Visit> _back = new(), _forward = new();
    public IReadOnlyCollection<Visit> Back => _back;         // nearest first
    public IReadOnlyCollection<Visit> Forward => _forward;

    private int _turn;                                   // a new one makes every answer still on its way worthless
    private bool _going, _refreshing, _again, _held, _later;
    private bool _outdated;                              // the list being read has the names from before a rename
    private string? _focus; private bool _rename;        // for the next refresh

    public bool Going => _going;

    private void NewTurn() { _turn++; _refreshing = _again = _outdated = false; }

    // leaving = what Back returns to; null = not remembered. visit = a place with the results to show in it.
    public void Go(string path, string? focus = null, Visit? leaving = null, Visit? visit = null) => _ = Run(path, focus, visit, () =>
    {
        if (leaving == null || !Started || PaneLocation.Same(path, leaving.Path) && leaving.Search == null) return;
        _back.Push(leaving); _forward.Clear();
    }, null, null);

    // Jump to the n-th entry (0 = nearest). One that is gone for good is forgotten, so that the next jump gets past it.
    public void Jump(bool back, int n, Visit here)
    {
        var from = back ? _back : _forward; var to = back ? _forward : _back;
        if (n < 0 || n >= from.Count) return;
        var v = from.ElementAt(n);
        _ = Run(v.Path, null, v, () => { to.Push(here); for (int i = 0; i < n; i++) to.Push(from.Pop()); from.Pop(); },
            () => { var rest = from.Where(x => x != v).Reverse().ToList(); from.Clear(); foreach (var x in rest) from.Push(x); }, null);
    }

    // The first place of the panel: `path`, else the nearest folder above it that exists, else `otherwise`.
    // shown: the panel shows it already, empty; it belongs to the panel from now on, whatever happens to this first reading.
    public void Start(string path, string otherwise, bool shown = false) { Path = path; Started = shown; _ = Run(path, null, null, () => { }, null, otherwise); }

    // The search takes over the list: whatever is still being read is not wanted any more.
    public void Cancel() { bool was = _going || _refreshing; NewTurn(); _going = false; if (was) Waiting?.Invoke(null); }

    public void Hold() => _held = true;
    public void Release() { _held = false; if (!_later) return; _later = false; Refresh(); }

    // focus: put the cursor on this item (a new one), and start renaming it.
    // renamed: items have just got new names; a list read before that would lose their marks.
    public void Refresh(string? focus = null, bool rename = false, bool renamed = false)
    {
        if (renamed && _refreshing) _outdated = true;
        if (focus != null) { _focus = focus; _rename = rename; }
        if (_going || _refreshing) _again = true;
        else if (_held) _later = true;
        else if (Started || Path.Length > 0) _ = Reread();
    }

    private static bool Gone(Exception ex) => ex is DirectoryNotFoundException or DriveNotFoundException or FileNotFoundException;
    private static string Text(string path, Exception ex) => Gone(ex) ? "Not available: " + (path.Length == 0 ? "This PC" : path) : ex.Message;

    private async Task Run(string path, string? focus, Visit? visit, Action opened, Action? gone, string? otherwise)
    {
        NewTurn(); int turn = _turn; _going = true; _focus = null; _rename = false;
        Waiting?.Invoke(path);
        (List<Entry> Items, long Free) r = (new(), -1); Exception? error = null; string? instead = null;
        try { r = await list(path); } catch (Exception ex) { error = ex; }
        if (turn != _turn) return;
        if (error != null && otherwise != null && path.Length > 0)
        {
            try { instead = await nearest(path); } catch { }
            if (turn != _turn) return;
            instead = instead != null && !PaneLocation.Same(instead, path) ? instead : !PaneLocation.Same(otherwise, path) ? otherwise : "";
        }
        _going = false; Waiting?.Invoke(null);
        if (error != null)
        {
            if (Gone(error)) gone?.Invoke();
            Failed?.Invoke(Text(path, error));
            if (otherwise == null) Refused?.Invoke(path);
            if (instead != null) _ = Run(instead, null, null, () => { }, null, instead == otherwise || instead.Length == 0 ? "" : otherwise);
            else if (_again) { _again = false; Refresh(); }
            return;
        }
        bool changed = _again; _again = _later = false;      // (also when it came from elsewhere: what is shown - hidden files, a filter - may have changed)
        if (!PaneLocation.Same(path, Path)) { _focus = null; _rename = false; }      // meant for the place that is left
        opened(); Path = path; Started = true;
        Arrived?.Invoke(new(path, r.Items, r.Free, focus, false, visit, false));
        if (changed && turn == _turn) Refresh();      // it may have changed since it was read
    }

    private async Task Reread()
    {
        int turn = _turn; var path = Path; _refreshing = true; _again = false;
        Waiting?.Invoke(path);
        (List<Entry> Items, long Free) r = (new(), -1); Exception? error = null; string? up = null;
        try { r = await list(path); } catch (Exception ex) { error = ex; }
        if (turn != _turn) return;
        if (error != null && Gone(error)) { try { up = await nearest(path); } catch { } if (turn != _turn) return; }
        _refreshing = false; Waiting?.Invoke(null);
        if (error != null)
        {
            _focus = null; _rename = false; bool more = _again; _again = false;
            Failed?.Invoke(Text(path, error));
            if (up != null && !PaneLocation.Same(up, path)) _ = Run(up, null, null, () => { }, null, ""); else if (more) Refresh();      // the folder was deleted: to the one above. A drive that is gone can come back: stay
            return;
        }
        bool outdated = _outdated; _outdated = false;
        if (_held) { _later = true; _again = false; return; }
        if (outdated) { _again = false; Refresh(); return; }
        string? focus = null; bool rename = false;
        if (!_again) { (focus, rename) = (_focus, _rename); _focus = null; _rename = false; }      // a list that was asked for before the new item was there does not count
        Arrived?.Invoke(new(path, r.Items, r.Free, focus, true, null, rename));
        if (_again && turn == _turn) { _again = false; Refresh(); }
    }
}
