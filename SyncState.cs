using System.Runtime.InteropServices;

namespace Twin;

// Which items of a folder OneDrive has in sync, read for the whole folder at once from the file system (well under a millisecond). Windows hides this from
// a program unless the thread asks to see placeholders. An item that is not in the answer may be on its way: SyncScan, slow, tells.
internal static unsafe class SyncStates
{
    private const uint InSyncState = 8, Reparse = 0x400; private const sbyte Expose = 2;      // (CF_PLACEHOLDER_STATE_IN_SYNC, PHCM_EXPOSE_PLACEHOLDERS)

    public static HashSet<string> InSync(string folder)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            var before = RtlSetThreadPlaceholderCompatibilityMode(Expose);
            try
            {
                FindData f;
                var h = FindFirstFileExW(Path.Combine(folder, "*"), 1 /*no short names*/, &f, 0, IntPtr.Zero, 2 /*large fetch*/);
                if (h == -1) return names;
                try
                {
                    do if ((CfGetPlaceholderStateFromAttributeTag(f.Attr, (f.Attr & Reparse) != 0 ? f.Tag : 0) & InSyncState) != 0) names.Add(new string(f.Name));
                    while (FindNextFileW(h, &f));
                }
                finally { FindClose(h); }
            }
            finally { if (before >= 0) RtlSetThreadPlaceholderCompatibilityMode(before); }      // (a pool thread: the next one on it must see what it expects)
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }      // a Windows without cloud files
        return names;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct FindData { public uint Attr; public long Created, Read, Written; public uint SizeHigh, SizeLow, Tag, Reserved; public fixed char Name[260]; public fixed char Short[14]; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindFirstFileExW(string path, int level, FindData* data, int search, IntPtr filter, int flags);
    [DllImport("kernel32.dll")] private static extern bool FindNextFileW(IntPtr h, FindData* data);
    [DllImport("kernel32.dll")] private static extern bool FindClose(IntPtr h);
    [DllImport("ntdll.dll")] private static extern sbyte RtlSetThreadPlaceholderCompatibilityMode(sbyte mode);
    [DllImport("cldapi.dll")] private static extern uint CfGetPlaceholderStateFromAttributeTag(uint attributes, uint tag);
}

// Whether OneDrive is transferring an item right now (the blue arrows of Explorer): not in the file attributes, only in the shell property System.SyncTransferStatusFlags.
internal sealed class SyncScan : IDirScan
{
    private const uint Transferring = 1; private const int FastPropertiesOnly = 8;      // (GPS_FASTPROPERTIESONLY: the full handler of some types, e.g. .exe, fails while the file is being uploaded)

    public Cloud Scan(string path) => Transferring_(path) ? Cloud.Syncing : Cloud.None;

    private static bool Transferring_(string path)
    {
        try
        {
            var key = default(PropKey);
            if (PSGetPropertyKeyFromName("System.SyncTransferStatusFlags", ref key) != 0) return false;
            var iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, FastPropertiesOnly, ref iid, out var store) != 0) return false;
            try
            {
                if (store.GetValue(ref key, out var v) != 0) return false;
                bool on = v.Type == 19 && (v.Value & Transferring) != 0;      // VT_UI4
                PropVariantClear(ref v);
                return on;
            }
            finally { Marshal.ReleaseComObject(store); }
        }
        catch { return false; }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct PropKey { public Guid Fmt; public uint Pid; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] private struct PropVariant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public uint Value; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint i, out PropKey key);
        [PreserveSig] int GetValue(ref PropKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr bc, int flags, ref Guid iid, out IPropertyStore store);
    [DllImport("propsys.dll", CharSet = CharSet.Unicode)] private static extern int PSGetPropertyKeyFromName(string name, ref PropKey key);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant v);
}
