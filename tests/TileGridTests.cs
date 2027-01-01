namespace Twin.Tests;

// The layout of the tiles view: pure numbers, no window.
[TestClass]
public class TileGridTests
{
    private static readonly double[] Shapes = { 1.5, 1.0, 0.75, 1.78, 1.33, 0.66, 2.0, 1.5, 1.0, 1.78, 0.8, 1.33 };

    private static TileGrid Grid(int width = 1000, int height = 500, int wish = 150, int count = 25, int gap = 6, int pad = 20, Func<int, double>? ratio = null)
    {
        var g = new TileGrid(); g.Set(width, height, wish, gap, pad, count, ratio ?? (i => Shapes[i % Shapes.Length])); return g;
    }

    private static List<int> RowStarts(TileGrid g) { var l = new List<int>(); for (int i = 0; i < g.Count; i++) if (i == 0 || g.RectOf(i).Y != g.RectOf(i - 1).Y) l.Add(i); return l; }

    [TestMethod] public void Rows_keep_the_shape_of_their_pictures_and_end_flush()
    {
        var g = Grid(); var starts = RowStarts(g);
        Assert.IsTrue(starts.Count > 2);
        for (int s = 0; s < starts.Count - 1; s++)      // every row but the last: from the left margin to the right one, one height
        {
            int first = starts[s], last = starts[s + 1] - 1;
            Assert.AreEqual(20, g.RectOf(first).X); Assert.AreEqual(980, g.RectOf(last).Right, "row " + s);
            for (int i = first; i <= last; i++)
            {
                Assert.AreEqual(g.RectOf(first).Height, g.RectOf(i).Height);
                Assert.AreEqual(Shapes[i % Shapes.Length], (double)g.RectOf(i).Width / g.RectOf(i).Height, 0.05, "tile " + i);      // (the shape of the picture)
                if (i > first) Assert.AreEqual(6, g.RectOf(i).X - g.RectOf(i - 1).Right);
            }
            Assert.IsTrue(Math.Abs(g.RectOf(first).Height - 150) < 150 * 0.45, "near the wanted height");
        }
    }

    // Every tile of an ordinary gallery, added up in a way that notices any move: the rows of groups must not change it.
    [TestMethod] public void Ordinary_tiles_lie_where_they_always_did()
    {
        static long Sum(TileGrid g) { long h = 17; for (int i = 0; i < g.Count; i++) { var r = g.RectOf(i); foreach (int v in new[] { r.X, r.Y, r.Width, r.Height }) h = unchecked(h * 1000003 + v); } return h; }
        Assert.AreEqual("2403030888159900358 -1936126599912366144 -7570688080103311637 8545930261588973577 -2235490139857571239 -6874428456030393516", string.Join(" ", new[] { Grid(), Grid(width: 430), Grid(width: 1700, count: 200), Grid(width: 260, count: 13, gap: 9), Grid(count: 8, ratio: _ => 1.0), Grid(width: 900, wish: 350) }.Select(Sum)));
    }

    // ---- groups (duplicates) ----
    private static TileGrid Groups(int width, int[] sizes, Func<int, double> ratio)      // (the tiles of a group have one shape)
    {
        var of = sizes.SelectMany((n, k) => Enumerable.Repeat(k + 1, n)).ToArray();
        var g = new TileGrid(); g.Set(width, 500, 150, 6, 12, of.Length, i => ratio(of[i]), 20, i => of[i]); return g;
    }

    [TestMethod] public void Pairs_are_never_split_so_every_row_has_an_even_number_of_tiles()
    {
        for (int width = 220; width < 2400; width += 37)
            foreach (double flat in new[] { 0.0, 0.6, 1.0, 2.2 })
            {
                var g = Groups(width, Enumerable.Repeat(2, 30).ToArray(), k => flat > 0 ? flat : Shapes[k % Shapes.Length]);
                foreach (var row in Enumerable.Range(0, 60).GroupBy(g.RowOf)) Assert.AreEqual(0, row.Count() % 2, $"width {width}, row {row.Key}");
                for (int i = 0; i < 60; i += 2)
                {
                    Assert.AreEqual(g.RowOf(i), g.RowOf(i + 1)); Assert.IsTrue(g.RectOf(i + 1).Right <= width - 12);
                    if (i > 0 && g.RowOf(i) == g.RowOf(i - 1)) Assert.AreEqual(20, g.RectOf(i).X - g.RectOf(i - 1).Right, 1.0);      // (between two groups)
                    Assert.AreEqual(6, g.RectOf(i + 1).X - g.RectOf(i).Right, 1.0);      // (rounded)
                }
            }
    }

