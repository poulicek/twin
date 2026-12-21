using System.Runtime.InteropServices;

namespace Twin;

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
