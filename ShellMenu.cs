using System.Runtime.InteropServices;

namespace Twin;

// The real Explorer context menu (IContextMenu) for one or more items of the same folder.
// The owner window must forward WM_INITMENUPOPUP / WM_DRAWITEM / WM_MEASUREITEM / WM_MENUCHAR to Handle()
// so that owner-drawn submenus (Send to, Open with) work.
internal static class ShellMenu
{
    private static IContextMenu2? _cm2;
    private static IContextMenu3? _cm3;
    public static bool Active => _cm2 != null || _cm3 != null;

    public static bool Handle(ref Message m)
    {
        try
        {
            if (_cm3 != null) { _cm3.HandleMenuMsg2((uint)m.Msg, m.WParam, m.LParam, out var r); m.Result = r; return true; }
            if (_cm2 != null) { _cm2.HandleMenuMsg((uint)m.Msg, m.WParam, m.LParam); m.Result = IntPtr.Zero; return true; }
        }
        catch { }
        return false;
    }

    // Returns true when a command was invoked (the caller should refresh the panes).
    public static bool Show(IntPtr hwnd, IReadOnlyList<string> paths, Point screen, bool extended)
    {
        var pidls = new List<IntPtr>();
        var children = new List<IntPtr>();
        IShellFolder? parent = null;
        object? cmObj = null;
        IntPtr menu = IntPtr.Zero;
        try
        {
            foreach (var p in paths)
                if (SHParseDisplayName(p, IntPtr.Zero, out var pidl, 0, out _) == 0) pidls.Add(pidl);
            if (pidls.Count == 0) return false;

            var iidFolder = typeof(IShellFolder).GUID;
            for (int i = 0; i < pidls.Count; i++)
            {
                if (SHBindToParent(pidls[i], ref iidFolder, out var ppv, out var last) != 0) return false;
                if (i == 0) parent = (IShellFolder)Marshal.GetObjectForIUnknown(ppv);
                Marshal.Release(ppv);
                children.Add(last);
            }

            var iidCm = typeof(IContextMenu).GUID;
            if (parent!.GetUIObjectOf(hwnd, (uint)children.Count, children.ToArray(), ref iidCm, IntPtr.Zero, out var pcm) != 0) return false;
            cmObj = Marshal.GetObjectForIUnknown(pcm);
            Marshal.Release(pcm);
            var cm = (IContextMenu)cmObj;

            menu = CreatePopupMenu();
            uint flags = 0x4 /*CMF_EXPLORE*/ | (extended ? 0x100u /*CMF_EXTENDEDVERBS*/ : 0);
            if (cm.QueryContextMenu(menu, 0, 1, 0x7FFF, flags) < 0) return false;
            _cm3 = cmObj as IContextMenu3;
            _cm2 = cmObj as IContextMenu2;

            SetForegroundWindow(hwnd);
            int id = TrackPopupMenuEx(menu, 0x0100 | 0x0002, screen.X, screen.Y, hwnd, IntPtr.Zero);
            PostMessage(hwnd, 0, IntPtr.Zero, IntPtr.Zero);
            _cm2 = null; _cm3 = null;
            if (id <= 0) return false;

            var info = new CMINVOKECOMMANDINFOEX
            {
                cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
                fMask = 0x4000 | 0x20000000,           // CMIC_MASK_UNICODE | CMIC_MASK_PTINVOKE
                hwnd = hwnd,
                lpVerb = (IntPtr)(id - 1),
                lpVerbW = (IntPtr)(id - 1),
                nShow = 1,
                ptInvoke = new POINT { x = screen.X, y = screen.Y },
            };
            return cm.InvokeCommand(ref info) == 0;
        }
        catch { return false; }
        finally
        {
            _cm2 = null; _cm3 = null;
            if (menu != IntPtr.Zero) DestroyMenu(menu);
            if (cmObj != null) Marshal.ReleaseComObject(cmObj);
            if (parent != null) Marshal.ReleaseComObject(parent);
            foreach (var p in pidls) Marshal.FreeCoTaskMem(p);
        }
    }

