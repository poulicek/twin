namespace Twin;

// The bar between the two panels: dragged (only once the mouse has really moved, so a double click is no drag) and double clicked.
internal sealed class SplitBar : Control
{
    private int _from; private bool _drags;
    public event Action<int>? Dragged;       // x in parent coordinates
    public event Action? DoubleClicked;
    public SplitBar() { Cursor = Cursors.SizeWE; SetStyle(ControlStyles.Selectable, false); TabStop = false; }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _from = Left + e.X; _drags = false; }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button != MouseButtons.Left) return;
        _drags |= Math.Abs(Left + e.X - _from) >= SystemInformation.DragSize.Width;
        if (_drags) Dragged?.Invoke(Left + e.X);
    }
    protected override void OnDoubleClick(EventArgs e) { base.OnDoubleClick(e); DoubleClicked?.Invoke(); }
    protected override void OnPaint(PaintEventArgs e) => e.Graphics.Clear(Theme.P.Surround);
}

// How the width is shared: the left panel's part. While one panel shows the F3 view of the other's item it can be enlarged, as far as dragging goes; the user's own
// division comes back when that is switched off or the view closes, and it is the one that is saved. Pure. Tests: tests/SplitRatioTests.cs.
internal sealed class SplitRatio(double saved)
{
    private const double Least = 0.15, Most = 1 - Least;
    private bool? _left;      // the enlarged panel is the left one; null = none is

    public double Own { get; private set; } = Math.Clamp(saved, Least, Most);
    public double Now => _left is { } left ? Limit(left) : Own;
    private static double Limit(bool left) => left ? Most : Least;

    // Also when it was dragged that far.
    public bool Enlarged(bool left) => Now == Limit(left);

    public void Drag(double to)
    {
        _left = null;
        Own = Math.Clamp(to, Least, Most);
        if (Math.Abs(Own - 0.5) < 0.012) Own = 0.5;      // sticky centre
    }

    // On the bar. Unequal widths become equal; an enlarged view ends with that (close()). Equal ones: the view is enlarged. viewLeft: the panel with the view is the left one;
    // null = no view is open. enlarge() says which side is to be enlarged, opening a view for that if there is none.
    public void DoubleClick(bool? viewLeft, Func<bool?> enlarge, Action close)
    {
        if (Now != 0.5)
        {
            bool enlarged = viewLeft is { } side && Enlarged(side);
            _left = null; Own = 0.5;      // (first: what closing ends must not find it enlarged and toggle it again)
            if (enlarged) close();
        }
        else _left = enlarge();      // (null: there is nothing that may be)
    }

    // Enlarged by the button or the double click, not dragged there.
    public bool Commanded(bool left) => _left == left;

    public void Toggle(bool left)
    {
        if (!Enlarged(left)) { _left = left; return; }
        _left = null;
        if (Enlarged(left)) Own = 0.5;      // (dragged there: there is nothing else to go back to)
    }

    public void ViewClosed() => _left = null;

    // The panels changed sides: what was enlarged still is.
    public void Swapped() => _left = !_left;
}

// The way on screen to a division that was not dragged: SplitRatio says where to, this what is shown meanwhile. Times in ms. Pure. Tests: tests/SplitRatioTests.cs.
internal sealed class SplitGlide(double start)
{
    public const double Ms = 180;
    private double _from = start, _to = start, _since;

    public bool Moving { get; private set; }
    public double Shown { get; private set; } = start;

    public static double Ease(double t) => t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;      // ease in and out

    public void Head(double to, double now)
    {
        if (to == _to) return;
        At(now);
        _from = Shown; _to = to; _since = now; Moving = true;
    }

    public double At(double now)
    {
        if (!Moving) return Shown;
        double t = Math.Clamp((now - _since) / Ms, 0, 1);
        Moving = t < 1;
        return Shown = Moving ? _from + (_to - _from) * Ease(t) : _to;
    }

    public void Jump(double to) { Shown = _to = to; Moving = false; }
}
