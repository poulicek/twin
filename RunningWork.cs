namespace Twin;

// What a long piece of work tells whoever started it, and the wish to stop it (the window: ProgressWindow.cs; tests have their own).
internal interface IWorkProgress
{
    void Report(long done, long total);
    bool Cancelled { get; }
}

// Counts the bytes of one piece of work. Add throws OperationCanceledException when the user wants to stop (stop: false = only counts).
internal sealed class Meter(IWorkProgress? to, long total)
{
    private long _done;
    public bool Cancelled => to?.Cancelled == true;
    public void Add(long n, bool stop = true)
    {
        _done += n; to?.Report(Math.Min(_done, total), total);
        if (stop) Check();
    }
    public void Check() { if (Cancelled) throw new OperationCanceledException("Cancelled"); }
}

// File work in progress, and what went wrong with it. Closing the window ends the process and would cut the work off in the middle, so the window
// asks here first; when it waits for the end, it must not take the news of a failure with it. UI thread only.
internal sealed class RunningWork
{
    private readonly List<Token> _now = new();
    public sealed class Token(RunningWork all, string what) : IDisposable
    {
        public string What => what;
        public void Failed(string problem) => all.Problem ??= problem;      // the first one
        public void Dispose() => all._now.Remove(this);
    }

    public bool Any => _now.Count > 0;
    public string What => string.Join(", ", _now.Select(t => t.What).Distinct());
    public string? Problem { get; private set; }      // since the last Forget
    public void Forget() => Problem = null;
    public Token Start(string what) { var t = new Token(this, what); _now.Add(t); return t; }
}
