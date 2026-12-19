using System.Runtime.InteropServices;

namespace Twin;

// How large a local picture or video is (width x height in pixels) and its EXIF orientation, read from the header of the file by Windows' property system
// (what Explorer's Details pane shows), without loading it. Windows says the size as the picture is shown (a photo taken upright is taller than wide,
// whatever its EXIF orientation). Used only by ShellThumbnail: Thumbnails decides which files may be asked (never a file that is not on the disk) and keeps the answers.
internal static class MediaSize
{
    // A blocking call for a pool thread; 0, 0 = the file does not say.
    public static (int W, int H, int Orient) Read(string path)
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
