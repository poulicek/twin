using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Twin;

// Where Thumbnails gets its pictures and shapes in Twin. Local files: the same shell source as File Explorer (only when the shell has a real thumbnail:
// a program has none and gets nothing). In a OneDrive folder the thumbnails come from OneDrive, also for online-only files and without downloading them;
// its first answer is "pending", so the question is repeated for a while (Thumbnails). In OneDrive and Google Drive (the listing itself) they come from
// the service (`IOnlineService.Thumbnail`). Every call blocks: pool threads only.
internal sealed class ShellThumbnail : IThumbnailSource
{
    public Bitmap? Load(string path, int size, out bool pending)
    {
        pending = false;
        if (OnlinePath.Is(path)) return Online(path, size);
        path = ArchivePreview.Local(path);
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

    // The size of a local picture or video as it is shown, from Windows' property system; a kind without the property: the shape of a small thumbnail.
    public (int W, int H, int Orient) Shape(string path)
    {
        path = ArchivePreview.Local(path);
        var s = MediaSize.Read(path);
        if (s.W > 0) return s;
        try { using var b = Load(path, 64, out _); return b == null ? (0, 0, 0) : (b.Width, b.Height, 0); } catch { return (0, 0, 0); }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _handles = new(StringComparer.OrdinalIgnoreCase);

    // IThumbnailProvider or the older IExtractImage (fonts) is registered for the kind.
    public bool Handles(string extension) => _handles.GetOrAdd(extension, x => Handler(x, "{e357fccd-a995-4576-b01f-234630154e96}", out _) || Handler(x, "{BB2E617C-0920-11d1-9A0B-00C04FC2D6C1}", out _));

    private static bool Handler(string extension, string kind, out Guid id)
    {
        var clsid = new StringBuilder(64); int len = clsid.Capacity; id = default;
        return AssocQueryString(0, 16 /* ASSOCSTR_SHELLEXTENSION */, extension, kind, clsid, ref len) == 0 && Guid.TryParse(clsid.ToString(), out id);
    }

    // Is the whole file on this disk (not a placeholder of a cloud service: reading it would download it)?
    public bool OnDisk(string path)
    {
        if (OnlinePath.Is(path)) return false;
        try { return File.GetAttributes(path) is var a && (a & FileAttributes.Offline) == 0 && !CloudRule.OnlineOnly(a); } catch { return false; }
    }

    // The thumbnail made by the handler Windows has for the kind of file, from the file itself. In a synced OneDrive folder the shell hands every request
    // to OneDrive, which for a file that has arrived on the disk may answer "pending" for good (measured: minutes, until the file was opened elsewhere);
    // the handler of the kind (the same one Explorer uses for a plain folder) gives it at once. Only for files that are wholly on this disk.
    public Bitmap? Direct(string path, int size)
    {
        if (!Handler(Path.GetExtension(path), "{e357fccd-a995-4576-b01f-234630154e96}", out var id)) return null;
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

    // The picture of the online service itself (a request). Only for an account that is signed in: asking never opens a sign-in.
    private static Bitmap? Online(string path, int size)
    {
        var service = OnlineServices.Of(path);
        if (!service.Ready(path) || service.Thumbnail(path, size) is not { Length: > 0 } bytes) return null;
        using var ms = new MemoryStream(bytes);
        using var img = Image.FromStream(ms);
        if (OnlinePath.IsDevice(path)) Upright(img);
        double k = Math.Min(1.0, (double)size / Math.Max(img.Width, img.Height));      // (the service may answer with more than was asked for)
        var res = new Bitmap(Math.Max(1, (int)(img.Width * k)), Math.Max(1, (int)(img.Height * k)));
        using (var g = Graphics.FromImage(res)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(img, 0, 0, res.Width, res.Height); }
        return res;
    }

    // A service turns its picture itself, a device gives it as it was taken.
    internal static void Upright(Image img)
    {
        const int Orientation = 0x112;
        if (!img.PropertyIdList.Contains(Orientation) || img.GetPropertyItem(Orientation)?.Value is not { Length: > 0 } v) return;
        var turn = v[0] switch { 2 => RotateFlipType.RotateNoneFlipX, 3 => RotateFlipType.Rotate180FlipNone, 4 => RotateFlipType.RotateNoneFlipY, 5 => RotateFlipType.Rotate90FlipX,
            6 => RotateFlipType.Rotate90FlipNone, 7 => RotateFlipType.Rotate270FlipX, 8 => RotateFlipType.Rotate270FlipNone, _ => RotateFlipType.RotateNoneFlipNone };
        if (turn != RotateFlipType.RotateNoneFlipNone) img.RotateFlip(turn);
    }

    // A 32-bit DIB section as a bitmap (opaque: its alpha bytes mean nothing and are set).
    private static Bitmap? FromHandle(IntPtr h, bool opaque)
    {
        if (GetObject(h, Marshal.SizeOf<BITMAP>(), out var bm) == 0 || bm.bmBits == IntPtr.Zero || bm.bmBitsPixel != 32) return null;
        // GetDIBits and not the bits themselves: a section may keep its rows bottom-up (the thumbnail of a font does), and only asking for the rows says which.
        var head = new BITMAPINFO { biSize = 40, biWidth = bm.bmWidth, biHeight = -bm.bmHeight /* top row first */, biPlanes = 1, biBitCount = 32 };
        var pixels = new byte[bm.bmWidth * 4 * bm.bmHeight];
        var dc = CreateCompatibleDC(IntPtr.Zero);
        try { if (GetDIBits(dc, h, 0, bm.bmHeight, pixels, ref head, 0) != bm.bmHeight) return null; }
        finally { DeleteDC(dc); }
        if (opaque) for (int x = 3; x < pixels.Length; x += 4) pixels[x] = 255;
        var res = new Bitmap(bm.bmWidth, bm.bmHeight, PixelFormat.Format32bppPArgb);
        var data = res.LockBits(new Rectangle(0, 0, res.Width, res.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try { for (int y = 0; y < bm.bmHeight; y++) Marshal.Copy(pixels, y * bm.bmWidth * 4, data.Scan0 + y * data.Stride, bm.bmWidth * 4); }
        finally { res.UnlockBits(data); }
        return res;
    }

    [ComImport, Guid("e357fccd-a995-4576-b01f-234630154e96"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IThumbnailProvider { [PreserveSig] int GetThumbnail(int cx, out IntPtr hbmp, out int alpha); }
    [ComImport, Guid("b824b49d-22ac-4161-ac8a-9916e8fa3f7f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInitializeWithStream { [PreserveSig] int Initialize(IStream s, int mode); }
    [ComImport, Guid("b7d14566-0509-4cce-a71f-0a554233bd9b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInitializeWithFile { [PreserveSig] int Initialize([MarshalAs(UnmanagedType.LPWStr)] string path, int mode); }
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] private static extern int AssocQueryString(int flags, int str, string assoc, string extra, StringBuilder outp, ref int len);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateStreamOnFileEx(string file, int mode, int attr, bool create, IntPtr tmpl, out IStream s);

    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public short bmPlanes, bmBitsPixel; public IntPtr bmBits; }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbm); }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string path, IntPtr ctx, ref Guid iid, out IShellItemImageFactory item);
    [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr h, int cb, out BITMAP bm);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFO { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPels, biYPels, biClrUsed, biClrImportant, c0, c1, c2; }
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bmp, int start, int lines, byte[] bits, ref BITMAPINFO info, int usage);
}
