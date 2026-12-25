using System.Collections.Concurrent;

namespace Twin;

// Who asks for a thumbnail: the preview card obeys the user's switch (Ctrl+Q); the tiles view always shows its pictures and drops what scrolled away;
// the full-pane view (F3) was asked for by its key, takes larger sizes and drops what it has moved on from.
internal enum Use { Card, Tile, Full }

// A thumbnail ready to draw: the bitmap and how far clockwise it is turned to be seen upright. Width and Height are as it is shown.
internal sealed class Picture
{
    public readonly Bitmap Bmp;
    public readonly int Turn;
    public Picture(Bitmap bmp, int turn) { Bmp = bmp; Turn = turn; }
    public int Width => Turn == 0 ? Bmp.Width : Bmp.Height;
    public int Height => Turn == 0 ? Bmp.Height : Bmp.Width;

    // Upright, filling `path` (whose bounds are `r`) with the middle of it.
    public void Fill(Graphics g, System.Drawing.Drawing2D.GraphicsPath path, Rectangle r)
    {
        float k = Math.Max(r.Width / (float)Width, r.Height / (float)Height);
        using var paint = new TextureBrush(Bmp, System.Drawing.Drawing2D.WrapMode.Clamp);
        paint.TranslateTransform(r.X + r.Width / 2f, r.Y + r.Height / 2f); paint.RotateTransform(Turn); paint.ScaleTransform(k, k); paint.TranslateTransform(-Bmp.Width / 2f, -Bmp.Height / 2f);
        g.FillPath(paint, path);
    }
}

// Where thumbnails and shapes come from: the shell and the online services in Twin (ShellThumbnail), a fake in the tests. Blocking calls for a pool thread.
internal interface IThumbnailSource
{
    Bitmap? Load(string path, int size, out bool pending);      // null = none; pending = Windows is still making it (ask again); throws when it failed
    Bitmap? Direct(string path, int size);                     // made by the handler of the kind, from the file itself (see ShellThumbnail.Direct)
    bool Handles(string extension);                            // has Windows a thumbnail handler for this kind of file (".docx")? Fast: asked at a key press
    bool OnDisk(string path);                                  // the whole file is on this disk (not a placeholder of a cloud service)
    (int W, int H, int Orient) Shape(string path);             // the size as shown and the EXIF orientation of a local file; 0, 0 = none
}

// The thumbnail of one file, as it is shown (turned upright), and its shape, known before the picture is (GLOSSARY.md). The one module the preview card
// and the tiles view ask: which files may be read for it, how far a picture is turned, when what was not had is asked for again, and the memory cache.
// In Twin there is one (Shared); every call but the work on pool threads is made on the UI thread.
internal sealed class Thumbnails
{
    public const int CardSize = 192;
    private const long DefaultBudget = 96L << 20;
    private const FileAttributes Recall = (FileAttributes)0x440000;      // RECALL_ON_OPEN | RECALL_ON_DATA_ACCESS: a file of a cloud service, not on the disk

    public static readonly Thumbnails Shared = new(new ShellThumbnail(), () => Environment.TickCount64, ms => Task.Delay(ms));

    public bool Enabled = true;      // the user's switch (Ctrl+Q): off = the card asks for nothing and shows nothing
    public event Action? Loaded;     // something arrived (or may be asked for again): draw again

    private readonly IThumbnailSource _src;
    private readonly Func<long> _now;
    private readonly Func<int, Task> _wait;
    private readonly long _budget;
    private SynchronizationContext? _ui;

    // Kept in memory only (Twin writes nothing to disk), the least recently shown go first above the budget. What survives a restart is Windows' own
    // thumbnail cache, which the shell fills for local and synced files.
    private readonly Dictionary<string, (Bitmap? Bmp, LinkedListNode<string> At)> _cache = new();
    private readonly LinkedList<string> _order = new();      // most recently used first
    private long _bytes;
    private readonly HashSet<string> _pending = new();
    private readonly Dictionary<string, long> _late = new();      // not had (still pending, failed, or none yet) -> when it may be asked again
    private bool _retrying;
    private readonly SemaphoreSlim _gate = new(4);      // a gallery asks for dozens at once: only a few are loaded at a time
    private readonly Dictionary<object, HashSet<string>> _wanted = new();      // what each gallery shows now: the rest of its requests is dropped
    private readonly ConcurrentDictionary<string, (int W, int H, int O, bool Pic)> _known = new();      // shapes by file as it is (Pic: taken from its picture)
    private int _busy;

