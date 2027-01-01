namespace Twin;

// The files a gallery shows: pictures and videos, the kinds that have a thumbnail to look at.
internal static class Media
{
    private static readonly HashSet<string> Pictures = new(StringComparer.OrdinalIgnoreCase)
    {
        "jpg", "jpeg", "jpe", "jfif", "png", "gif", "bmp", "tif", "tiff", "webp", "heic", "heif", "avif", "ico", "svg", "raw", "dng", "cr2", "nef", "arw",
        "cr3", "hif", "nrw", "orf", "pef", "raf", "rw2", "srw",
    };
    private static readonly HashSet<string> Videos = new(StringComparer.OrdinalIgnoreCase)
    {
        "mp4", "m4v", "mov", "avi", "mkv", "wmv", "webm", "mpg", "mpeg", "mpe", "3gp", "3g2", "flv", "ogv", "vob", "mts", "m2ts",
    };

    // The search that finds them: one wildcard per ending, separated by ";" (the search takes alternatives).
    public static readonly string Query = string.Join(";", Pictures.Concat(Videos).Select(x => "*." + x));

    public static bool Is(Entry e) => Plain(e) && (Pictures.Contains(e.Ext) || Videos.Contains(e.Ext));
    public static bool IsVideo(Entry e) => Plain(e) && Videos.Contains(e.Ext);
    public static bool Is(string file) => Path.GetExtension(file) is { Length: > 1 } e && (Pictures.Contains(e[1..]) || Videos.Contains(e[1..]));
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
    private int[] _group = Array.Empty<int>();      // tiles of one number (not 0) belong together
    private int _width, _wish, _gap, _pad, _groupGap, _headH;
    private IReadOnlyList<(int Item, string Name)> _heads = [];      // the sections: the tile each begins with, and the name above it

