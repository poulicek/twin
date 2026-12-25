namespace Twin;

// One online file on its way to being opened: how far it is, in words for the status line, and the wish to stop it (Esc, or Cancel in the
// progress window, which it passes everything on to). Report comes from the download's thread; changed = the words are different now.
internal sealed class OpenDownload(string name, Action changed) : IWorkProgress
{
    private volatile bool _stop;
    public IWorkProgress? Window { get; set; }
    public string Text { get; private set; } = Words(name, 0, 0);

    public void Stop() => _stop = true;
    public bool Cancelled => _stop || Window?.Cancelled == true;

    public void Report(long done, long total)
    {
        Window?.Report(done, total);
        var now = Words(name, done, total);
        if (now != Text) { Text = now; changed(); }
    }

    // the percent where the server says the size, else what has arrived
    private static string Words(string name, long done, long total) =>
        "Downloading " + name + "…" + (total > 0 ? $" {done * 100 / total} %" : done > 0 ? " " + Native.FormatSize(done) : "") + " (Esc cancels)";
}
