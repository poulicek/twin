namespace Twin;

// How large the thumbnails under a line of text are and how they stand beside and below each other. Pure. Tests: tests/ThumbRowTests.cs.
internal static class ThumbRow
{
    // A picture of w x h within the room, never larger than it is; of an unknown shape (0 or less) a usual one.
    public static Size Fit(int w, int h, Size most)
    {
        if (w <= 0 || h <= 0) (w, h) = (4000, 3000);
        double k = Math.Min(1, Math.Min((double)most.Width / w, (double)most.Height / h));
        return new(Math.Max(1, (int)Math.Round(w * k)), Math.Max(1, (int)Math.Round(h * k)));
    }

    // From left to right, a new row where the width ends; Whole: the room they take together.
    public static (List<Rectangle> At, Size Whole) Flow(IEnumerable<Size> sizes, int width, int gap)
    {
        var at = new List<Rectangle>();
        int x = 0, y = 0, row = 0, right = 0;
        foreach (var s in sizes)
        {
            if (x > 0 && x + s.Width > width) { x = 0; y += row + gap; row = 0; }
            at.Add(new(new(x, y), s));
            right = Math.Max(right, x + s.Width);
            row = Math.Max(row, s.Height);
            x += s.Width + gap;
        }
        return (at, new(right, y + row));
    }
}
