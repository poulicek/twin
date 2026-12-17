using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Twin;

// Thumbnails of files, from the same shell source as File Explorer (only when the shell has a real thumbnail:
// a program has none and gets nothing). Loaded in the background. In a OneDrive folder the thumbnails come from OneDrive, also for
// online-only files and without downloading them; its first answer is "pending", so the question is repeated for a while.
internal static class Thumbs
{
    public const int Size = 192;
    private static readonly Dictionary<string, Bitmap?> Cache = new();
    private static readonly HashSet<string> Pending = new();
    private static readonly HashSet<string> Late = new();      // still pending when we stopped asking
    private static SynchronizationContext? _ui;
    public static event Action? Loaded;

    // The thumbnail if it is ready; null if there is none or it is still being loaded (Loaded is raised when it arrives).
    public static Bitmap? Get(string path, DateTime stamp, long length)
    {
        _ui ??= SynchronizationContext.Current;
        string key = path + "|" + stamp.Ticks + "|" + length;
        if (Cache.TryGetValue(key, out var b)) return b;
        if (!Late.Contains(key) && Pending.Add(key))
        {
            Task.Run(async () =>
            {
                Bitmap? bmp = null; bool pending = false;
                for (int i = 0; i < 40; i++)
                {
                    try { bmp = Load(path, out pending); } catch { pending = false; }
                    if (!pending) break;
                    await Task.Delay(250).ConfigureAwait(false);
                }
                _ui?.Post(_ =>
                {
                    Pending.Remove(key);
                    if (pending) { Late.Add(key); return; }      // not "has none": asked again when the cursor comes back to the file
                    if (Cache.Count > 60) { foreach (var o in Cache.Values) o?.Dispose(); Cache.Clear(); }
                    Cache[key] = bmp; Loaded?.Invoke();
                }, null);
            });
        }
        return null;
    }

    // The cursor is on another file: what was late may be asked for again.
    public static void Moved() => Late.Clear();

    // False for what must not be read just to show a picture: the OneDrive listing and files moved to slow storage (Offline without the
    // recall flag of a cloud file).
    public static bool Allowed(string path, FileAttributes attr) =>
        path.Length > 3 && !OnlinePath.Is(path) && (attr & FileAttributes.Directory) == 0 && ((attr & FileAttributes.Offline) == 0 || (attr & (FileAttributes)0x440000) != 0);

    private static Bitmap? Load(string path, out bool pending)
    {
        pending = false;
        var id = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out var f) != 0 || f == null) return null;
        IntPtr h = IntPtr.Zero;
        try
        {
            int hr = f.GetImage(new SIZE { cx = Size, cy = Size }, 0x8 /* thumbnail only */, out h);
            pending = hr == unchecked((int)0x8004B205);      // WTS_E_EXTRACTIONPENDING
            if (hr != 0 || h == IntPtr.Zero) return null;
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
