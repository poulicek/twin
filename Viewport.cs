namespace Twin;

// Which rows of a list are on the screen. The view follows the cursor until the user scrolls it out of sight; from then on whatever happens to the list
// (a refresh, a new size of the window) leaves the view alone, until the cursor moves. Rows are whole; no window needed.
// above: how many rows over the cursor's have to be seen with it (the month of a file, which covers the first row while its own is out of sight).
internal sealed class Viewport(Func<int> count, Func<int> rows, Func<int> cursor, Func<int>? above = null)
{
    private int _top, _wheel; private bool _away;      // _wheel: turned, but not yet a whole row (in 1/120 of a row); _away: the cursor was scrolled out of sight

    private int Last => Math.Max(0, count() - Rows);
    private int Rows => Math.Max(1, rows());
    public int Top { get => Math.Clamp(_top, 0, Last); private set => _top = Math.Clamp(value, 0, Last); }
    public bool Shows(int row) => row >= Top && row < Top + Rows;
    private int Above => Rows > 1 ? above?.Invoke() ?? 0 : 0;

    // The cursor has moved: it must be seen.
    public void Follow()
    {
        _away = false; int c = cursor(), top = Top;
        Top = c < top + Above ? c - Above : c >= top + Rows ? c - Rows + 1 : top;
    }

    // The list or the window has changed, the cursor has not moved.
    public void Keep() { if (_away) Top = _top; else Follow(); }

    // Another list: the cursor in the middle.
    public void Center() { _wheel = 0; Top = cursor() - Rows / 2; Follow(); }

    public void ScrollTo(int top) { Top = top; int c = cursor(); _away = !Shows(c) || c < Top + Above; }
    public void Scroll(int by) => ScrollTo(Top + by);

    // delta: 120 = one notch; touchpads and fine wheels send many small ones. lines: rows for a notch, below 0 = a page (Windows settings).
    public void Wheel(int delta, int lines)
    {
        if (_wheel != 0 && _wheel > 0 != delta > 0) _wheel = 0;      // turned back
        _wheel += delta * (lines < 0 ? Rows : Math.Max(1, lines));
        int by = _wheel / 120; _wheel -= by * 120;
        if (by != 0) Scroll(-by);
    }

    // ---- the scrollbar: track = its length in pixels, min = the shortest thumb ----
    public (int Y, int Height) Thumb(int track, int min) => ScrollThumb.Of(count(), Rows, Top, track, min);

    public void Drag(int from, int by, int track, int min) => ScrollTo(from + (int)ScrollThumb.PosAt(by, track - Thumb(track, min).Height, Last, clamp: false));
}

// The thumb of a scrollbar, for the list, the tiles and the text: `content`, `page` and `pos` in any one unit, the rest in pixels.
internal static class ScrollThumb
{
    public static (int Y, int Height) Of(long content, long page, long pos, int track, int min)      // Height 0 = everything is visible
    {
        if (content <= page) return (0, 0);
        int h = Math.Max(min, (int)(track * page / content));
        return ((int)(Math.Max(0, track - h) * Math.Clamp(pos, 0, content - page) / (content - page)), h);
    }

    // Where a place of the content is marked on the track, by something `size` high.
    public static int Mark(long pos, long content, int track, int size) => (int)Math.Clamp(pos * track / Math.Max(1, content), 0, Math.Max(0, track - size));

    // The thumb moved `by` pixels of the `room` it has: that much of `most`, the furthest position.
    public static long PosAt(int by, int room, long most, bool clamp = true) => (clamp ? Math.Clamp(by, 0, Math.Max(1, room)) : by) * most / Math.Max(1, room);
}
