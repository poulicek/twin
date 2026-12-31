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
    private const int Transferring = 1;

    public Cloud Scan(string path)
    {
        try
        {
            using var store = PropertyStore.Open(path, true);
            return store != null && (store.Number("System.SyncTransferStatusFlags") & Transferring) != 0 ? Cloud.Syncing : Cloud.None;
        }
        catch { return Cloud.None; }
    }
}
