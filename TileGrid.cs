namespace Twin;

// The pictures a gallery shows: files of a kind that has a thumbnail to look at.
internal static class Pictures
{
    private static readonly HashSet<string> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        "jpg", "jpeg", "jpe", "jfif", "png", "gif", "bmp", "tif", "tiff", "webp", "heic", "heif", "avif", "ico", "svg",
    };

    public static bool Is(Entry e) => !e.IsDir && !e.IsUp && !e.IsDrive && !e.IsNew && Kinds.Contains(e.Ext);
}

// The layout of a gallery: square tiles in rows, as many to a row as fit, all of one width so that the rows end flush; scrolled by pixels.
// Coordinates are those of the area the tiles are drawn in (its top left is 0, 0). No window needed.
internal sealed class TileGrid
{
    public int Width { get; private set; }
    public int Height { get; private set; }
    public int Count { get; private set; }
    public int Wish { get; private set; }          // the tile width the user wants (the real one is a little larger, to fill the row)
    public int Gap { get; private set; }
    public int Pad { get; private set; }           // space around all the tiles
    private int _scroll;

    public void Set(int width, int height, int wish, int count, int gap, int pad)
    {
        (Width, Height, Wish, Count, Gap, Pad) = (width, height, Math.Max(1, wish), Math.Max(0, count), gap, pad);
        _scroll = Math.Clamp(_scroll, 0, MaxScroll);
    }

    public int Cols => Math.Max(1, (Width - 2 * Pad + Gap) / (Wish + Gap));
    public int Tile => Math.Max(1, (Width - 2 * Pad - (Cols - 1) * Gap) / Cols);
    public int Rows => (Count + Cols - 1) / Cols;
    public int Content => Rows == 0 ? 0 : 2 * Pad + Rows * Tile + (Rows - 1) * Gap;
    public int MaxScroll => Math.Max(0, Content - Height);
    public int Scroll { get => _scroll; set => _scroll = Math.Clamp(value, 0, MaxScroll); }
    public void ScrollBy(int pixels) => Scroll = _scroll + pixels;

    private int Left => Pad + Math.Max(0, Width - 2 * Pad - (Cols * Tile + (Cols - 1) * Gap)) / 2;

    // where tile i is (scrolled = as on the screen, else in the whole content)
    public Rectangle RectOf(int i, bool scrolled = true) =>
        new(Left + i % Cols * (Tile + Gap), Pad + i / Cols * (Tile + Gap) - (scrolled ? _scroll : 0), Tile, Tile);

    // the tile at a point (-1 = between tiles, or none)
    public int At(int x, int y)
    {
        int cx = x - Left, cy = y + _scroll - Pad, step = Tile + Gap;
        if (cx < 0 || cy < 0 || cx % step >= Tile || cy % step >= Tile) return -1;
        int col = cx / step, row = cy / step;
        if (col >= Cols) return -1;
        int i = row * Cols + col;
        return i < Count ? i : -1;
    }

    // the tiles that touch a rectangle (in the whole content: this is how a rubber band picks them)
    public IEnumerable<int> Touching(Rectangle r)
    {
        for (int i = 0; i < Count; i++) if (RectOf(i, false).IntersectsWith(r)) yield return i;
    }

    // the tiles that are on the screen
    public (int First, int Last) Visible()
    {
        if (Count == 0) return (0, -1);
        int step = Tile + Gap;
        int a = Math.Max(0, (_scroll - Pad) / step), b = Math.Max(0, (_scroll + Height - Pad) / step);
        return (Math.Min(Count - 1, a * Cols), Math.Min(Count - 1, (b + 1) * Cols - 1));
    }

    // the least scrolling that shows tile i whole
    public void Reveal(int i)
    {
        if (i < 0 || i >= Count) return;
        var r = RectOf(i, false);
        if (r.Top - Pad < _scroll) Scroll = r.Top - Pad;
        else if (r.Bottom + Pad > _scroll + Height) Scroll = r.Bottom + Pad - Height;
    }

    public void Center(int i) { if (i >= 0 && i < Count) Scroll = RectOf(i, false).Top + Tile / 2 - Height / 2; }

    // ---- moving the cursor ----
    public int Before(int c) => Math.Max(0, c - 1);
    public int After(int c) => Math.Min(Count - 1, c + 1);
    public int Up(int c) => c - Cols >= 0 ? c - Cols : c;
    public int Down(int c) => c + Cols < Count ? c + Cols : c / Cols < (Count - 1) / Cols ? Count - 1 : c;      // from the row above a short last row: its last tile
    public int Page(int c, int dir)
    {
        int rows = Math.Max(1, (Height - Pad + Gap) / (Tile + Gap));
        return Math.Clamp(c + dir * rows * Cols, 0, Math.Max(0, Count - 1));
    }

    // ---- the scrollbar ----
    public (int Y, int Height) Thumb(int track, int min)      // Height 0 = everything is visible
    {
        if (MaxScroll == 0) return (0, 0);
        int h = Math.Max(min, (int)((long)track * Height / Content));
        return ((int)((long)Math.Max(0, track - h) * _scroll / MaxScroll), h);
    }

    public void Drag(int from, int by, int track, int min) => Scroll = from + (int)((long)by * MaxScroll / Math.Max(1, track - Thumb(track, min).Height));
}