    internal Thumbnails(IThumbnailSource src, Func<long> now, Func<int, Task> wait, SynchronizationContext? ui = null, long budget = DefaultBudget)
    {
        _src = src; _now = now; _wait = wait; _ui = ui; _budget = budget;
    }

    // Online services have a picture for these kinds of files; a request for any other would only be answered with "none".
    private static readonly HashSet<string> OnlineKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        "jpg", "jpeg", "jpe", "png", "gif", "bmp", "tif", "tiff", "webp", "heic", "heif", "avif", "svg", "ico", "raw", "dng", "cr2", "nef", "arw",
        "mp4", "mov", "m4v", "avi", "mkv", "wmv", "webm", "mpg", "mpeg", "3gp", "pdf", "docx", "xlsx", "pptx", "doc", "xls", "ppt", "odt", "ods", "odp",
    };

    // May a thumbnail be asked for? Not when the card is switched off, not for files moved to slow storage or not on this disk (reading them would download them),
    // not for online files of a kind that has no picture.
    public bool Can(Entry e, string path, Use use) =>
        (use != Use.Card || Enabled) && !ArchivePreview.TooLarge(e, path) && (OnlinePath.Is(path) ? OnlineKinds.Contains(Path.GetExtension(path).TrimStart('.')) : Readable(path, e.Attr));

    private static bool Readable(string path, FileAttributes a) =>
        path.Length > 3 && (a & FileAttributes.Directory) == 0 && ((a & FileAttributes.Offline) == 0 || (a & Recall) != 0);

    // Is there a thumbnail to show large (F3)? Pictures and videos, else a kind Windows has a handler for; online the kinds the service has pictures of.
    // Not a shortcut: its handler shows what it points to.
    public bool Offers(Entry e, string path) => Can(e, path, Use.Full)
        && (OnlinePath.Is(path) || Media.Is(e) || Path.GetExtension(path) is var x && !x.Equals(".lnk", StringComparison.OrdinalIgnoreCase) && x.Length > 1 && _src.Handles(x));

    // The large picture was asked for and there is none (for now): say so instead of waiting.
    public bool Missing(Entry e, string path, int px)
    {
        string key = KeyOf(path, e, SizeFor(Use.Full, px));
        return _late.ContainsKey(key) || _cache.TryGetValue(key, out var hit) && hit.Bmp == null;
    }

    // The thumbnail if it is ready; null when there is none or it is still being loaded (Loaded is raised when it arrives).
    // px: the longer side of a tile (the card has its own fixed size).
    public Picture? For(Entry e, string path, int px, Use use)
    {
        _ui ??= SynchronizationContext.Current;
        if (!Can(e, path, use)) return null;
        int size = SizeFor(use, px);
        string key = KeyOf(path, e, size);
        if (_cache.TryGetValue(key, out var hit))
        {
            if (hit.At != _order.First) { _order.Remove(hit.At); _order.AddFirst(hit.At); }
            if (hit.Bmp == null) return null;
            if (TakeShape(e, path, hit.Bmp)) Post(() => Loaded?.Invoke());      // (another listing of the file: its shape follows the picture from the next frame)
            return new Picture(hit.Bmp, TurnOf(e, path, hit.Bmp));
        }
        if (_late.TryGetValue(key, out var due) && _now() < due) return null;
        _late.Remove(key);
        if (_pending.Add(key)) Start(key, e, path, size, use != Use.Card);
        return null;
    }

    // The picture of the full-pane view, `px` its longer side: the large thumbnail when it is there, until then whatever smaller one is had or comes fast
    // (never a second request to an online service for that). Only then are the neighbours asked for, so the arrows find them ready.
    public Picture? Full(object owner, Entry e, string path, int px, IReadOnlyList<(Entry E, string Path)> near)
    {
        var keys = new HashSet<string> { KeyOf(path, e, SizeFor(Use.Full, px)), KeyOf(path, e, SizeFor(Use.Tile, 0)) };
        foreach (var (n, p) in near) keys.Add(KeyOf(p, n, SizeFor(Use.Full, px)));
        lock (_wanted) _wanted[owner] = keys;
        if (For(e, path, px, Use.Full) is { } large)
        {
            foreach (var (n, p) in near) For(n, p, px, Use.Full);
            return large;
        }
        foreach (int size in AllSizes)
            if (_cache.TryGetValue(KeyOf(path, e, size), out var hit) && hit.Bmp != null) return new Picture(hit.Bmp, TurnOf(e, path, hit.Bmp));
        return OnlinePath.Is(path) ? null : For(e, path, 0, Use.Tile);
    }

    // The cursor came to this file: what was not had may be asked for again at once.
    public void Urgent(Entry e, string path)
    {
        string head = ShapeKey(path, e) + "|";
        foreach (var k in _late.Keys.Where(k => k.StartsWith(head, StringComparison.Ordinal)).ToList()) _late.Remove(k);
    }

    // What a gallery shows now (px: the longer side of each tile); what it asked for and no longer shows is not loaded when its turn comes.
    public void OnScreen(object owner, IEnumerable<(Entry E, string Path, int Px)> shown)
    {
        var keys = new HashSet<string>();
        foreach (var (e, p, px) in shown) if (Can(e, p, Use.Tile)) keys.Add(KeyOf(p, e, Bucket(px)));
        lock (_wanted) _wanted[owner] = keys;
    }

    // Fills in the shape of a picture or video from what is known, without asking anybody; true when the entry has it.
    // A shape taken from the picture of an online service wins over the listing's.
    public bool Shape(Entry e, string path)
    {
        if (_known.TryGetValue(ShapeKey(path, e), out var s) && (s.Pic || e.Width <= 0))
        {
            (e.Width, e.Height, e.Orient) = s.W > 0 ? (s.W, s.H, (byte)s.O) : (-1, -1, (byte)0);
            return s.W > 0;
        }
        return e.Width > 0 && e.Height > 0;
    }

    // Reads the shapes that are not known yet, a few at a time in the background (never for an online file or one that is not on the disk: those get -1).
    // Each is written to its entry on the UI thread; the task ends after the last one.
    public Task ReadShapes(IReadOnlyList<(Entry E, string Path)> entries)
    {
        _ui ??= SynchronizationContext.Current;
        var need = entries.Where(t => !Shape(t.E, t.Path) && t.E.Width == 0).ToList();
        if (need.Count == 0) return Task.CompletedTask;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Increment(ref _busy);
        Task.Run(() =>
        {
            try
            {
                int n = 0;
                Parallel.ForEach(need, new ParallelOptions { MaxDegreeOfParallelism = 4 }, t =>
                {
                    var s = OnlinePath.Is(t.Path) || !Readable(t.Path, t.E.Attr) ? (0, 0, 0) : Ask(t.Path);
                    bool more = Interlocked.Increment(ref n) % 30 == 0;
                    Post(() => { Know(t.E, t.Path, s); if (more) Loaded?.Invoke(); });      // (a long list is laid out again on the way)
                });
            }
            finally { Post(() => { Loaded?.Invoke(); done.TrySetResult(); }); Interlocked.Decrement(ref _busy); }
        });
        return done.Task;
    }

    // Turned how far clockwise to be seen as it should, in degrees, for a thumbnail that does not have the shape of the picture (portrait / landscape).
    // The EXIF orientation says it when it is known (8: a quarter to the left); without it the usual quarter to the right.
    public static int Turn(Entry e, int bmpW, int bmpH)
    {
        if (e.Width <= 0 || e.Height <= 0 || bmpW <= 0 || bmpH <= 0) return 0;
        bool tall = e.Height > e.Width * 1.08, wide = e.Width > e.Height * 1.08;
        bool bTall = bmpH > bmpW * 1.08, bWide = bmpW > bmpH * 1.08;
        if (!(tall && bWide || wide && bTall)) return 0;
        return e.Orient is 7 or 8 ? 270 : 90;
    }

    public static double Ratio(Entry e) => e.Width > 0 && e.Height > 0 ? (double)e.Width / e.Height : 4.0 / 3;

    // The sizes that are asked for (a window that is resized would otherwise load every picture again for every pixel).
    private static int Bucket(int px) => px <= 256 ? 256 : px <= 384 ? 384 : 512;

    private static readonly int[] AllSizes = { 1920, 1280, 768, 512, 384, 256, CardSize };
    private static int SizeFor(Use use, int px) => use switch { Use.Card => CardSize, Use.Tile => Bucket(px), _ => px <= 768 ? 768 : px <= 1280 ? 1280 : 1920 };

    private static string ShapeKey(string path, Entry e) => path + "|" + e.Time.Ticks + "|" + e.Size;
    private static string KeyOf(string path, Entry e, int size) => ShapeKey(path, e) + "|" + size;

    // An online service turned its picture itself; Windows may have made one from the unturned pixels.
    private static int TurnOf(Entry e, string path, Bitmap bmp) => OnlinePath.Is(path) ? 0 : Turn(e, bmp.Width, bmp.Height);

    private void Start(string key, Entry e, string path, int size, bool tile)
    {
        Interlocked.Increment(ref _busy);
        Task.Run(async () =>
        {
            try
            {
                Bitmap? bmp = null; bool pending = false, failed = false, dropped = false;
                for (int i = 0; i < 40; i++)
                {
                    await _gate.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        if (tile && !IsWanted(key)) { dropped = true; break; }
                        bmp = _src.Load(path, size, out pending);
                        if (pending && i >= 2 && _src.OnDisk(path)) { bmp = _src.Direct(path, size); pending = bmp == null; }      // (see ShellThumbnail.Direct)
                    }
                    catch { pending = false; failed = OnlinePath.Is(path); }      // (a connection that failed is tried again later or when the cursor comes back)
                    finally { _gate.Release(); }
                    if (!pending) break;
                    await _wait(250).ConfigureAwait(false);
                }
                Post(() => Arrived(key, e, path, bmp, pending, failed, dropped));
            }
            finally { Interlocked.Decrement(ref _busy); }
        });
    }

    private void Arrived(string key, Entry e, string path, Bitmap? bmp, bool pending, bool failed, bool dropped)
    {
        _pending.Remove(key);
        if (dropped) return;
        bool online = OnlinePath.Is(path);
        // not had: asked again in a while (also when the cursor comes to the file). Windows may still be making it (a file of a synced folder that
        // has just arrived on the disk answers "pending" for a while, or "none"); a local "none" is therefore not final either.
        if (pending || failed || bmp == null && !online) { _late[key] = _now() + (online ? 20_000 : pending ? 3_000 : 15_000); Retry(); return; }
        if (bmp != null) TakeShape(e, path, bmp);
        Remember(key, bmp);
        Loaded?.Invoke();
    }

    // No shape from the listing or the file, or an online service whose shape disagrees with its picture (which the service turned itself): the picture's shape.
    private bool TakeShape(Entry e, string path, Bitmap bmp)
    {
        if (!(e.Width <= 0 || OnlinePath.Is(path) && Turn(e, bmp.Width, bmp.Height) != 0)) return false;
        (e.Width, e.Height, e.Orient) = (bmp.Width, bmp.Height, (byte)0);
        _known[ShapeKey(path, e)] = (bmp.Width, bmp.Height, 0, true);
        return true;
    }

    private void Know(Entry e, string path, (int W, int H, int O) s)
    {
        _known[ShapeKey(path, e)] = (s.W, s.H, s.O, false);
        (e.Width, e.Height, e.Orient) = s.W > 0 ? (s.W, s.H, (byte)s.O) : (-1, -1, (byte)0);
    }

    private (int, int, int) Ask(string path)
    {
        try { return _src.Shape(path); } catch { return (0, 0, 0); }
    }

    // Asks the panels to draw again a little later, when what was not had may be asked for again.
    private void Retry()
    {
        if (_retrying) return;
        _retrying = true;
        _wait(3_500).ContinueWith(_ => Post(() => { _retrying = false; Loaded?.Invoke(); }));
    }

    private bool IsWanted(string key) { lock (_wanted) return _wanted.Values.Any(w => w.Contains(key)); }

    private void Post(Action a) { if (_ui is { } ui) ui.Post(_ => a(), null); else a(); }

    private void Remember(string key, Bitmap? bmp)
    {
        if (_cache.TryGetValue(key, out var old)) { _order.Remove(old.At); _bytes -= Weight(old.Bmp); }
        _cache[key] = (bmp, _order.AddFirst(key)); _bytes += Weight(bmp);
        while (_bytes > _budget && _order.Count > 1 && _order.Last is { } last && last.Value != key)      // (a picture that is on the screen may be dropped and asked for again; never the one just made)
        {
            var (b, _) = _cache[last.Value]; _cache.Remove(last.Value); _order.RemoveLast(); _bytes -= Weight(b);
            // (not disposed: it may be being drawn this very moment; the garbage collector takes it)
        }
    }
    private static long Weight(Bitmap? b) => b == null ? 64 : (long)b.Width * b.Height * 4;

    // For the tests: returns when no work of this instance is running any more.
    internal async Task Settled() { while (Volatile.Read(ref _busy) > 0) await Task.Delay(5); }
}
