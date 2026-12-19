using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Twin;

// Thumbnails of files, from the same shell source as File Explorer (only when the shell has a real thumbnail:
// a program has none and gets nothing). Loaded in the background. In a OneDrive folder the thumbnails come from OneDrive, also for
// online-only files and without downloading them; its first answer is "pending", so the question is repeated for a while.
// In OneDrive and Google Drive (the listing itself) they come from the service (`IOnlineService.Thumbnail`), for files of the kinds in `OnlineKinds`.
internal static class Thumbs
{
    public const int Size = 192;
    public static bool Enabled = true;      // the user's switch (Ctrl+Q): off = nothing is asked for, nothing is shown
    // Kept in memory only (nothing is written to disk by Twin), the least recently shown go first when the pictures take more than Budget bytes.
    // (What stays after a restart is Windows' own thumbnail cache, which the shell fills and manages for the thumbnails of local and synced files.)
    private const long Budget = 96L << 20;
    private static readonly Dictionary<string, (Bitmap? Bmp, LinkedListNode<string> At)> Cache = new();
    private static readonly LinkedList<string> Order = new();      // most recently used first
    private static long _bytes;
    private static readonly HashSet<string> Pending = new();
    private static readonly Dictionary<string, long> Late = new();      // not had (still pending, failed, or none yet) -> when it may be asked again
    private static bool _retrying;
    private static SynchronizationContext? _ui;
    private static readonly SemaphoreSlim Gate = new(4);        // a gallery asks for dozens at once: only a few are loaded at a time
    private static readonly Dictionary<object, HashSet<string>> Wanted = new();      // what each gallery shows now: the rest of its requests is dropped
    public static event Action? Loaded;

    // The sizes that are asked for (a window that is resized would otherwise load every picture again for every pixel).
    public static int Bucket(int px) => px <= 256 ? 256 : px <= 384 ? 384 : 512;
    public static string KeyOf(string path, DateTime stamp, long length, int size = Size) => path + "|" + stamp.Ticks + "|" + length + "|" + size;
    public static void Want(object owner, HashSet<string> keys) { lock (Wanted) Wanted[owner] = keys; }
    private static bool IsWanted(string key) { lock (Wanted) return Wanted.Values.Any(w => w.Contains(key)); }