    [TestMethod] public void A_larger_group_stays_in_one_row_where_it_fits_and_else_has_rows_of_its_own()
    {
        var g = Groups(1000, [2, 3, 2, 25, 2, 4], _ => 1.0);      // tiles: 0-1, 2-4, 5-6, 7-31, 32-33, 34-37
        foreach (var (a, b) in new[] { (0, 1), (2, 4), (5, 6), (32, 33), (34, 37) }) Assert.AreEqual(g.RowOf(a), g.RowOf(b), a.ToString());
        Assert.IsTrue(g.RowOf(31) > g.RowOf(7)); Assert.AreNotEqual(g.RowOf(6), g.RowOf(7), "begins a row"); Assert.AreNotEqual(g.RowOf(31), g.RowOf(32), "and nothing follows it");
        Assert.AreEqual(6, g.RectOf(31).Y - g.RectOf(g.Up(31)).Bottom, "its rows are close"); Assert.AreEqual(20, g.RectOf(32).Y - g.RectOf(31).Bottom);
        Assert.AreEqual("7-31", string.Join(" ", g.Runs(7, 31).Select(r => r.First).Take(1)) + "-" + g.Runs(7, 31).Last().Last);
        Assert.IsTrue(g.Runs(0, 37).All(r => g.RowOf(r.First) == g.RowOf(r.Last)));
    }

    [TestMethod] public void A_month_begins_a_row_under_its_name_which_stays_on_top()
    {
        var g = new TileGrid(); void Set(params (int, string)[] heads) => g.Set(1000, 300, 150, 6, 12, 30, _ => 1.0, 6, null, heads, 24);
        Set((0, "a"), (8, "b"), (9, "c"));
        Assert.AreEqual(36, g.RectOf(0).Y); Assert.AreEqual(12, g.RectOf(8).X); Assert.AreEqual(12, g.RectOf(9).X);
        Assert.AreEqual(30, g.RectOf(8).Y - g.RectOf(7).Bottom, "the gap and the name"); Assert.AreEqual(30, g.RectOf(9).Y - g.RectOf(8).Bottom);
        Assert.AreEqual(("a", 12, false), g.Heads().Single());
        Assert.AreEqual(0, g.At(20, 40));
        g.Scroll = 30; Assert.AreEqual(("a", 0, true), g.Heads().Last()); Assert.AreEqual(-1, g.At(20, 20), "on the name"); Assert.AreEqual(0, g.At(20, 30));
        g.Scroll = g.RectOf(8, false).Y - 24 - 10; Assert.AreEqual(("a", -14, true), g.Heads().Last(), "pushed out by the next"); Assert.AreEqual(("b", 10, false), g.Heads()[0]);
        g.Scroll = g.MaxScroll; g.Reveal(8); Assert.AreEqual(24, g.RectOf(8).Y, "seen with its name"); g.Reveal(0); Assert.AreEqual(0, g.Scroll);
        int c = 0; for (int n = 0; n < 30 && g.RowOf(c) < g.Rows - 1; n++) c = g.Page(c, 1); Assert.AreEqual(g.Rows - 1, g.RowOf(c));
        Set((0, "a"), (9, "c")); Assert.AreEqual(g.RowOf(8), g.RowOf(7) + (g.RectOf(8).X == 12 ? 1 : 0)); Set(); Assert.AreEqual(12, g.RectOf(0, false).Y); Assert.IsEmpty(g.Heads());
    }

    [TestMethod] public void The_last_row_that_is_far_from_full_keeps_the_wanted_height_and_ends_early()
    {
        var g = Grid(count: 1, ratio: _ => 1.0);
        Assert.AreEqual(150, g.RectOf(0).Height); Assert.AreEqual(150, g.RectOf(0).Width);       // one square is not stretched over the row
        var h = Grid(count: 8, ratio: _ => 1.0);      // 6 squares of 150 + gaps fill 970; the last two do not
        var last = h.RectOf(7); Assert.AreEqual(150, last.Height); Assert.IsTrue(last.Right < 500);
        Assert.AreEqual(150, Grid(count: 1, ratio: _ => 9.0).RectOf(0).Height);      // (a very wide one: cropped to the limit, not made huge)
    }

