namespace Twin;

// Which rows of a list are on the screen. The view follows the cursor until the user scrolls it out of sight; from then on whatever happens to the list
// (a refresh, a new size of the window) leaves the view alone, until the cursor moves. Rows are whole; no window needed.
internal sealed class Viewport(Func<int> count, Func<int> rows, Func<int> cursor)
{
    private int _top, _wheel; private bool _away;      // _wheel: turned, but not yet a whole row (in 1/120 of a row); _away: the cursor was scrolled out of sight

    private int Last => Math.Max(0, count() - Rows);
    private int Rows => Math.Max(1, rows());
    public int Top { get => Math.Clamp(_top, 0, Last); private set => _top = Math.Clamp(value, 0, Last); }
    public bool Shows(int row) => row >= Top && row < Top + Rows;

    // The cursor has moved: it must be seen.
    public void Follow()
    {
        _away = false; int c = cursor(), top = Top;
        Top = c < top ? c : c >= top + Rows ? c - Rows + 1 : top;
    }

    // The list or the window has changed, the cursor has not moved.
    public void Keep() { if (_away) Top = _top; else Follow(); }

    // Another list: the cursor in the middle.
    public void Center() { _wheel = 0; Top = cursor() - Rows / 2; Follow(); }

    public void ScrollTo(int top) { Top = top; _away = !Shows(cursor()); }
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
    public (int Y, int Height) Thumb(int track, int min)      // Height 0 = everything is visible
    {
        if (count() <= Rows) return (0, 0);
        int h = Math.Max(min, (int)((long)track * Rows / count()));
        return ((int)((long)Math.Max(0, track - h) * Top / Last), h);
    }

    public void Drag(int from, int by, int track, int min) => ScrollTo(from + (int)((long)by * Last / Math.Max(1, track - Thumb(track, min).Height)));
}
