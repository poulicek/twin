using System.Runtime.InteropServices;

namespace Twin;

// Dragging files out of the window, the way Explorer does it: the shell creates the data object (all the formats other programs
// expect, also for items of different folders) and runs the drag itself (SHDoDragDrop: standard cursors and drag image).
internal static class ShellDrag
{
    private const uint Copy = 1, Move = 2, Link = 4;

    // Runs the drag until the button is released. Returns true when the target reports that it moved the files.
    public static bool Run(IntPtr hwnd, IReadOnlyList<string> paths)
    {
        var data = CreateData(paths);
        if (data == IntPtr.Zero) return false;
        try { return SHDoDragDrop(hwnd, data, IntPtr.Zero, Copy | Move | Link, out uint effect) == DRAGDROP_S_DROP && effect == Move; }
        finally { Marshal.Release(data); }
    }

    // IDataObject of the items (the caller releases it), or zero when one of them no longer exists.
    public static IntPtr CreateData(IReadOnlyList<string> paths)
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
            var handler = new Guid("B8C0BD9F-ED24-455C-83E6-D5390C4FE8C4");      // BHID_DataObject
            var iid = new Guid("0000010E-0000-0000-C000-000000000046");          // IDataObject
            return items.BindToHandler(IntPtr.Zero, ref handler, ref iid, out var data) == 0 ? data : IntPtr.Zero;
        }
        finally
        {
            if (items != null) Marshal.ReleaseComObject(items);
            foreach (var p in pidls) Marshal.FreeCoTaskMem(p);
        }
    }

    // The shell's own drop target of a folder (the caller releases it), or null.
    public static IDropTarget? FolderTarget(IntPtr hwnd, string folder)
    {
        if (SHParseDisplayName(folder, IntPtr.Zero, out var pidl, 0, out _) != 0) return null;
        try
        {
            var iidFolder = typeof(ShellMenu.IShellFolder).GUID; var iid = typeof(IDropTarget).GUID;
            if (SHBindToParent(pidl, ref iidFolder, out var pf, out var child) != 0) return null;
            var parent = (ShellMenu.IShellFolder)Marshal.GetObjectForIUnknown(pf); Marshal.Release(pf);
            try
            {
                if (parent.GetUIObjectOf(hwnd, 1, new[] { child }, ref iid, IntPtr.Zero, out var pt) != 0) return null;
                try { return (IDropTarget)Marshal.GetUniqueObjectForIUnknown(pt); } finally { Marshal.Release(pt); }
            }
            finally { Marshal.ReleaseComObject(parent); }
        }
        finally { Marshal.FreeCoTaskMem(pidl); }
    }

    // The real files in a data object; none when it holds something else or virtual files.
    public static string[] Files(IntPtr data)
    {
        var com = Marshal.GetUniqueObjectForIUnknown(data);
        try
        {
            var d = new DataObject((System.Runtime.InteropServices.ComTypes.IDataObject)com);
            return d.GetDataPresent(DataFormats.FileDrop, false) && d.GetData(DataFormats.FileDrop, false) is string[] f ? f : Array.Empty<string>();
        }
        catch { return Array.Empty<string>(); }
        finally { Marshal.ReleaseComObject(com); }
    }

    public static IDropTargetHelper? CreateImageHelper()
    {
        try { return Type.GetTypeFromCLSID(new Guid("4657278A-411B-11D2-839A-00C04FD918D0")) is { } t ? Activator.CreateInstance(t) as IDropTargetHelper : null; }
        catch { return null; }      // only the picture under the cursor is missing then
    }

    private const int DRAGDROP_S_DROP = 0x00040100;

    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid handler, ref Guid riid, out IntPtr ppv);      // the only member used here
    }

    [ComImport, Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IDropTarget
    {
        [PreserveSig] int DragEnter(IntPtr data, uint keys, long pt, ref uint effect);
        [PreserveSig] int DragOver(uint keys, long pt, ref uint effect);
        [PreserveSig] int DragLeave();
        [PreserveSig] int Drop(IntPtr data, uint keys, long pt, ref uint effect);
    }

    [ComImport, Guid("4657278B-411B-11D2-839A-00C04FD918D0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IDropTargetHelper
    {
        [PreserveSig] int DragEnter(IntPtr hwnd, IntPtr data, ref Point pt, uint effect);
        [PreserveSig] int DragLeave();
        [PreserveSig] int DragOver(ref Point pt, uint effect);
        [PreserveSig] int Drop(IntPtr data, ref Point pt, uint effect);
        [PreserveSig] int Show(bool show);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHParseDisplayName(string name, IntPtr bind, out IntPtr pidl, uint attrIn, out uint attrOut);
    [DllImport("shell32.dll")] private static extern int SHCreateShellItemArrayFromIDLists(uint count, IntPtr[] pidls, out IShellItemArray items);
    [DllImport("shell32.dll")] private static extern int SHBindToParent(IntPtr pidl, ref Guid riid, out IntPtr ppv, out IntPtr pidlLast);
    [DllImport("shell32.dll")] private static extern int SHDoDragDrop(IntPtr hwnd, IntPtr data, IntPtr source, uint allowed, out uint effect);
}
