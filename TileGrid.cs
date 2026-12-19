namespace Twin;

// The files a gallery shows: pictures and videos, the kinds that have a thumbnail to look at.
internal static class Media
{
    private static readonly HashSet<string> Pictures = new(StringComparer.OrdinalIgnoreCase)
    {
        "jpg", "jpeg", "jpe", "jfif", "png", "gif", "bmp", "tif", "tiff", "webp", "heic", "heif", "avif", "ico", "svg", "raw", "dng", "cr2", "nef", "arw",
    };
    private static readonly HashSet<string> Videos = new(StringComparer.OrdinalIgnoreCase)
    {
        "mp4", "m4v", "mov", "avi", "mkv", "wmv", "webm", "mpg", "mpeg", "mpe", "3gp", "3g2", "flv", "ogv", "vob", "mts", "m2ts",
    };

    // The search that finds them: one wildcard per ending, separated by ";" (the search takes alternatives).
    public static readonly string Query = string.Join(";", Pictures.Concat(Videos).Select(x => "*." + x));

    public static bool Is(Entry e) => Plain(e) && (Pictures.Contains(e.Ext) || Videos.Contains(e.Ext));
    public static bool IsVideo(Entry e) => Plain(e) && Videos.Contains(e.Ext);
    private static bool Plain(Entry e) => !e.IsDir && !e.IsUp && !e.IsDrive && !e.IsNew;

    // How the number of items is told: "3 pictures", "1 video", "12 items" (both kinds).
    public static string Count(IReadOnlyList<Entry> items)
    {
        int v = items.Count(IsVideo), n = items.Count;
        return v == 0 ? (n == 1 ? "1 picture" : n + " pictures") : v == n ? (n == 1 ? "1 video" : n + " videos") : n + " items";
    }
}

// The layout of a gallery: rows of tiles that keep the shape of their picture (a row has one height, its tiles are as wide as their pictures are, and the row is
// scaled so that it ends flush on both sides; a very wide or very tall picture is cropped to a limit). Scrolled by pixels. Coordinates are those of the area
// the tiles are drawn in (its top left is 0, 0). No window needed; the layout is made again whenever something it depends on is different.
internal sealed class TileGrid
{
    public const double MinRatio = 0.6, MaxRatio = 2.2;      // width / height of a tile: more extreme pictures are cropped

    public int Width { get; private set; }
    public int Height { get; private set; }
    public int Count { get; private set; }
    public int Wish { get; private set; }          // the height of a row the user wants (the real one differs a little, to fill the row)
    public int Gap { get; private set; }
    public int Pad { get; private set; }           // space around all the tiles
    private int _scroll;
    private int[] _x = Array.Empty<int>(), _w = Array.Empty<int>(), _row = Array.Empty<int>();
    private readonly List<(int First, int Y, int H)> _rows = new();
    private double[] _ratios = Array.Empty<double>();
    private int _width, _wish, _gap, _pad;

    // ratio(i) = width / height of what tile i shows (any number: it is limited here)
    public void Set(int width, int height, int wish, int gap, int pad, int count, Func<int, double> ratio)
    {
        (Width, Height, Wish, Gap, Pad, Count) = (width, height, Math.Max(1, wish), gap, pad, Math.Max(0, count));
        bool same = _width == Width && _wish == Wish && _gap == Gap && _pad == Pad && _ratios.Length == Count && _row.Length == Count;
        if (_ratios.Length != Count) _ratios = new double[Count];
        for (int i = 0; i < Count; i++)
        {
            double r = ratio(i); r = double.IsFinite(r) && r > 0 ? Math.Clamp(r, MinRatio, MaxRatio) : 1.0;
            if (_ratios[i] != r) same = false;
            _ratios[i] = r;
        }
        if (!same) Layout();
        _scroll = Math.Clamp(_scroll, 0, MaxScroll);
    }

    private void Layout()
    {
        (_width, _wish, _gap, _pad) = (Width, Wish, Gap, Pad);
        _x = new int[Count]; _w = new int[Count]; _row = new int[Count]; _rows.Clear();
        int avail = Math.Max(1, Width - 2 * Pad), y = Pad, i = 0;
        while (i < Count)
        {
            // tiles are added until the row, stretched to the full width, is not higher than wanted
            int j = i; double sum = 0;
            while (j < Count) { sum += _ratios[j]; j++; if ((avail - (j - i - 1) * Gap) / sum <= Wish) break; }
            int n = j - i; double h = (avail - (n - 1) * Gap) / sum;
            if (n > 1 && h < Wish * 0.8)      // too low: perhaps better without the last tile (a taller row)
            {
                double sumLess = sum - _ratios[j - 1], hLess = (avail - (n - 2) * Gap) / sumLess;
                if (Math.Abs(hLess - Wish) < Math.Abs(h - Wish)) { j--; n--; sum = sumLess; h = hLess; }
            }
            bool flush = true;
            if (j >= Count && h > Wish * 1.25) { h = Wish; flush = false; }      // the last row, far from full: the tiles keep the wanted height and the row ends early
            else if (n == 1 && h > Wish * 1.6) { h = Wish; flush = false; }       // a lone tile is not made huge
            int rowH = Math.Max(1, (int)Math.Round(h));
            double x = Pad;
            for (int k = i; k < j; k++)
            {
                double w = _ratios[k] * (flush ? h : rowH);
                int x0 = (int)Math.Round(x), x1 = flush && k == j - 1 ? Pad + avail : (int)Math.Round(x + w);      // (flush: the last tile takes what the rounding left)
                _x[k] = x0; _w[k] = Math.Clamp(x1 - x0, 1, avail); _row[k] = _rows.Count;
                x += w + Gap;
            }
            _rows.Add((i, y, rowH));
            y += rowH + Gap; i = j;
        }
    }

