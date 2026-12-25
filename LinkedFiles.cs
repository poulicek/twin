namespace Twin;

// The files the links of a shown text lead to, and what is known of them. A file is only looked at in the background, and only where LinkTarget.MayShow
// lets it; a late answer about another text is dropped. Used from one thread (the host's). Tests: tests/LinkedFilesTests.cs.
// `note`: the text's own path now. `find` blocks; `shapes` reads the sizes of pictures before the news is told; `wait` waits that many milliseconds.
internal sealed class LinkedFiles(Func<string> note, Func<List<string>, Dictionary<string, Found>> find, Func<List<(Entry File, string Path)>, Task> shapes, Func<int, Task> wait)
{
    private readonly Dictionary<string, string?> _leads = new();      // an address -> the file it leads to (null: none that is looked at)
    private readonly Dictionary<string, Found> _files = new(StringComparer.OrdinalIgnoreCase);      // what is known of them (nothing: not yet)
    private readonly HashSet<string> _due = new(StringComparer.OrdinalIgnoreCase);      // to be asked for, once the wait is over
    private readonly HashSet<string> _linked = new(StringComparer.OrdinalIgnoreCase);      // the files the text has links to now
    private bool _lookingAgain;
    private int _asked;      // counts the texts

    public event Action? Changed;      // something became known that was not

    // Another text: all is asked anew.
    public void Forget()
    {
        _asked++;
        _leads.Clear(); _files.Clear(); _due.Clear(); _linked.Clear(); _lookingAgain = false;
    }

    // What was not there is asked for anew: it may have come just now.
    public void ForgetAbsent()
    {
        foreach (var gone in _files.Where(f => f.Value.File == null).Select(f => f.Key).ToList()) _files.Remove(gone);
    }

    private string? FileOf(string address)
    {
        if (_leads.TryGetValue(address, out var path)) return path;
        var (kind, target) = LinkTarget.Of(address, note());
        return _leads[address] = kind == LinkKind.File && !ArchivePreview.Is(note()) && LinkTarget.MayShow(target, note()) ? target : null;
    }

    // The links of the text are gone through anew.
    public void Begin() => _linked.Clear();

    // One link of the text: the file it leads to, when that is known to be there. What is not known yet is asked for (Changed tells).
    public (string Path, Entry File)? Link(string address)
    {
        if (FileOf(address) is not { } path) return null;
        _linked.Add(path);
        if (_files.TryGetValue(path, out var known)) return known.File is { } file ? (path, file) : null;
        _files[path] = default; _due.Add(path); _ = LookFor();
        return null;
    }

    // It is certain that the link leads to a file that is not there.
    public bool Missing(string address) => FileOf(address) is { } path && _files.TryGetValue(path, out var f) && f.Missing;

    private async Task LookFor()
    {
        if (_due.Count > 1) return;      // (under way)
        int asked = _asked;
        await wait(OnlinePath.Is(note()) ? 700 : 1);      // (all links of the text together; an address being typed is not a question for every letter)
        if (asked != _asked) return;
        foreach (var p in _due) if (!_linked.Contains(p)) _files.Remove(p);
        var paths = _due.Where(_linked.Contains).ToList();
        _due.Clear();
        if (paths.Count > 0) await Look(paths);
    }

    // The files may have changed: those of this PC are looked at again (the listing says so often: not every time).
    public async Task LookAgain()
    {
        if (_lookingAgain || _files.Count == 0 || OnlinePath.Is(note())) return;
        _lookingAgain = true;
        int asked = _asked;
        await wait(400);
        if (asked != _asked) return;
        _lookingAgain = false;
        await Look(_linked.Where(p => !_due.Contains(p)).ToList());
    }

    private async Task Look(List<string> paths)
    {
        int asked = _asked;
        var found = await Task.Run(() => find(paths));
        if (asked != _asked) return;
        // what is as it was keeps its entry, whose shape is known
        foreach (var (p, f) in found.ToList()) if (_files.TryGetValue(p, out var was) && was.File is { } a && f.File is { } b && a.Size == b.Size && a.Time == b.Time) found[p] = was;
        await shapes(found.Where(f => f.Value.File != null && LinkTarget.IsMedia(f.Key)).Select(f => (f.Value.File!, f.Key)).ToList());      // (first, so that the text moves once)
        if (asked != _asked) return;
        bool news = false;
        foreach (var (p, f) in found) { news |= !_files.TryGetValue(p, out var was) || was != f; _files[p] = f; }
        if (news) Changed?.Invoke();
    }
}
