using System.Runtime.InteropServices;

namespace Twin;

// Files and folders as Windows itself handles them: one object for all of them. The Explorer menu, sharing and dragging get it here. Dragging works
// for items of different folders (search results) too; Windows has no menu for those, and it must not be made from the folder of the first one:
// that would act on files of the same names there.
internal static class ShellItems
{
    public static readonly Guid Menu = new("3981E225-F559-11D3-8E3A-00C04F6837D5"), Data = new("B8C0BD9F-ED24-455C-83E6-D5390C4FE8C4");      // BHID_SFUIObject, BHID_DataObject

    // The interface `iid` of all the items (the caller releases it), or zero: one of them does not exist any more, or Windows has none for this set.
    public static IntPtr Bind(IReadOnlyList<string> paths, Guid handler, Guid iid)
    {
        var pidls = new List<IntPtr>();
        IShellItemArray? items = null;
        try
        {
            foreach (var p in paths)
            {
                if (SHParseDisplayName(p, IntPtr.Zero, out var pidl, 0, out _) != 0) return IntPtr.Zero;
                pidls.Add(pidl);
            }
            if (pidls.Count == 0 || SHCreateShellItemArrayFromIDLists((uint)pidls.Count, pidls.ToArray(), out items) != 0) return IntPtr.Zero;
            return items.BindToHandler(IntPtr.Zero, ref handler, ref iid, out var p0) == 0 ? p0 : IntPtr.Zero;
        }
        finally
        {
            if (items != null) Marshal.ReleaseComObject(items);
            foreach (var p in pidls) Marshal.FreeCoTaskMem(p);
        }
    }

    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid handler, ref Guid riid, out IntPtr ppv);      // the only member used here
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHParseDisplayName(string name, IntPtr bind, out IntPtr pidl, uint attrIn, out uint attrOut);
    [DllImport("shell32.dll")] private static extern int SHCreateShellItemArrayFromIDLists(uint count, IntPtr[] pidls, out IShellItemArray items);
}
