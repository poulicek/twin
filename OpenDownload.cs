namespace Twin;

// One file online or in an archive on its way to being opened: how far it is, in words for the status line, and the wish to stop it (Esc, or Cancel in the
// progress window, which it passes everything on to). Report comes from the download's thread; changed = the words are different now.
internal sealed class OpenDownload(string name, Action changed, string verb = "Downloading") : IWorkProgress
{
    private volatile bool _stop;
    public IWorkProgress? Window { get; set; }
    public string Text { get; private set; } = Words(verb, name, 0, 0);

    public void Stop() => _stop = true;
    public bool Cancelled => _stop || Window?.Cancelled == true;

    public void Report(long done, long total)
    {
        Window?.Report(done, total);
        var now = Words(verb, name, done, total);
        if (now != Text) { Text = now; changed(); }
    }

    // the percent where the server says the size, else what has arrived
    private static string Words(string verb, string name, long done, long total) =>
        verb + " " + name + "…" + (total > 0 ? $" {done * 100 / total} %" : done > 0 ? " " + Native.FormatSize(done) : "");
}