    // ratio(i) = width / height of what tile i shows (any number: it is limited here). group(i) = the group it belongs to (0 = none), groupGap = the space between two groups.
    // heads = the sections (months), headH = the height of the name above each: a section begins a row. Not together with groups.
    public void Set(int width, int height, int wish, int gap, int pad, int count, Func<int, double> ratio, int groupGap = 0, Func<int, int>? group = null, IReadOnlyList<(int Item, string Name)>? heads = null, int headH = 0)
    {
        (Width, Height, Wish, Gap, Pad, Count) = (width, height, Math.Max(1, wish), gap, pad, Math.Max(0, count));
        if (group == null) groupGap = gap;
        bool same = _width == Width && _wish == Wish && _gap == Gap && _pad == Pad && _groupGap == groupGap && _ratios.Length == Count && _row.Length == Count;
        heads ??= []; if (heads.Count == 0) headH = 0;
        if (_headH != headH || !ReferenceEquals(_heads, heads) && !_heads.Select(h => h.Item).SequenceEqual(heads.Select(h => h.Item))) same = false;
        (_groupGap, _heads, _headH) = (groupGap, heads, headH);
        if (_ratios.Length != Count) { _ratios = new double[Count]; _group = new int[Count]; }
        for (int i = 0; i < Count; i++)
        {
            int of = group?.Invoke(i) ?? 0; if (_group[i] != of) same = false;
            _group[i] = of;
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
        int y = Pad, i = 0, next = 0;      // (next: the section after the one of tile i)
        while (i < Count)
        {
            if (next < _heads.Count && _heads[next].Item == i) { y += _headH; next++; }
            int end = UnitEnd(i), limit = next < _heads.Count ? _heads[next].Item : Count;
            if (!TooLarge(i, end)) { i = AddRow(i, limit, false, ref y); continue; }
            while (i < end) i = AddRow(i, end, true, ref y);      // rows of its own, filled like those of ordinary tiles
        }
    }

    // What is never split over two rows: a group, or a tile that belongs to none.
    private int UnitEnd(int i) { int j = i + 1; while (j < Count && _group[i] != 0 && _group[j] == _group[i]) j++; return j; }

    // A group whose row would be too low to see anything. A pair is always kept side by side.
    private bool TooLarge(int i, int end)
    {
        if (end - i <= 2) return false;
        double sum = 0; for (int k = i; k < end; k++) sum += _ratios[k];
        return (Width - 2 * Pad - (end - i - 1) * Gap) / sum < Wish * 0.6;
    }

    // One row from tile i on, of whole units (split: of single tiles of one group), at most up to `limit`. Returns where the next row begins.
    private int AddRow(int i, int limit, bool split, ref int y)
    {
        int avail = Math.Max(1, Width - 2 * Pad), extra = split ? 0 : _groupGap - Gap;
        double Height(double sum, int tiles, int units) => (avail - (tiles - 1) * Gap - (units - 1) * extra) / sum;
        // units are added until the row, stretched to the full width, is not higher than wanted
        int j = i, last = i, units = 0; double sum = 0; bool closed = false;
        while (j < limit)
        {
            int end = split ? j + 1 : UnitEnd(j);
            if (units > 0 && TooLarge(j, end) && !split) { closed = true; break; }
            last = j; units++;
            while (j < end) sum += _ratios[j++];
            if (Height(sum, j - i, units) <= Wish) break;
        }
        double h = Height(sum, j - i, units);
        if (units > 1 && h < Wish * 0.8)      // too low: perhaps better without the last one (a taller row)
        {
            double sumLess = sum; for (int k = j - 1; k >= last; k--) sumLess -= _ratios[k];
            double hLess = Height(sumLess, last - i, units - 1);
            if (Math.Abs(hLess - Wish) < Math.Abs(h - Wish)) { j = last; units--; h = hLess; closed = false; }
        }
        bool flush = true;
        if ((j >= limit || closed) && h > Wish * 1.25) { h = Wish; flush = false; }      // the last row, far from full: the tiles keep the wanted height and the row ends early
        else if (units == 1 && h > Wish * 1.6) { h = Wish; flush = false; }       // a lone tile (or group) is not made huge
        int rowH = Math.Max(1, (int)Math.Round(h));
        double x = Pad;
        for (int k = i; k < j; k++)
        {
            double w = _ratios[k] * (flush ? h : rowH);
            int x0 = (int)Math.Round(x), x1 = flush && k == j - 1 ? Pad + avail : (int)Math.Round(x + w);      // (flush: the last tile takes what the rounding left)
            _x[k] = x0; _w[k] = Math.Clamp(x1 - x0, 1, avail); _row[k] = _rows.Count;
            x += w + Gap + (k + 1 < j && Apart(k) ? extra : 0);
        }
        _rows.Add((i, y, rowH));
        y += rowH + (j < Count && Apart(j - 1) ? _groupGap : Gap);
        return j;
    }

    private bool Apart(int i) => _group[i] == 0 || _group[i] != _group[i + 1];      // is the next tile of another group?

    // The groups from tile `first` to `last`, each cut where its row ends: what has one background.
    public IEnumerable<(int First, int Last)> Runs(int first, int last)
    {
        for (int i = first, k = first; k <= last; k++)
            if (k == last || _row[k + 1] != _row[k] || Apart(k)) { if (_group[i] != 0) yield return (i, k); i = k + 1; }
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

    // The names of the sections on the screen and where each is, the one on top last: a section that began above keeps its name at the top until the next one pushes it out.
    public List<(string Name, int Y, bool Pinned)> Heads()
    {
        var shown = new List<(string, int, bool)>(); (string, int, bool)? pinned = null;
        foreach (var (item, name) in _heads)
        {
            int y = RectOf(item).Y - _headH;
            if (y >= Height) break;
            if (y < 0) { pinned = (name, 0, true); continue; }
            if (pinned is { } p && shown.Count == 0) pinned = p with { Item2 = Math.Min(0, y - _headH) };
            shown.Add((name, y, false));
        }
        if (pinned is { } top) shown.Add(top);
        return shown;
    }
    private int HeadOver(int row) => _headH > 0 && _heads.Any(h => _row[h.Item] == row) ? _headH : 0;

    // the tile at a point (-1 = between tiles, or none)
    public int At(int x, int y)
    {
        if (y < _headH && Heads().Exists(h => h.Pinned && y < h.Y + _headH)) return -1;      // (on the name that covers the tiles)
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
        int top = _row[i] == 0 ? 0 : r.Top - Math.Max(Pad, _headH);      // (the name of its section is over it, in its place or at the top)
        if (top < _scroll) Scroll = top;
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
        while (to + dir >= 0 && to + dir < _rows.Count && h + _rows[to + dir].H + HeadOver(to + dir) + Gap <= Height - Math.Max(Pad, _headH)) { to += dir; h += _rows[to].H + HeadOver(to) + Gap; }
        if (to == row) return dir < 0 ? (row > 0 ? Over(c, row - 1) : 0) : (row + 1 < _rows.Count ? Over(c, row + 1) : Count - 1);      // (no room for a whole row, or no row there: the first / last tile)
        return Over(c, to);
    }

    // ---- the scrollbar ----
    public (int Y, int Height) Thumb(int track, int min)      // Height 0 = everything is visible
    {
        return MaxScroll == 0 ? (0, 0) : ScrollThumb.Of(Content, Height, _scroll, track, min);
    }

    public void Drag(int from, int by, int track, int min) => Scroll = from + (int)ScrollThumb.PosAt(by, track - Thumb(track, min).Height, MaxScroll, clamp: false);
}