    [TestMethod] public void Extreme_shapes_are_cropped_to_a_limit()
    {
        var g = Grid(count: 6, ratio: i => i == 2 ? 9.0 : i == 3 ? 0.1 : 1.0);
        Assert.IsTrue((double)g.RectOf(2).Width / g.RectOf(2).Height <= TileGrid.MaxRatio + 0.05);
        Assert.IsTrue((double)g.RectOf(3).Width / g.RectOf(3).Height >= TileGrid.MinRatio - 0.05);
        Assert.IsTrue(Grid(count: 3, ratio: _ => double.NaN).RectOf(1).Width > 0);      // no size known: a square, never a failure
    }

    [TestMethod] public void A_point_finds_its_tile_and_the_gaps_find_none()
    {
        var g = Grid();
        for (int i = 0; i < 25; i++) { var r = g.RectOf(i); Assert.AreEqual(i, g.At(r.X + r.Width / 2, r.Y + r.Height / 2), i.ToString()); Assert.AreEqual(i, g.At(r.X, r.Y)); Assert.AreEqual(i, g.At(r.Right - 1, r.Bottom - 1)); }
        var a = g.RectOf(0);
        Assert.AreEqual(-1, g.At(a.Right + 2, a.Y + 5)); Assert.AreEqual(-1, g.At(a.X + 5, a.Bottom + 2)); Assert.AreEqual(-1, g.At(5, 5)); Assert.AreEqual(-1, g.At(995, 100));
        g.Scroll = 100; var b = g.RectOf(8); Assert.AreEqual(8, g.At(b.X + 1, b.Y + 1));
    }

    [TestMethod] public void The_cursor_moves_to_the_tile_that_is_nearest_above_or_below()
    {
        var g = Grid(count: 14); var starts = RowStarts(g); Assert.IsTrue(starts.Count >= 3);
        Assert.AreEqual(0, g.Before(0)); Assert.AreEqual(13, g.After(13)); Assert.AreEqual(1, g.Before(2)); Assert.AreEqual(5, g.After(4));
        Assert.AreEqual(0, g.Up(0)); Assert.AreEqual(13, g.Down(13));      // no row there: it stays
        int c = starts[1];
        int up = g.Up(c), down = g.Down(c);
        Assert.AreEqual(g.RowOf(c) - 1, g.RowOf(up)); Assert.AreEqual(g.RowOf(c) + 1, g.RowOf(down));
        int mid = g.RectOf(c).X + g.RectOf(c).Width / 2;
        for (int i = starts[0]; i < starts[1]; i++) Assert.IsTrue(Math.Abs(g.RectOf(up).X + g.RectOf(up).Width / 2 - mid) <= Math.Abs(g.RectOf(i).X + g.RectOf(i).Width / 2 - mid));
        Assert.AreEqual(0, g.Page(1, -1)); Assert.AreEqual(g.RowOf(13), g.RowOf(g.Page(13, 1)));
        Assert.IsTrue(g.RowOf(g.Page(0, 1)) > 0);
    }

    [TestMethod] public void Scrolling_keeps_a_tile_in_sight_and_stays_inside_the_content()
    {
        var g = Grid();
        g.Reveal(24); Assert.AreEqual(g.MaxScroll, g.Scroll); var r = g.RectOf(24); Assert.IsTrue(r.Bottom <= g.Height);
        g.Reveal(0); Assert.AreEqual(0, g.Scroll);
        g.Reveal(9); Assert.IsTrue(g.RectOf(9).Top >= 0 && g.RectOf(9).Bottom <= g.Height);
        int s = g.Scroll; g.Reveal(9); Assert.AreEqual(s, g.Scroll);    // already in sight: nothing moves
        g.ScrollBy(-100000); Assert.AreEqual(0, g.Scroll); g.ScrollBy(100000); Assert.AreEqual(g.MaxScroll, g.Scroll);
        g.Set(1000, 500, 150, 6, 20, 3, i => 1.5); Assert.AreEqual(0, g.Scroll);  // fewer tiles: nothing to scroll
    }