    // Finds a command in the item's shell menu (top level and one submenu level, e.g. OneDrive > Share) by its text or verb and runs it.
    // Returns true when such a command was found and invoked. `dump` (optional) receives the menu listing for diagnostics.
    public static bool InvokeByName(IntPtr hwnd, IReadOnlyList<string> paths, string[] names, System.Text.StringBuilder? dump = null, bool dryRun = false)
    {
        var pidls = new List<IntPtr>(); var children = new List<IntPtr>();
        IShellFolder? parent = null; object? cmObj = null; IntPtr menu = IntPtr.Zero;
        try
        {
            foreach (var p in paths) if (SHParseDisplayName(p, IntPtr.Zero, out var pidl, 0, out _) == 0) pidls.Add(pidl);
            if (pidls.Count == 0) return false;
            var iidFolder = typeof(IShellFolder).GUID;
            for (int i = 0; i < pidls.Count; i++)
            {
                if (SHBindToParent(pidls[i], ref iidFolder, out var ppv, out var last) != 0) return false;
                if (i == 0) parent = (IShellFolder)Marshal.GetObjectForIUnknown(ppv);
                Marshal.Release(ppv); children.Add(last);
            }
            var iidCm = typeof(IContextMenu).GUID;
            if (parent!.GetUIObjectOf(hwnd, (uint)children.Count, children.ToArray(), ref iidCm, IntPtr.Zero, out var pcm) != 0) return false;
            cmObj = Marshal.GetObjectForIUnknown(pcm); Marshal.Release(pcm);
            var cm = (IContextMenu)cmObj;
            menu = CreatePopupMenu();
            if (cm.QueryContextMenu(menu, 0, 1, 0x7FFF, 0x4) < 0) return false;
            var cm2 = cmObj as IContextMenu2;

            string Verb(int id)
            {
                var buf = Marshal.AllocCoTaskMem(512);
                try { return cm.GetCommandString((UIntPtr)(uint)(id - 1), 4 /*GCS_VERBW*/, IntPtr.Zero, buf, 256) == 0 ? Marshal.PtrToStringUni(buf) ?? "" : ""; }
                catch { return ""; }
                finally { Marshal.FreeCoTaskMem(buf); }
            }
            bool Hit(string text, string verb) => names.Any(n => text.Replace("&", "").StartsWith(n, StringComparison.OrdinalIgnoreCase) || verb.Equals(n, StringComparison.OrdinalIgnoreCase));

            int found = 0;
            void Walk(IntPtr hm, int depth)
            {
                int n = GetMenuItemCount(hm);
                for (int pos = 0; pos < n && found == 0; pos++)
                {
                    var sb = new System.Text.StringBuilder(256); GetMenuStringW(hm, pos, sb, 256, 0x400);
                    var sub = GetSubMenu(hm, pos);
                    uint id = GetMenuItemID(hm, pos);
                    string verb = id != 0xFFFFFFFF && id != 0 ? Verb((int)id) : "";
                    dump?.AppendLine($"{new string(' ', depth * 2)}{pos}: '{sb}' id={(int)id} verb='{verb}'{(sub != IntPtr.Zero ? " [sub]" : "")}");
                    if (sub == IntPtr.Zero && id != 0xFFFFFFFF && id != 0 && Hit(sb.ToString(), verb)) { found = (int)id; return; }
                    if (sub != IntPtr.Zero && depth < 2)
                    {
                        try { cm2?.HandleMenuMsg(0x117 /*WM_INITMENUPOPUP*/, sub, (IntPtr)pos); } catch { }
                        Walk(sub, depth + 1);
                    }
                }
            }
            Walk(menu, 0);
            if (found == 0 || dryRun) return found != 0 && dryRun;
            var info = new CMINVOKECOMMANDINFOEX
            {
                cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(), fMask = 0x4000, hwnd = hwnd,
                lpVerb = (IntPtr)(found - 1), lpVerbW = (IntPtr)(found - 1), nShow = 1,
            };
            return cm.InvokeCommand(ref info) == 0;
        }
        catch (Exception ex) { dump?.AppendLine("ERR " + ex.Message); return false; }
        finally
        {
            if (menu != IntPtr.Zero) DestroyMenu(menu);
            if (cmObj != null) Marshal.ReleaseComObject(cmObj);
            if (parent != null) Marshal.ReleaseComObject(parent);
            foreach (var p in pidls) Marshal.FreeCoTaskMem(p);
        }
    }
    [DllImport("user32.dll")] private static extern int GetMenuItemCount(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetMenuStringW(IntPtr h, int pos, System.Text.StringBuilder s, int max, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetSubMenu(IntPtr h, int pos);
    [DllImport("user32.dll")] private static extern uint GetMenuItemID(IntPtr h, int pos);

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CMINVOKECOMMANDINFOEX
    {
        public int cbSize; public uint fMask; public IntPtr hwnd; public IntPtr lpVerb; public IntPtr lpParameters; public IntPtr lpDirectory;
        public int nShow; public uint dwHotKey; public IntPtr hIcon; public IntPtr lpTitle; public IntPtr lpVerbW;
        public IntPtr lpParametersW; public IntPtr lpDirectoryW; public IntPtr lpTitleW; public POINT ptInvoke;
    }

    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellFolder
    {
        [PreserveSig] int ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string name, out uint eaten, out IntPtr pidl, ref uint attrs);
        [PreserveSig] int EnumObjects(IntPtr hwnd, int flags, out IntPtr enumIdList);
        [PreserveSig] int BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
        [PreserveSig] int CreateViewObject(IntPtr hwnd, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetAttributesOf(uint cidl, IntPtr apidl, ref uint attrs);
        [PreserveSig] int GetUIObjectOf(IntPtr hwnd, uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref Guid riid, IntPtr reserved, out IntPtr ppv);
        [PreserveSig] int GetDisplayNameOf(IntPtr pidl, uint flags, IntPtr name);
        [PreserveSig] int SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string name, uint flags, out IntPtr newPidl);
    }

    [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint index, uint idFirst, uint idLast, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] int GetCommandString(UIntPtr id, uint type, IntPtr reserved, IntPtr name, uint cch);
    }

    [ComImport, Guid("000214F4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu2
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint index, uint idFirst, uint idLast, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] int GetCommandString(UIntPtr id, uint type, IntPtr reserved, IntPtr name, uint cch);
        [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
    }

    [ComImport, Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu3
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint index, uint idFirst, uint idLast, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] int GetCommandString(UIntPtr id, uint type, IntPtr reserved, IntPtr name, uint cch);
        [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
        [PreserveSig] int HandleMenuMsg2(uint msg, IntPtr wParam, IntPtr lParam, out IntPtr result);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHParseDisplayName(string name, IntPtr bind, out IntPtr pidl, uint attrIn, out uint attrOut);
    [DllImport("shell32.dll")] private static extern int SHBindToParent(IntPtr pidl, ref Guid riid, out IntPtr ppv, out IntPtr pidlLast);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr h);
    [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(IntPtr hMenu, uint flags, int x, int y, IntPtr hWnd, IntPtr tpm);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
}
