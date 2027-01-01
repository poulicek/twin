using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Twin;

// "Something is on its way" indicator of a panel: a thin bar sliding along the status line, the text in the status line and, while a
// place has nothing to show yet, a note in the list. Used for everything that waits for OneDrive (listing, download, upload,
// delete, rename, ...). Calls come from the UI thread; several operations can overlap (the last text wins, the bar runs until all end).
internal sealed partial class PaneView
{
    private int _busy;
    private string _busyText = "";
    private const double BusyPeriod = 1600;                    // ms for one pass of the bar
    private readonly Stopwatch _busyClock = new();             // the position comes from the time, so a late frame never slows the bar down
    private BusyLoop? _busyLoop;
    private readonly List<double> _busyFrames = new();         // diagnostic: --busytest
    private bool _busyLog;

    [DllImport("dwmapi.dll")] private static extern int DwmFlush();

    private sealed class BusyToken(PaneView pane) : IDisposable
    {
        private bool _done;
        public void Dispose() { if (_done) return; _done = true; pane.EndBusy(); }
    }

    // One frame per screen refresh: DwmFlush waits for the next composition on a background thread, the frame is painted on the UI thread.
    // (A WinForms timer ticks unevenly, in steps of 15.6 ms, which makes the bar stutter.)
    private sealed class BusyLoop
    {
        public volatile bool Stop;
        private volatile bool _pending;

        public BusyLoop(PaneView pane)
        {
            new Thread(() =>
            {
                long last = Stopwatch.GetTimestamp();
                while (!Stop)
                {
                    if (DwmFlush() != 0 || Stopwatch.GetElapsedTime(last).TotalMilliseconds < 2) Thread.Sleep(8);      // screen off, no composition: do not spin
                    last = Stopwatch.GetTimestamp();
                    if (Stop || _pending || !pane.IsHandleCreated) continue;
                    _pending = true;
                    try { pane.BeginInvoke(() => { _pending = false; if (!Stop) pane.BusyFrame(); }); }
                    catch (InvalidOperationException) { return; }      // the window is gone
                }
            }) { IsBackground = true, Name = "Busy indicator" }.Start();
        }
    }

    // The strip under the status divider: nothing else is ever drawn there, so a frame repaints only this (see OnPaint).
    private Rectangle BusyStrip => new(Px(8), Height - _statH, Math.Max(0, Width - Px(16)), Px(3));

    private void BusyFrame()
    {
        if (!Visible) return;
        if (_busyLog) _busyFrames.Add(_busyClock.Elapsed.TotalMilliseconds);
        Invalidate(BusyStrip);
        Update();
    }

    private void StopBusy() { if (_busyLoop != null) _busyLoop.Stop = true; _busyLoop = null; }

    public IDisposable Busy(string text)
    {
        _busyText = text;
        if (_busy++ == 0) { _busyClock.Restart(); _busyLoop = new BusyLoop(this); }
        Invalidate();
        return new BusyToken(this);
    }

    private void EndBusy()
    {
        if (_busy > 0 && --_busy == 0) { StopBusy(); _busyText = ""; }
        Invalidate();
    }

    private void DrawBusy(Graphics g, Palette p)
    {
        if (_busy == 0) return;
        var strip = BusyStrip;
        float seg = strip.Width * 0.3f, x = strip.X - seg + (float)((strip.Width + seg) * (_busyClock.Elapsed.TotalMilliseconds % BusyPeriod / BusyPeriod));
        var r = RectangleF.Intersect(new RectangleF(x, strip.Y, seg, strip.Height), strip);
        if (r.Width <= 0) return;
        var old = (g.SmoothingMode, g.PixelOffsetMode);
        g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half;      // soft ends: the bar moves by fractions of a pixel
        using (var b = new SolidBrush(p.Accent)) g.FillRectangle(b, r);
        (g.SmoothingMode, g.PixelOffsetMode) = old;
    }

    // A frame of the bar alone; false = something else needs painting too.
    private bool DrawBusyOnly(Graphics g, Palette p, Rectangle clip)
    {
        if (_busy == 0 || !BusyStrip.Contains(clip)) return false;
        using (var b = new SolidBrush(p.Back)) g.FillRectangle(b, clip);
        Gfx.Line(g, p.Stroke, Px(8), Height - _statH, Width - Px(8), Height - _statH);
        DrawBusy(g, p);
        return true;
    }

    // The window is shown before the first place of this panel has been read (a slow drive): it says so, an empty panel would look like an empty folder.
    private bool _shownEarly;
    private bool LateStart => _shownEarly && !_nav.Started;
    public void ShownEarly()
    {
        if (_nav.Started || !_nav.Going) return;
        _shownEarly = true; _loc = PaneLocation.Of(_nav.Path);      // (the address row names it already)
        _loadBusy ??= Busy(LoadingNote(_nav.Path, true)!);
    }

    // What is said while a place is read; null = nothing, a folder of this PC is there at once.
    internal static string? LoadingNote(string path, bool lateStart) =>
        OnlinePath.Is(path) ? "Loading from " + OnlinePath.TitleOf(path) + "…" : lateStart ? "Loading " + PaneLocation.TitleOf(path) + "…" : null;

    // A place that has not arrived yet: say so in the empty list.
    private void DrawBusyNote(Graphics g, Palette p)
    {
        if (_busy == 0 || _busyText.Length == 0 || !InOnline && !LateStart || _items.Count > 1) return;
        TextRenderer.DrawText(g, _busyText, _font, new Rectangle(0, RowsTop + _rowH * 2, Width, _rowH), p.Dim,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    public string BusyStats() => string.Join("\r\n", _busyFrames.Zip(_busyFrames.Skip(1), (a, b) => (b - a).ToString("0.0")));
    public void DebugBusy() { _busyLog = true; Show("onedrive:\\Documents", new(), -1, null); _loadBusy = Busy("Loading from OneDrive…"); }      // diagnostic: --busytest
}