    public int Rows => _rows.Count;
    public int Content => _rows.Count == 0 ? 0 : _rows[^1].Y + _rows[^1].H + Pad;
    public int MaxScroll => Math.Max(0, Content - Height);
    public int Scroll { get => _scroll; set => _scroll = Math.Clamp(value, 0, MaxScroll); }
    public void ScrollBy(int pixels) => Scroll = _scroll + pixels;
    public int RowOf(int i) => i < 0 || i >= Count ? -1 : _row[i];
    private int RowEnd(int row) => row + 1 < _rows.Count ? _rows[row + 1].First : Count;

    // where tile i is (scrolled = as on the screen, else in the whole content)
    public Rectangle RectOf(int i, bool scrolled = true)
    {
        if (i < 0 || i >= Count) return Rectangle.Empty;
        var r = _rows[_row[i]];
        return new Rectangle(_x[i], r.Y - (scrolled ? _scroll : 0), _w[i], r.H);
    }

    // the tile at a point (-1 = between tiles, or none)
    public int At(int x, int y)
    {
        int cy = y + _scroll;
        for (int row = 0; row < _rows.Count; row++)
        {
            var (first, ry, rh) = _rows[row];
            if (cy < ry) return -1;
            if (cy >= ry + rh) continue;
            for (int i = first; i < RowEnd(row); i++) if (x >= _x[i] && x < _x[i] + _w[i]) return i;
            return -1;
        }
        return -1;
    }

    // the tiles that touch a rectangle (in the whole content: this is how a rubber band picks them)
    public IEnumerable<int> Touching(Rectangle r)
    {
        for (int row = 0; row < _rows.Count; row++)
        {
            var (first, ry, rh) = _rows[row];
            if (ry >= r.Bottom) yield break;
            if (ry + rh <= r.Top) continue;
            for (int i = first; i < RowEnd(row); i++) if (_x[i] < r.Right && _x[i] + _w[i] > r.Left) yield return i;
        }
    }

    // the tiles that are on the screen
    public (int First, int Last) Visible()
    {
        if (Count == 0) return (0, -1);
        int a = 0, b = _rows.Count - 1;
        while (a < b && _rows[a].Y + _rows[a].H <= _scroll) a++;
        while (b > a && _rows[b].Y >= _scroll + Height) b--;
        return (_rows[a].First, RowEnd(b) - 1);
    }

    // the least scrolling that shows tile i whole
    public void Reveal(int i)
    {
        if (i < 0 || i >= Count) return;
        var r = RectOf(i, false);
        if (r.Top - Pad < _scroll) Scroll = r.Top - Pad;
        else if (r.Bottom + Pad > _scroll + Height) Scroll = r.Bottom + Pad - Height;
    }

    public void Center(int i) { if (i >= 0 && i < Count) { var r = RectOf(i, false); Scroll = r.Top + r.Height / 2 - Height / 2; } }

    // ---- moving the cursor ----
    public int Before(int c) => Math.Max(0, c - 1);
    public int After(int c) => Math.Min(Count - 1, c + 1);

    // the tile of another row that is nearest to the middle of tile c (c itself when there is no such row)
    private int Over(int c, int row)
    {
        if (c < 0 || c >= Count || row < 0 || row >= _rows.Count) return c;
        int mid = _x[c] + _w[c] / 2, best = _rows[row].First;
        for (int i = _rows[row].First; i < RowEnd(row); i++)
            if (Math.Abs(_x[i] + _w[i] / 2 - mid) < Math.Abs(_x[best] + _w[best] / 2 - mid)) best = i;
        return best;
    }
    public int Up(int c) => Over(c, RowOf(c) - 1);
    public int Down(int c) => Over(c, RowOf(c) + 1);
    public int Page(int c, int dir)      // as many rows as are on the screen
    {
        if (Count == 0) return 0;
        int row = RowOf(c), to = row, h = 0;
        while (to + dir >= 0 && to + dir < _rows.Count && h + _rows[to + dir].H + Gap <= Height - Pad) { to += dir; h += _rows[to].H + Gap; }
        if (to == row) return dir < 0 ? (row > 0 ? Over(c, row - 1) : 0) : (row + 1 < _rows.Count ? Over(c, row + 1) : Count - 1);      // (no room for a whole row, or no row there: the first / last tile)
        return Over(c, to);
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
