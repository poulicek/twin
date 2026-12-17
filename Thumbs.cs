using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Twin;

// Thumbnails of files, from the same shell source as File Explorer (only when the shell has a real thumbnail:
// a text file or a program has none and gets nothing). Loaded in the background; never for online-only files.
internal static class Thumbs
{
    public const int Size = 192;
    private static readonly Dictionary<string, Bitmap?> Cache = new();
    private static readonly HashSet<string> Pending = new();
    private static SynchronizationContext? _ui;
    public static event Action? Loaded;

    // The thumbnail if it is ready; null if there is none or it is still being loaded (Loaded is raised when it arrives).
    public static Bitmap? Get(string path, DateTime stamp, long length)
    {
        _ui ??= SynchronizationContext.Current;
        string key = path + "|" + stamp.Ticks + "|" + length;
        if (Cache.TryGetValue(key, out var b)) return b;
        if (Pending.Add(key))
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Bitmap? bmp = null;
                try { bmp = Load(path); } catch { }
                _ui?.Post(_ =>
                {
                    if (Cache.Count > 60) { foreach (var o in Cache.Values) o?.Dispose(); Cache.Clear(); }
                    Cache[key] = bmp; Pending.Remove(key); Loaded?.Invoke();
                }, null);
            });
        }
        return null;
    }

    // False for what must not be read just to show a picture: online-only files and anything of the OneDrive listing.
    public static bool Allowed(string path, FileAttributes attr) =>
        path.Length > 3 && !OnlinePath.Is(path) && (attr & (FileAttributes.Directory | FileAttributes.Offline | (FileAttributes)0x400000 | (FileAttributes)0x40000)) == 0;

    private static Bitmap? Load(string path)
    {
        var id = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out var f) != 0 || f == null) return null;
        IntPtr h = IntPtr.Zero;
        try
        {
            if (f.GetImage(new SIZE { cx = Size, cy = Size }, 0x8 /* thumbnail only */, out h) != 0 || h == IntPtr.Zero) return null;
            if (GetObject(h, Marshal.SizeOf<BITMAP>(), out var bm) == 0 || bm.bmBits == IntPtr.Zero || bm.bmBitsPixel != 32) return null;
            var res = new Bitmap(bm.bmWidth, bm.bmHeight, PixelFormat.Format32bppPArgb);
            var data = res.LockBits(new Rectangle(0, 0, res.Width, res.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                for (int y = 0; y < bm.bmHeight; y++)
                {
                    var row = new byte[bm.bmWidth * 4];
                    Marshal.Copy(bm.bmBits + y * bm.bmWidthBytes, row, 0, row.Length);
                    Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
                }
            }
            finally { res.UnlockBits(data); }
            return res;
        }
        finally { if (h != IntPtr.Zero) DeleteObject(h); Marshal.FinalReleaseComObject(f); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public short bmPlanes, bmBitsPixel; public IntPtr bmBits; }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbm); }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string path, IntPtr ctx, ref Guid iid, out IShellItemImageFactory item);
    [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr h, int cb, out BITMAP bm);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);
}
