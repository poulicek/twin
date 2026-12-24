namespace Twin;

// The saves of edited texts, by file, one after another: a file is not opened or renamed while one is under way, and Twin waits for them when it closes.
// What has nothing to tell is forgotten when it is done; a problem stays until it was told (Told), else Wait tells it.
// Tests: tests/TextSavesTests.cs.
internal sealed class TextSaves
{
    public static readonly TextSaves Shared = new();

    private sealed class Under(TextDocument doc)
    {
        public readonly TextDocument Doc = doc;
        public Task<string> Task = null!;
    }

    private readonly Dictionary<string, Under> _under = new(StringComparer.OrdinalIgnoreCase);

    internal int Count { get { lock (_under) return _under.Count; } }

    // Ends when nothing is being saved to the file.
    public Task After(string path) { lock (_under) return _under.TryGetValue(path, out var u) ? u.Task : Task.CompletedTask; }

    public Task<Saved> Save(string path, TextDocument doc)
    {
        var saved = default(Saved);
        return Queue(path, doc, () => { saved = doc.Save(); return ""; }).ContinueWith(_ => saved, TaskScheduler.Default);
    }

    // The last save of a document: "" or what has to be told.
    public Task<string> Finish(string path, TextDocument doc, string name, string keepIn) => Queue(path, doc, () => doc.Finish(name, keepIn));

    // Runs `work` after the saves of the file; the next one waits for it. It ends as `work` does (with what it throws).
    public Task Run(string path, TextDocument doc, Action work)
    {
        Task run;
        lock (_under) run = After(path).ContinueWith(_ => work(), TaskScheduler.Default);
        _ = Queue(path, doc, () => { try { run.Wait(); } catch (AggregateException) { } return ""; });
        return run;
    }

    private Task<string> Queue(string path, TextDocument doc, Func<string> work)
    {
        var under = new Under(doc);
        lock (_under)
        {
            under.Task = After(path).ContinueWith(_ =>
            {
                var problem = work();
                if (problem.Length == 0) lock (_under) Forget(path, under);
                return problem;
            }, TaskScheduler.Default);
            _under[path] = under;
        }
        return under.Task;
    }

    private void Forget(string path, Under under) { if (_under.TryGetValue(path, out var now) && now == under) _under.Remove(path); }

    // The problem a save ended with has been shown.
    public void Told(Task<string> save)
    {
        lock (_under) foreach (var (path, under) in _under.Where(u => u.Value.Task == save).ToList()) Forget(path, under);
    }

    // Waits for the saves under way (Twin is closing); of those that do not end in time a copy of the text is kept. Returns what has to be told.
    public string Wait(TimeSpan limit, string keepIn)
    {
        KeyValuePair<string, Under>[] all;
        lock (_under) all = _under.ToArray();
        Task.WaitAll(all.Select(u => (Task)u.Value.Task).ToArray(), limit);
        return string.Join("\n", all.Select(u => u.Value.Task.IsCompletedSuccessfully ? u.Value.Task.Result
            : $"{Name(u.Key)} not saved in time. Your text is in {u.Value.Doc.KeepCopy(Name(u.Key), keepIn)}").Where(t => t.Length > 0));
    }

    public static string Name(string path) => OnlinePath.Is(path) ? OnlinePath.Leaf(path) : Path.GetFileName(path);
}
