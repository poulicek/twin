using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Twin;

// How large a picture or video is (width x height in pixels), read without loading it: the online services say it in their listings (`Entry.Width`),
// for a local file Windows' property system reads it from the header of the file (what Explorer's Details pane shows). A file of a cloud service that is not
// on this disk (Offline attribute) is never asked: reading it would download it. The answers are kept for a file as it is (path, time, length).
// Windows says the size as the picture is shown (a photo taken upright is taller than wide, whatever its EXIF orientation), and the orientation besides:
// a thumbnail that comes unturned is turned when drawn (PaneView.DrawTile), the shape of the tile stays.
internal static class MediaSize
{
    private static readonly ConcurrentDictionary<string, (int W, int H, int O)> Known = new();

    private static string KeyOf(string path, Entry e) => path + "|" + e.Time.Ticks + "|" + e.Size;

    // Fills in what is known without asking anybody; true when the entry has its size.
    public static bool Fill(Entry e, string path)
    {
        if (e.Width > 0 && e.Height > 0) return true;
        if (Known.TryGetValue(KeyOf(path, e), out var s)) { (e.Width, e.Height, e.Orient) = s.W > 0 ? (s.W, s.H, (byte)s.O) : (-1, -1, (byte)0); return s.W > 0; }
        return false;
    }

    // Reads it (a blocking call for a pool thread); a file that has none gets Width -1 and is not asked again.
    public static void Read(Entry e, string path)
    {
        if (Fill(e, path)) return;
        var s = OnlinePath.Is(path) || !Thumbs.Allowed(path, e.Attr, always: true) ? (0, 0, 0) : Ask(path);
        if (s.Item1 <= 0 && !OnlinePath.Is(path) && Thumbs.Allowed(path, e.Attr, always: true) && Thumbs.ShapeOf(path) is var (tw, th)) s = (tw, th, 0);      // (a kind without the property: the shape of a small thumbnail)
        Known[KeyOf(path, e)] = s;
        (e.Width, e.Height, e.Orient) = s.Item1 > 0 ? (s.Item1, s.Item2, (byte)s.Item3) : (-1, -1, (byte)0);
    }

    // The entry is set from what a thumbnail shows (a kind the property system knows nothing about).
    public static void FromPicture(Entry e, string path, int w, int h)
    {
        if (w <= 0 || h <= 0) return;
        (e.Width, e.Height, e.Orient) = (w, h, 0); Known[KeyOf(path, e)] = (w, h, 0);
    }

    public static double Ratio(Entry e) => e.Width > 0 && e.Height > 0 ? (double)e.Width / e.Height : 4.0 / 3;

    // Turned how far clockwise to be seen as it should, in degrees, for a thumbnail that does not have the shape of the tile (portrait / landscape).
    // The EXIF orientation says it when it is known (8: a quarter to the left); without it the usual quarter to the right.
    public static int Turn(Entry e, int bmpW, int bmpH)
    {
        if (e.Width <= 0 || e.Height <= 0 || bmpW <= 0 || bmpH <= 0) return 0;
        bool tall = e.Height > e.Width * 1.08, wide = e.Width > e.Height * 1.08;
        bool bTall = bmpH > bmpW * 1.08, bWide = bmpW > bmpH * 1.08;
        if (!(tall && bWide || wide && bTall)) return 0;
        return e.Orient is 7 or 8 ? 270 : 90;
    }

    private static (int, int, int) Ask(string path)
    {
        var id = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0, ref id, out var store) != 0 || store == null) return (0, 0, 0);
        try
        {
            int w = Int(store, ImageGuid, 3), h = Int(store, ImageGuid, 4);
            if (w <= 0 || h <= 0) { w = Int(store, VideoGuid, 3); h = Int(store, VideoGuid, 4); }
            if (w <= 0 || h <= 0) return (0, 0, 0);
            return (w, h, Int(store, OrientationGuid, 274));      // (the size is already as shown: measured, a JPEG of 2592 x 1944 with orientation 6 is 1944 x 2592 here)
        }
        catch { return (0, 0, 0); }
        finally { Marshal.FinalReleaseComObject(store); }
    }

    private static readonly Guid ImageGuid = new("6444048F-4C8B-11D1-8B70-080036B11A03"), VideoGuid = new("64440491-4C8B-11D1-8B70-080036B11A03"), OrientationGuid = new("14B81DA1-0135-4D31-96D9-6CBFC9671A99");

    private static int Int(IPropertyStore store, Guid fmt, int pid)
    {
        var key = new PROPERTYKEY { fmtid = fmt, pid = pid };
        if (store.GetValue(ref key, out var v) != 0) return 0;
        try { return v.vt == 18 ? v.i & 0xFFFF : v.vt is 19 or 3 or 22 or 23 ? v.i : 0; }      // VT_UI4, VT_UI2, VT_I4, VT_INT, VT_UINT
        finally { PropVariantClear(ref v); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct PROPERTYKEY { public Guid fmtid; public int pid; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] private struct PROPVARIANT { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public int i; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint c);
        [PreserveSig] int GetAt(uint i, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT v);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT v);
        [PreserveSig] int Commit();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr ctx, int flags, ref Guid iid, out IPropertyStore store);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT v);
}