    [TestMethod] public void A_rubber_band_touches_the_tiles_it_crosses_and_the_scrollbar_follows_the_content()
    {
        var g = Grid();
        var a = g.RectOf(1, false); var b = g.RectOf(g.After(RowStarts(g)[1]), false);      // the second tile of the first row ... the second of the second
        var hit = g.Touching(Rectangle.FromLTRB(Math.Min(a.X, b.X) + 5, a.Y + 5, Math.Max(a.X, b.X) + 5, b.Y + 5)).ToArray();
        CollectionAssert.Contains(hit, 1); CollectionAssert.Contains(hit, g.After(RowStarts(g)[1])); CollectionAssert.DoesNotContain(hit, g.After(RowStarts(g)[2]));
        Assert.AreEqual((0, 0), Grid(count: 3).Thumb(500, 28));
        var (y0, h) = g.Thumb(500, 28); Assert.AreEqual(0, y0); Assert.IsTrue(h > 28 && h < 500);
        g.Scroll = g.MaxScroll; Assert.AreEqual(500 - h, g.Thumb(500, 28).Y);
        g.Scroll = 0; g.Drag(0, 500 - h, 500, 28); Assert.AreEqual(g.MaxScroll, g.Scroll);
        g.Scroll = 0; var (first, last) = g.Visible(); Assert.AreEqual(0, first); Assert.IsTrue(last >= first && last < 25);
        g.Scroll = g.MaxScroll; Assert.AreEqual(24, g.Visible().Last);
    }

    [TestMethod] public void The_layout_follows_the_sizes_when_they_become_known()
    {
        double r = 1.0; var g = new TileGrid();
        g.Set(1000, 500, 150, 6, 20, 12, _ => r); int before = g.Content;
        r = 2.0; g.Set(1000, 500, 150, 6, 20, 12, _ => r);      // wider pictures: other rows
        Assert.AreNotEqual(before, g.Content);
    }

    [TestMethod] public void A_thumbnail_that_does_not_have_the_shape_of_the_picture_is_turned_by_its_orientation()
    {
        Entry E(int w, int h, byte o = 0) => new() { Width = w, Height = h, Orient = o };
        Assert.AreEqual(90, Thumbnails.Turn(E(1944, 2592, 6), 256, 192));       // Windows: upright photo, thumbnail made from the unturned pixels
        Assert.AreEqual(270, Thumbnails.Turn(E(1944, 2592, 8), 256, 192));
        Assert.AreEqual(90, Thumbnails.Turn(E(1944, 2592), 256, 192));          // no orientation known: the usual quarter to the right
        Assert.AreEqual(0, Thumbnails.Turn(E(1944, 2592, 6), 192, 256));        // the thumbnail is turned already
        Assert.AreEqual(0, Thumbnails.Turn(E(1000, 1000), 256, 192)); Assert.AreEqual(0, Thumbnails.Turn(E(-1, -1), 256, 192));      // square or not known: nothing to tell
    }

    [TestMethod] public void Media_are_pictures_and_videos_and_are_counted_in_words()
    {
        Entry E(string name, bool dir = false) { var e = new Entry { IsDir = dir }; e.Rename(name); return e; }
        Assert.IsTrue(Media.Is(E("a.JPG"))); Assert.IsTrue(Media.Is(E("b.webp"))); Assert.IsTrue(Media.Is(E("c.MP4"))); Assert.IsTrue(Media.IsVideo(E("c.mkv")));
        Assert.IsFalse(Media.Is(E("c.txt"))); Assert.IsFalse(Media.Is(E("d.png", dir: true))); Assert.IsFalse(Media.IsVideo(E("a.jpg")));
        Assert.IsFalse(Media.Is(new Entry { IsUp = true, Name = "..", Ext = "" })); Assert.IsFalse(Media.Is(E("noext")));
        Assert.AreEqual("1 picture", Media.Count(new[] { E("a.jpg") })); Assert.AreEqual("2 videos", Media.Count(new[] { E("a.mp4"), E("b.mov") }));
        Assert.AreEqual("3 items", Media.Count(new[] { E("a.jpg"), E("b.mov"), E("c.png") }));
    }
}
