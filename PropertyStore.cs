using System.Runtime.InteropServices;

namespace Twin;

// An item's properties from the Windows property system, by their names ("System.Image.Dimensions"), to be read, a date also to be written; blocking calls for a pool thread. Null from Open: the item
// has none to be read. `fast`: only what is stored without opening the file (one that is only online is not downloaded; the full handler of some types, e.g. .exe, fails while the
// file is being uploaded). Used by ShellProps, MediaSize, TakenDate and SyncScan; what is written for Windows' taskbar is PadRegister's.
internal sealed class PropertyStore : IDisposable
{
    private readonly IPropertyStore _store;
    private PropertyStore(IPropertyStore store) => _store = store;

    public static PropertyStore? Open(string path, bool fast) => Open(path, fast, false, out _);

    // write: for SetDate; hr says why there is none.
    public static PropertyStore? Open(string path, bool fast, bool write, out int hr)
    {
        var iid = typeof(IPropertyStore).GUID;
        hr = SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, write ? 2 /* GPS_READWRITE */ : fast ? 8 /* GPS_FASTPROPERTIESONLY */ : 0, ref iid, out var store);
        return hr == 0 && store != null ? new(store) : null;
    }

    public void Dispose() => Marshal.FinalReleaseComObject(_store);

    // As Windows shows it, in the user's language.
    public string? Text(string name)
    {
        var key = default(PROPERTYKEY);
        if (PSGetPropertyKeyFromName(name, ref key) != 0 || _store.GetValue(ref key, out var v) != 0) return null;
        try
        {
            if (v.vt == 0) return null;
            if (PSFormatForDisplayAlloc(ref key, ref v, 0, out var s) != 0 || s == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUni(s)?.Trim(); } finally { Marshal.FreeCoTaskMem(s); }
        }
        finally { PropVariantClear(ref v); }
    }

    // 0: it has none.
    public int Number(string name)
    {
        var key = default(PROPERTYKEY);
        if (PSGetPropertyKeyFromName(name, ref key) != 0 || _store.GetValue(ref key, out var v) != 0) return 0;
        try { return v.vt == 18 ? v.i & 0xFFFF : v.vt is 19 or 3 or 22 or 23 ? v.i : 0; }      // VT_UI2, VT_UI4, VT_I4, VT_INT, VT_UINT
        finally { PropVariantClear(ref v); }
    }

    // In the time of this PC; null: it has none.
    public DateTime? Date(string name)
    {
        var key = default(PROPERTYKEY);
        if (PSGetPropertyKeyFromName(name, ref key) != 0 || _store.GetValue(ref key, out var v) != 0) return null;
        try { return v.vt == 64 /* VT_FILETIME */ && v.l > 0 ? DateTime.FromFileTime(v.l) : null; } finally { PropVariantClear(ref v); }
    }

    // Written into the file at once (Open with write); not 0 = why not.
    public int SetDate(string name, DateTime date)
    {
        var key = default(PROPERTYKEY); var v = new PROPVARIANT { vt = 64, l = date.ToFileTime() };
        int hr = PSGetPropertyKeyFromName(name, ref key); if (hr == 0) hr = _store.SetValue(ref key, ref v);
        return hr != 0 ? hr : _store.Commit();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct PROPERTYKEY { public Guid fmtid; public uint pid; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] private struct PROPVARIANT { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public int i; [FieldOffset(8)] public long l; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint c);
        [PreserveSig] int GetAt(uint i, out PROPERTYKEY k);
        [PreserveSig] int GetValue(ref PROPERTYKEY k, out PROPVARIANT v);
        [PreserveSig] int SetValue(ref PROPERTYKEY k, ref PROPVARIANT v);
        [PreserveSig] int Commit();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr bc, int flags, ref Guid iid, out IPropertyStore store);
    [DllImport("propsys.dll", CharSet = CharSet.Unicode)] private static extern int PSGetPropertyKeyFromName(string name, ref PROPERTYKEY key);
    [DllImport("propsys.dll")] private static extern int PSFormatForDisplayAlloc(ref PROPERTYKEY key, ref PROPVARIANT v, int flags, out IntPtr text);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT v);
}
