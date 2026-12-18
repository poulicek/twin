namespace Twin.Tests;

// The layout of the tiles view: pure numbers, no window.
[TestClass]
public class TileGridTests
{
    private static TileGrid Grid(int width = 1000, int height = 500, int wish = 200, int count = 25, int gap = 10, int pad = 20)
    {
        var g = new TileGrid(); g.Set(width, height, wish, count, gap, pad); return g;
    }

    [TestMethod] public void Tiles_are_as_many_as_fit_and_fill_the_row()
    {
        var g = Grid();
        Assert.AreEqual(4, g.Cols);                                     // (1000 - 40 + 10) / 210
        Assert.AreEqual((1000 - 40 - 3 * 10) / 4, g.Tile);             // all of one width, so the row ends flush
        var first = g.RectOf(0); var last = g.RectOf(3);
        Assert.IsTrue(first.X is 20 or 21); Assert.IsTrue(last.Right is 979 or 980);      // (what does not divide is shared by the two ends)
        Assert.AreEqual(7, g.Rows); Assert.AreEqual(2 * 20 + 7 * g.Tile + 6 * 10, g.Content);
        Assert.AreEqual(1, Grid(width: 100).Cols);                      // never none
    }

    [TestMethod] public void A_point_finds_its_tile_and_the_gaps_find_none()
    {
        var g = Grid();
        for (int i = 0; i < 25; i++) { var r = g.RectOf(i); Assert.AreEqual(i, g.At(r.X + r.Width / 2, r.Y + r.Height / 2), i.ToString()); Assert.AreEqual(i, g.At(r.X, r.Y)); Assert.AreEqual(i, g.At(r.Right - 1, r.Bottom - 1)); }
        var a = g.RectOf(0);
        Assert.AreEqual(-1, g.At(a.Right + 3, a.Y + 5)); Assert.AreEqual(-1, g.At(a.X + 5, a.Bottom + 3)); Assert.AreEqual(-1, g.At(5, 5)); Assert.AreEqual(-1, g.At(995, 100));
        Assert.AreEqual(-1, g.At(g.RectOf(1).X, g.RectOf(24).Y));      // the empty places after the last tile
        g.Scroll = 100; var b = g.RectOf(8); Assert.AreEqual(8, g.At(b.X + 1, b.Y + 1));
    }

    [TestMethod] public void The_cursor_moves_over_rows_and_stays_in_the_list()
    {
        var g = Grid(count: 10);      // 4 columns: 4 + 4 + 2
        Assert.AreEqual(0, g.Before(0)); Assert.AreEqual(9, g.After(9)); Assert.AreEqual(1, g.Before(2)); Assert.AreEqual(5, g.After(4));
        Assert.AreEqual(1, g.Up(5)); Assert.AreEqual(1, g.Up(1)); Assert.AreEqual(5, g.Down(1));
        Assert.AreEqual(9, g.Down(7));     // below it there is no tile: the last one
        Assert.AreEqual(9, g.Down(9));
        Assert.AreEqual(0, g.Page(1, -1)); Assert.AreEqual(9, g.Page(8, 1));
    }

    [TestMethod] public void Scrolling_keeps_a_tile_in_sight_and_stays_inside_the_content()
    {
        var g = Grid();
        g.Reveal(24); Assert.AreEqual(g.MaxScroll, g.Scroll); var r = g.RectOf(24); Assert.IsTrue(r.Bottom <= g.Height);
        g.Reveal(0); Assert.AreEqual(0, g.Scroll);
        g.Reveal(9); Assert.IsTrue(g.RectOf(9).Top >= 0 && g.RectOf(9).Bottom <= g.Height);
        int s = g.Scroll; g.Reveal(9); Assert.AreEqual(s, g.Scroll);    // already in sight: nothing moves
        g.ScrollBy(-100000); Assert.AreEqual(0, g.Scroll); g.ScrollBy(100000); Assert.AreEqual(g.MaxScroll, g.Scroll);
        g.Set(1000, 500, 200, 3, 10, 20); Assert.AreEqual(0, g.Scroll);  // fewer tiles: nothing to scroll
    }

    [TestMethod] public void A_rubber_band_touches_the_tiles_it_crosses_and_the_scrollbar_follows_the_content()
    {
        var g = Grid();
        var a = g.RectOf(1, false); var b = g.RectOf(6, false);        // second tile of the first row ... third of the second
        CollectionAssert.AreEquivalent(new[] { 1, 2, 5, 6 }, g.Touching(Rectangle.FromLTRB(a.X + 5, a.Y + 5, b.X + 5, b.Y + 5)).ToArray());
        Assert.AreEqual((0, 0), Grid(count: 3).Thumb(500, 28));
        var (y0, h) = g.Thumb(500, 28); Assert.AreEqual(0, y0); Assert.IsTrue(h > 28 && h < 500);
        g.Scroll = g.MaxScroll; Assert.AreEqual(500 - h, g.Thumb(500, 28).Y);
        g.Scroll = 0; g.Drag(0, 500 - h, 500, 28); Assert.AreEqual(g.MaxScroll, g.Scroll);
        var (first, last) = g.Visible(); Assert.IsTrue(first == 0 || first % g.Cols == 0); Assert.IsTrue(last >= first);
    }

    [TestMethod] public void Pictures_are_files_of_an_image_kind()
    {
        Entry E(string name, bool dir = false) { var e = new Entry { IsDir = dir }; e.Rename(name); return e; }
        Assert.IsTrue(Pictures.Is(E("a.JPG"))); Assert.IsTrue(Pictures.Is(E("b.webp"))); Assert.IsFalse(Pictures.Is(E("c.txt"))); Assert.IsFalse(Pictures.Is(E("d.png", dir: true)));
        Assert.IsFalse(Pictures.Is(new Entry { IsUp = true, Name = "..", Ext = "" })); Assert.IsFalse(Pictures.Is(E("noext")));
    }
}
