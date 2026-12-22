namespace Twin.Tests;

// Thumbnails: which files may be read, how a picture is turned, when what was not had is asked for again, the memory cache. No shell, no clock, no window:
// a fake source, a clock the test moves, waits that end at once, and a "UI thread" that runs what is posted at once.
[TestClass]
public class ThumbnailsTests
{
    private sealed class Now : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => d(state);
    }

    private sealed class Fake : IThumbnailSource
    {
        public Func<string, (Bitmap?, bool)> Answer = _ => (new Bitmap(4, 3), false);
        public Bitmap? DirectAnswer = new(4, 3);
        public bool Disk = true;
        public (int, int, int) ShapeAnswer = (0, 0, 0);
        public int Loads, Directs, Shapes;

        public Bitmap? Load(string path, int size, out bool pending) { Interlocked.Increment(ref Loads); var (b, p) = Answer(path); pending = p; return b; }
        public Bitmap? Direct(string path, int size) { Interlocked.Increment(ref Directs); return DirectAnswer; }
        public bool Handles(string extension) => extension is ".docx" or ".lnk";
        public bool OnDisk(string path) => Disk;
        public (int W, int H, int Orient) Shape(string path) { Interlocked.Increment(ref Shapes); return ShapeAnswer; }
    }

    private long _now;
    private Fake _src = new();
    private Thumbnails _t = null!;

    [TestInitialize] public void Init() { _now = 1_000; _src = new Fake(); _t = New(); }

    private Thumbnails New(long budget = 96L << 20) => new(_src, () => _now, _ => Task.CompletedTask, new Now(), budget);

    private static Entry File(string name, int w = 0, int h = 0, byte orient = 0, FileAttributes attr = FileAttributes.Normal)
    {
        var e = new Entry { Time = new DateTime(2026, 1, 1), Size = 100, Attr = attr, Width = w, Height = h, Orient = orient }; e.Rename(name); return e;
    }

    private Picture? Ask(Entry e, string path, Use use = Use.Card, int px = 200)
    {
        var p = _t.For(e, path, px, use);
        _t.Settled().Wait();
        return p;
    }

    [TestMethod] public void A_picture_comes_on_the_next_ask_and_is_loaded_once()
    {
        var e = File("a.jpg");
        Assert.IsNull(Ask(e, @"C:\p\a.jpg"));
        Assert.IsNotNull(Ask(e, @"C:\p\a.jpg"));
        Assert.AreEqual(1, _src.Loads);
    }

    private Picture? Full(Entry e, string path, params (Entry, string)[] near)
    {
        var p = _t.Full(this, e, path, 1000, near);
        _t.Settled().Wait();
        return p;
    }

    [TestMethod] public void The_full_view_shows_the_picture_it_has_until_the_large_one_arrives_and_then_asks_for_the_neighbours()
    {
        var e = File("a.jpg"); var next = File("b.jpg"); var small = new Bitmap(4, 3); var large = new Bitmap(8, 6);
        _src.Answer = _ => (small, false); Ask(e, @"C:\p\a.jpg");
        _src.Answer = _ => (large, false);
        Assert.AreSame(small, Full(e, @"C:\p\a.jpg", (next, @"C:\p\b.jpg"))!.Bmp);
        Assert.AreEqual(2, _src.Loads);      // (the neighbour waits for the picture shown)
        Assert.AreSame(large, Full(e, @"C:\p\a.jpg", (next, @"C:\p\b.jpg"))!.Bmp);
        Assert.AreEqual(3, _src.Loads);
    }

    [TestMethod] public void The_full_view_works_with_the_previews_switched_off()
    {
        _t.Enabled = false;
        var e = File("a.jpg");
        Full(e, @"C:\p\a.jpg");
        Assert.IsNotNull(Full(e, @"C:\p\a.jpg"));
    }

    [TestMethod] public void The_full_view_asks_an_online_service_once_for_a_picture()
    {
        var e = File("a.jpg");
        Full(e, @"onedrive:\a.jpg");
        Assert.AreEqual(1, _src.Loads);
    }

    [TestMethod] public void A_file_on_the_disk_that_stays_pending_gets_its_thumbnail_from_the_handler_of_its_kind()
    {
        _src.Answer = _ => (null, true);
        var e = File("a.jpg");
        Ask(e, @"C:\p\a.jpg");
        Assert.AreEqual(3, _src.Loads); Assert.AreEqual(1, _src.Directs);
        Assert.IsNotNull(Ask(e, @"C:\p\a.jpg"));
    }

    [TestMethod] public void Pending_is_asked_for_forty_times_and_then_again_after_three_seconds()
    {
        _src.Answer = _ => (null, true); _src.Disk = false;      // (an online-only file of a synced folder: never read directly)
        var e = File("a.jpg");
        Ask(e, @"C:\p\a.jpg");
        Assert.AreEqual(40, _src.Loads); Assert.AreEqual(0, _src.Directs);
        _now += 2_999; Ask(e, @"C:\p\a.jpg"); Assert.AreEqual(40, _src.Loads);
        _now += 1; Ask(e, @"C:\p\a.jpg"); Assert.AreEqual(80, _src.Loads);
    }

    [TestMethod] public void A_local_none_is_asked_again_after_fifteen_seconds()
    {
        _src.Answer = _ => (null, false);
        var e = File("a.jpg");
        Ask(e, @"C:\p\a.jpg");
        _now += 14_999; Ask(e, @"C:\p\a.jpg"); Assert.AreEqual(1, _src.Loads);
        _now += 1; Ask(e, @"C:\p\a.jpg"); Assert.AreEqual(2, _src.Loads);
    }

    [TestMethod] public void An_online_failure_is_asked_again_after_twenty_seconds_and_an_online_none_is_final()
    {
        _src.Answer = _ => throw new IOException("no connection");
        var e = File("a.jpg");
        Ask(e, @"onedrive:\x\a.jpg");
        _now += 19_999; Ask(e, @"onedrive:\x\a.jpg"); Assert.AreEqual(1, _src.Loads);
        _now += 1; _src.Answer = _ => (null, false); Ask(e, @"onedrive:\x\a.jpg"); Assert.AreEqual(2, _src.Loads);
        _now += 60_000; Assert.IsNull(Ask(e, @"onedrive:\x\a.jpg")); Assert.AreEqual(2, _src.Loads);
    }

    [TestMethod] public void The_cursor_coming_to_a_file_clears_the_wait_of_that_file_only()
    {
        _src.Answer = _ => (null, false);
        var a = File("a.jpg"); var b = File("b.jpg");
        Ask(a, @"C:\p\a.jpg"); Ask(b, @"C:\p\b.jpg"); Assert.AreEqual(2, _src.Loads);
        _t.Urgent(a, @"C:\p\a.jpg");
        Ask(a, @"C:\p\a.jpg"); Ask(b, @"C:\p\b.jpg");
        Assert.AreEqual(3, _src.Loads);
    }

    [TestMethod] public void A_tile_that_scrolled_away_before_its_turn_is_not_loaded_and_not_kept_waiting()
    {
        var e = File("a.jpg"); var owner = new object();
        _t.OnScreen(owner, Array.Empty<(Entry, string, int)>());
        Assert.IsNull(Ask(e, @"C:\p\a.jpg", Use.Tile));
        Assert.AreEqual(0, _src.Loads);
        _t.OnScreen(owner, new[] { (e, @"C:\p\a.jpg", 200) });
        Ask(e, @"C:\p\a.jpg", Use.Tile);
        Assert.AreEqual(1, _src.Loads);
        Assert.IsNotNull(Ask(e, @"C:\p\a.jpg", Use.Tile));
    }

    [TestMethod] public void Above_the_budget_the_least_recently_shown_go_and_never_the_newest()
    {
        _t = New(budget: 100);      // (a picture of 4 x 3 weighs 48)
        var a = File("a.jpg"); var b = File("b.jpg"); var c = File("c.jpg");
        foreach (var (e, p) in new[] { (a, @"C:\p\a.jpg"), (b, @"C:\p\b.jpg") }) { Ask(e, p); Ask(e, p); }
        Ask(a, @"C:\p\a.jpg");      // (a is shown again: b is now the oldest)
        Ask(c, @"C:\p\c.jpg"); Assert.AreEqual(3, _src.Loads);
        Assert.IsNotNull(Ask(a, @"C:\p\a.jpg")); Assert.IsNotNull(Ask(c, @"C:\p\c.jpg"));
        Assert.IsNull(Ask(b, @"C:\p\b.jpg")); Assert.AreEqual(4, _src.Loads);

        _t = New(budget: 10); _src.Loads = 0;      // (smaller than one picture: the newest stays all the same)
        Ask(a, @"C:\p\a.jpg");
        Assert.IsNotNull(Ask(a, @"C:\p\a.jpg")); Assert.AreEqual(1, _src.Loads);
    }

    [TestMethod] public void A_picture_made_from_the_unturned_pixels_is_turned_and_measured_as_shown()
    {
        _src.Answer = _ => (new Bitmap(256, 192), false);
        var e = File("a.jpg", 1944, 2592, 6);
        Ask(e, @"C:\p\a.jpg");
        var p = Ask(e, @"C:\p\a.jpg")!;
        Assert.AreEqual(90, p.Turn); Assert.AreEqual(192, p.Width); Assert.AreEqual(256, p.Height);
        Assert.AreEqual(1944, e.Width);      // (the file's own shape stays)
    }

    [TestMethod] public void An_online_picture_is_never_turned_and_its_shape_wins_over_the_listing()
    {
        _src.Answer = _ => (new Bitmap(3, 4), false);
        var e = File("a.jpg", 400, 300);      // the listing says wide, the service's picture is tall
        Ask(e, @"gdrive:\x\a.jpg");
        Assert.AreEqual((3, 4), (e.Width, e.Height));      // (set when it arrived, not when it is drawn)
        var p = Ask(e, @"gdrive:\x\a.jpg")!;
        Assert.AreEqual(0, p.Turn);
        var again = File("a.jpg", 400, 300);      // the same file in the next listing
        Assert.IsTrue(_t.Shape(again, @"gdrive:\x\a.jpg"));
        Assert.AreEqual((3, 4), (again.Width, again.Height));
    }

    [TestMethod] public void A_file_that_is_not_on_this_disk_is_never_read_for_a_picture_or_a_shape()
    {
        var gone = File("a.jpg", attr: FileAttributes.Offline);
        Assert.IsNull(Ask(gone, @"C:\p\a.jpg")); Assert.IsNull(Ask(gone, @"C:\p\a.jpg", Use.Tile));
        _t.ReadShapes(new[] { (gone, @"C:\p\a.jpg") }).Wait();
        Assert.AreEqual(0, _src.Loads); Assert.AreEqual(0, _src.Shapes); Assert.AreEqual(-1, gone.Width);

        var cloud = File("b.jpg", attr: FileAttributes.Offline | (FileAttributes)0x400000);      // (a file of a cloud service: Windows recalls it, the shell may make its thumbnail)
        Ask(cloud, @"C:\p\b.jpg"); Assert.AreEqual(1, _src.Loads);
    }

    [TestMethod] public void Shapes_are_read_once_and_written_to_the_entries()
    {
        _src.ShapeAnswer = (1944, 2592, 6);
        var a = File("a.jpg"); var b = File("b.mp4", 1920, 1080);
        _t.ReadShapes(new[] { (a, @"C:\p\a.jpg"), (b, @"C:\p\b.mp4") }).Wait();
        Assert.AreEqual((1944, 2592, (byte)6), (a.Width, a.Height, a.Orient)); Assert.AreEqual(1, _src.Shapes);      // (b had its shape)
        var again = File("a.jpg");
        Assert.IsTrue(_t.Shape(again, @"C:\p\a.jpg")); Assert.AreEqual(1944, again.Width);
        _t.ReadShapes(new[] { (again, @"C:\p\a.jpg") }).Wait(); Assert.AreEqual(1, _src.Shapes);
    }

    [TestMethod] public void With_previews_switched_off_the_card_gets_nothing_and_the_tiles_still_do()
    {
        _t.Enabled = false;
        var e = File("a.jpg"); _t.OnScreen(this, new[] { (e, @"C:\p\a.jpg", 200) });
        Assert.IsNull(Ask(e, @"C:\p\a.jpg")); Assert.AreEqual(0, _src.Loads);
        Ask(e, @"C:\p\a.jpg", Use.Tile);
        Assert.IsNotNull(Ask(e, @"C:\p\a.jpg", Use.Tile));
    }

    [TestMethod] public void Online_files_are_asked_for_only_in_kinds_that_have_a_picture()
    {
        Assert.IsTrue(_t.Can(File("a.JPG"), @"onedrive:\x\a.JPG", Use.Card)); Assert.IsTrue(_t.Can(File("a.pdf"), @"gdrive:\x\a.pdf", Use.Card));
        Assert.IsFalse(_t.Can(File("a.exe"), @"onedrive:\x\a.exe", Use.Card)); Assert.IsFalse(_t.Can(File("noext"), @"gdrive:\x\noext", Use.Card));
        Assert.IsFalse(_t.Can(File("x", attr: FileAttributes.Directory), @"C:\p\x", Use.Card));
    }
}