    // The thumbnail if it is ready; null if there is none or it is still being loaded (Loaded is raised when it arrives).
    // tile: asked for by a gallery (dropped when it scrolled away before its turn came, and wanted whatever the switch for the card says)
    public static Bitmap? Get(string path, DateTime stamp, long length, int size = Size, bool tile = false)
    {
        _ui ??= SynchronizationContext.Current;
        string key = KeyOf(path, stamp, length, size);
        if (Cache.TryGetValue(key, out var hit)) { if (hit.At != Order.First) { Order.Remove(hit.At); Order.AddFirst(hit.At); } return hit.Bmp; }
        if (Late.TryGetValue(key, out var due) && Environment.TickCount64 < due) return null;
        Late.Remove(key);
        if (Pending.Add(key))
        {
            Task.Run(async () =>
            {
                Bitmap? bmp = null; bool pending = false, failed = false, dropped = false;
                for (int i = 0; i < 40; i++)
                {
                    await Gate.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        if (tile && !IsWanted(key)) { dropped = true; break; }
                        bmp = Load(path, size, out pending);
                        if (pending && i >= 2 && OnDisk(path)) { bmp = Direct(path, size); pending = bmp == null; }      // (see Direct)
                    }
                    catch { pending = false; failed = OnlinePath.Is(path); }      // (a connection that failed is tried again when the cursor comes back)
                    finally { Gate.Release(); }
                    if (!pending) break;
                    await Task.Delay(250).ConfigureAwait(false);
                }
                _ui?.Post(_ =>
                {
                    Pending.Remove(key);
                    if (dropped) return;
                    // not had: asked again in a while (also when the cursor comes to the file). Windows may still be making it (a file of a synced folder that
                    // has just arrived on the disk answers "pending" for a while, or "none"); a local "none" is therefore not final either.
                    if (pending || failed || bmp == null && !OnlinePath.Is(path)) { Late[key] = Environment.TickCount64 + (OnlinePath.Is(path) ? 20_000 : pending ? 3_000 : 15_000); Retry(); return; }
                    Remember(key, bmp); Loaded?.Invoke();
                }, null);
            });
        }
        return null;
    }

    // Asks the panels to draw again a little later, when what was not had may be asked for again.
    private static void Retry()
    {
        if (_retrying) return;
        _retrying = true;
        Task.Delay(3_500).ContinueWith(_ => _ui?.Post(_ => { _retrying = false; Loaded?.Invoke(); }, null));
    }

    private static void Remember(string key, Bitmap? bmp)
    {
        if (Cache.TryGetValue(key, out var old)) { Order.Remove(old.At); _bytes -= Weight(old.Bmp); }
        Cache[key] = (bmp, Order.AddFirst(key)); _bytes += Weight(bmp);
        while (_bytes > Budget && Order.Count > 1 && Order.Last is { } last && last.Value != key)      // (a picture that is on the screen may be dropped and asked for again; never the one just made)
        {
            var (b, _) = Cache[last.Value]; Cache.Remove(last.Value); Order.RemoveLast(); _bytes -= Weight(b);
            // (not disposed: it may be being drawn this very moment; the garbage collector takes it)
        }
    }
    private static long Weight(Bitmap? b) => b == null ? 64 : (long)b.Width * b.Height * 4;

    // The shape of a local file's thumbnail (width, height; 0, 0 = none), a blocking call for a pool thread.
    public static (int, int) ShapeOf(string path)
    {
        try { using var b = Load(path, 64, out _); return b == null ? (0, 0) : (b.Width, b.Height); } catch { return (0, 0); }
    }

    // The cursor is on another file: what was late may be asked for again.
    public static void Moved() => Late.Clear();

    // Online services have a picture for these kinds of files; a request for any other would only be answered with "none".
    private static readonly HashSet<string> OnlineKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        "jpg", "jpeg", "jpe", "png", "gif", "bmp", "tif", "tiff", "webp", "heic", "heif", "avif", "svg", "ico", "raw", "dng", "cr2", "nef", "arw",
        "mp4", "mov", "m4v", "avi", "mkv", "wmv", "webm", "mpg", "mpeg", "3gp", "pdf", "docx", "xlsx", "pptx", "doc", "xls", "ppt", "odt", "ods", "odp",
    };

    // False for what must not be read just to show a picture: switched off by the user, files moved to slow storage (Offline without the recall
    // flag of a cloud file), online files of a kind that has no picture.
    public static bool Allowed(string path, FileAttributes attr, bool always = false) =>
        (Enabled || always) && (OnlinePath.Is(path)
            ? OnlineKinds.Contains(Path.GetExtension(path).TrimStart('.'))
            : path.Length > 3 && (attr & FileAttributes.Directory) == 0 && ((attr & FileAttributes.Offline) == 0 || (attr & (FileAttributes)0x440000) != 0));

    private static Bitmap? Load(string path, int size, out bool pending)
    {
        pending = false;
        if (OnlinePath.Is(path)) return Online(path, size);
        var id = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out var f) != 0 || f == null) return null;
        IntPtr h = IntPtr.Zero;
        try
        {
            int hr = f.GetImage(new SIZE { cx = size, cy = size }, 0x8 /* thumbnail only */, out h);
            pending = hr == unchecked((int)0x8004B205);      // WTS_E_EXTRACTIONPENDING
            if (hr != 0 || h == IntPtr.Zero) return null;
            return FromHandle(h, false);
        }
        finally { if (h != IntPtr.Zero) DeleteObject(h); Marshal.FinalReleaseComObject(f); }
    }

    // A 32-bit DIB section as a bitmap (opaque: its alpha bytes mean nothing and are set).
    private static Bitmap? FromHandle(IntPtr h, bool opaque)
    {
        if (GetObject(h, Marshal.SizeOf<BITMAP>(), out var bm) == 0 || bm.bmBits == IntPtr.Zero || bm.bmBitsPixel != 32) return null;
        var res = new Bitmap(bm.bmWidth, bm.bmHeight, PixelFormat.Format32bppPArgb);
        var data = res.LockBits(new Rectangle(0, 0, res.Width, res.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var row = new byte[bm.bmWidth * 4];
            for (int y = 0; y < bm.bmHeight; y++)
            {
                Marshal.Copy(bm.bmBits + y * bm.bmWidthBytes, row, 0, row.Length);
                if (opaque) for (int x = 3; x < row.Length; x += 4) row[x] = 255;
                Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
            }
        }
        finally { res.UnlockBits(data); }
        return res;
    }

    // Is the whole file on this disk (not a placeholder of a cloud service: reading it would download it)?
    private static bool OnDisk(string path)
    {
        if (OnlinePath.Is(path)) return false;
        try { return (File.GetAttributes(path) & (FileAttributes.Offline | (FileAttributes)0x440000)) == 0; } catch { return false; }
    }

    // The thumbnail made by the handler Windows has for the kind of file, from the file itself. In a synced OneDrive folder the shell hands every request
    // to OneDrive, which for a file that has arrived on the disk may answer "pending" for good (measured: minutes, until the file was opened elsewhere);
    // the handler of the kind (the same one Explorer uses for a plain folder) gives it at once. Only for files that are wholly on this disk.
    private static Bitmap? Direct(string path, int size)
    {
        var clsid = new StringBuilder(64); int len = clsid.Capacity;
        if (AssocQueryString(0, 16 /* ASSOCSTR_SHELLEXTENSION */, Path.GetExtension(path), "{e357fccd-a995-4576-b01f-234630154e96}", clsid, ref len) != 0 || !Guid.TryParse(clsid.ToString(), out var id)) return null;
        object? o = null; IStream? s = null;
        try
        {
            if (Type.GetTypeFromCLSID(id) is not { } t || (o = Activator.CreateInstance(t)) is not IThumbnailProvider tp) return null;
            if (o is IInitializeWithStream ws) { if (SHCreateStreamOnFileEx(path, 0x40 /* read, share all */, 0, false, IntPtr.Zero, out s) != 0 || ws.Initialize(s, 0) != 0) return null; }
            else if (o is IInitializeWithFile wf) { if (wf.Initialize(path, 0) != 0) return null; }
            else return null;
            if (tp.GetThumbnail(size, out var h, out int alpha) != 0 || h == IntPtr.Zero) return null;
            try { return FromHandle(h, alpha != 2 /* WTSAT_ARGB */); } finally { DeleteObject(h); }
        }
        catch { return null; }
        finally { if (o != null) Marshal.FinalReleaseComObject(o); if (s != null) Marshal.FinalReleaseComObject(s); }
    }

    [ComImport, Guid("e357fccd-a995-4576-b01f-234630154e96"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IThumbnailProvider { [PreserveSig] int GetThumbnail(int cx, out IntPtr hbmp, out int alpha); }
    [ComImport, Guid("b824b49d-22ac-4161-ac8a-9916e8fa3f7f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInitializeWithStream { [PreserveSig] int Initialize(IStream s, int mode); }
    [ComImport, Guid("b7d14566-0509-4cce-a71f-0a554233bd9b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInitializeWithFile { [PreserveSig] int Initialize([MarshalAs(UnmanagedType.LPWStr)] string path, int mode); }
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] private static extern int AssocQueryString(int flags, int str, string assoc, string extra, StringBuilder outp, ref int len);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateStreamOnFileEx(string file, int mode, int attr, bool create, IntPtr tmpl, out IStream s);

    // The picture of the online service itself (a request: pool thread). Only for an account that is signed in: asking never opens a sign-in.
    private static Bitmap? Online(string path, int size)
    {
        var service = OnlineServices.Of(path);
        if (!service.Ready(path) || service.Thumbnail(path, size) is not { Length: > 0 } bytes) return null;
        using var ms = new MemoryStream(bytes);
        using var img = Image.FromStream(ms);
        double k = Math.Min(1.0, (double)size / Math.Max(img.Width, img.Height));      // (the service may answer with more than was asked for)
        var res = new Bitmap(Math.Max(1, (int)(img.Width * k)), Math.Max(1, (int)(img.Height * k)));
        using (var g = Graphics.FromImage(res)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(img, 0, 0, res.Width, res.Height); }
        return res;
    }

    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public short bmPlanes, bmBitsPixel; public IntPtr bmBits; }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbm); }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string path, IntPtr ctx, ref Guid iid, out IShellItemImageFactory item);
    [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr h, int cb, out BITMAP bm);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);
}
