namespace Twin;

// "Something is on its way" indicator of a panel: a thin bar sliding along the status line, the text in the status line and, while an
// online folder has nothing to show yet, a note in the list. Used for everything that waits for OneDrive (listing, download, upload,
// delete, rename, ...). Calls come from the UI thread; several operations can overlap (the last text wins, the bar runs until all end).
internal sealed partial class PaneView
{
    private int _busy;
    private string _busyText = "";
    private double _busyPhase;
    private readonly System.Windows.Forms.Timer _busyTimer = new() { Interval = 30 };

    private sealed class BusyToken(PaneView pane) : IDisposable
    {
        private bool _done;
        public void Dispose() { if (_done) return; _done = true; pane.EndBusy(); }
    }

    private void InitBusy()
    {
        _busyTimer.Tick += (_, _) =>
        {
            _busyPhase = (_busyPhase + 0.02) % 1;
            if (IsHandleCreated) Invalidate(new Rectangle(0, Height - _statH - Px(2), Width, Px(4)));
        };
    }

    public IDisposable Busy(string text)
    {
        _busyText = text;
        if (_busy++ == 0) { _busyPhase = 0; _busyTimer.Start(); }
        Invalidate();
        return new BusyToken(this);
    }

    private void EndBusy()
    {
        if (_busy > 0 && --_busy == 0) { _busyTimer.Stop(); _busyText = ""; }
        Invalidate();
    }

    private void DrawBusy(Graphics g, Palette p)
    {
        if (_busy == 0) return;
        int y = Height - _statH, w = Width - Px(16), seg = w * 3 / 10;
        int x = Px(8) + (int)((w + seg) * _busyPhase) - seg;
        var r = Rectangle.Intersect(new Rectangle(x, y - Px(1), seg, Px(3)), new Rectangle(Px(8), y - Px(1), w, Px(3)));
        if (r.Width > 0) using (var b = new SolidBrush(p.Accent)) g.FillRectangle(b, r);
    }

    // An online folder that has not arrived yet: say so in the empty list.
    private void DrawBusyNote(Graphics g, Palette p)
    {
        if (_busy == 0 || _busyText.Length == 0 || !InOnline || _items.Count > 1) return;
        TextRenderer.DrawText(g, _busyText, _font, new Rectangle(0, RowsTop + _rowH * 2, Width, _rowH), p.Dim,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    public void DebugBusy() { Apply("onedrive:\\Documents", new List<Entry>(), -1, null, false, false); _loadBusy = Busy("Loading from OneDrive Online…"); }      // diagnostic: --busytest

    // Start-up: the panel shows the saved online folder at once (empty, with the indicator) and fills it when OneDrive answers.
    // If the folder cannot be read (signed out, offline, deleted) the panel goes to `fallback`.
    public async void StartOnline(string path, string fallback)
    {
        Apply(path, new List<Entry>(), -1, null, false, false);
        _loadError = false;
        await LoadAsync(path, null, false, false);
        if (_loadError && string.Equals(_path, path, StringComparison.OrdinalIgnoreCase)) Navigate(fallback, null, false);
    }
}
