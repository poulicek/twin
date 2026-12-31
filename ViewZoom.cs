namespace Twin;

// How large the F3 view shows what is in it, in percent: a text of its ordinary size, a picture of the size that fits the view. The steps of the buttons,
// the keys and the wheel, and which part of an enlarged picture is seen. Pure. Tests: tests/ViewZoomTests.cs.
internal static class ViewZoom
{
    public const int Normal = 100, Least = Normal, Most = 500;
    private const int By = 10, Notch = 120;

    public static int Step(int now, int steps, int least = Least) => Math.Clamp(now + steps * By, least, Most);

    // Whole steps out of the wheel's turning; `rest` keeps what is not one yet (a touchpad turns it in small ones).
    public static int Turned(ref int rest, int delta)
    {
        if (Math.Sign(rest) != Math.Sign(delta)) rest = 0;
        rest += delta;
        int steps = rest / Notch;
        rest -= steps * Notch;
        return steps;
    }

    // What a key makes of the size; null = it is no key of the zoom.
    public static int? Press(Keys key, int now, int normal = Normal, int least = Least) => key switch
    {
        Keys.Control | Keys.Oemplus or Keys.Control | Keys.Shift | Keys.Oemplus or Keys.Control | Keys.Add => Step(now, 1, least),
        Keys.Control | Keys.OemMinus or Keys.Control | Keys.Subtract => Step(now, -1, least),
        Keys.Control | Keys.D0 or Keys.Control | Keys.NumPad0 => normal,
        _ => null,
    };

    // ---- a picture: `fit` is its size at 100%, `center` the place of it (0..1 each way) in the middle of the view ----
    public static readonly PointF Middle = new(0.5f, 0.5f);

    // Where the whole picture lies; what is outside the view is not seen. No edge comes further in than it has to.
    public static Rectangle Place(Rectangle view, Size fit, int percent, PointF center)
    {
        int w = Math.Max(1, fit.Width * percent / 100), h = Math.Max(1, fit.Height * percent / 100);
        var c = Within(view.Size, fit, percent, center);
        return new((int)Math.Round(view.X + view.Width / 2.0 - c.X * w), (int)Math.Round(view.Y + view.Height / 2.0 - c.Y * h), w, h);
    }

    public static PointF Within(Size view, Size fit, int percent, PointF center)
    {
        static float One(float c, double seen, double all) => all <= seen ? 0.5f : (float)Math.Clamp(c, seen / all / 2, 1 - seen / all / 2);
        return new(One(center.X, view.Width, fit.Width * percent / 100.0), One(center.Y, view.Height, fit.Height * percent / 100.0));
    }

    // Some of it is out of sight.
    public static bool Cut(Size view, Size fit, int percent) => fit.Width * percent / 100 > view.Width || fit.Height * percent / 100 > view.Height;

    // The picture pushed by so many pixels.
    public static PointF Moved(Size view, Size fit, int percent, PointF center, int dx, int dy) =>
        Within(view, fit, percent, new(center.X - dx * 100f / percent / Math.Max(1, fit.Width), center.Y - dy * 100f / percent / Math.Max(1, fit.Height)));

    // Another size, with what is at `at` staying there (as far as the edges let it).
    public static PointF Around(Rectangle view, Size fit, int from, int to, PointF center, Point at)
    {
        var r = Place(view, fit, from, center);
        double x = Math.Clamp((at.X - r.X) / (double)r.Width, 0, 1), y = Math.Clamp((at.Y - r.Y) / (double)r.Height, 0, 1);
        double w = fit.Width * to / 100.0, h = fit.Height * to / 100.0;
        return Within(view.Size, fit, to, new((float)(x - (at.X - view.X - view.Width / 2.0) / Math.Max(1, w)), (float)(y - (at.Y - view.Y - view.Height / 2.0) / Math.Max(1, h))));
    }
}
