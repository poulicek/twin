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
    private static IntPtr CreateData(IReadOnlyList<string> paths)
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

    // Diagnostics (`--dragtest`): what a target sees in the data object, then a copy-drop of it on a folder's own shell drop target.
    public static string Test(string folder, IReadOnlyList<string> paths)
    {
        var sb = new System.Text.StringBuilder();
        var data = CreateData(paths);
        if (data == IntPtr.Zero) return "no data object";
        IntPtr pidl = IntPtr.Zero;
        try
        {
            var com = (System.Runtime.InteropServices.ComTypes.IDataObject)Marshal.GetObjectForIUnknown(data);
            var d = new DataObject(com);
            sb.AppendLine("formats: " + string.Join(", ", d.GetFormats(false)));
            sb.AppendLine("files: " + string.Join(" | ", d.GetData(DataFormats.FileDrop) as string[] ?? Array.Empty<string>()));
            SHParseDisplayName(folder, IntPtr.Zero, out pidl, 0, out _);
            SHCreateShellItemArrayFromIDLists(1, new[] { pidl }, out var dest);
            var handler = new Guid("3981E225-F559-11D3-8E3A-00C04F6837D5");      // BHID_SFUIObject
            var iid = typeof(IDropTarget).GUID;
            int hr = dest.BindToHandler(IntPtr.Zero, ref handler, ref iid, out var pt);
            sb.AppendLine($"drop target: 0x{hr:X8}");
            if (hr != 0) return sb.ToString();
            var target = (IDropTarget)Marshal.GetObjectForIUnknown(pt);
            uint effect = Copy; hr = target.DragEnter(data, 9 /*MK_LBUTTON | MK_CONTROL*/, 0, ref effect);
            sb.AppendLine($"enter: 0x{hr:X8} effect={effect}");
            effect = Copy; hr = target.Drop(data, 8, 0, ref effect);
            sb.AppendLine($"drop: 0x{hr:X8} effect={effect}");
            for (int i = 0; i < 40; i++) { Application.DoEvents(); Thread.Sleep(50); }      // the shell may copy on another thread
        }
        finally { Marshal.Release(data); if (pidl != IntPtr.Zero) Marshal.FreeCoTaskMem(pidl); }
        return sb.ToString();
    }

    private const int DRAGDROP_S_DROP = 0x00040100;

    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid handler, ref Guid riid, out IntPtr ppv);      // the only member used here
    }

    [ComImport, Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDropTarget
    {
        [PreserveSig] int DragEnter(IntPtr data, uint keys, long pt, ref uint effect);
        [PreserveSig] int DragOver(uint keys, long pt, ref uint effect);
        [PreserveSig] int DragLeave();
        [PreserveSig] int Drop(IntPtr data, uint keys, long pt, ref uint effect);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHParseDisplayName(string name, IntPtr bind, out IntPtr pidl, uint attrIn, out uint attrOut);
    [DllImport("shell32.dll")] private static extern int SHCreateShellItemArrayFromIDLists(uint count, IntPtr[] pidls, out IShellItemArray items);
    [DllImport("shell32.dll")] private static extern int SHDoDragDrop(IntPtr hwnd, IntPtr data, IntPtr source, uint allowed, out uint effect);
}
