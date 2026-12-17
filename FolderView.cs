using System.Runtime.InteropServices;

namespace Twin;

// Opens a picture the way File Explorer does: from a (hidden) folder view of Windows in which it is the selected item. Only then does the
// program learn what lies next to it and in which order, so the Photos app browses the folder with the arrow keys. Measured: opened by path,
// as a shell item or with Launcher.LaunchFileAsync + NeighboringFilesQuery, Photos shows the one picture only.
internal static class FolderView
{
    private static readonly HashSet<string> Types = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".gif", ".bmp", ".webp", ".heic", ".heif", ".avif", ".tif", ".tiff" };

    public static bool Wants(string path) => Types.Contains(Path.GetExtension(path));

    // On the UI thread. otherwise: runs when the view does not get to the picture (hidden file, slow drive); false = nothing was started.
    public static bool Open(string path, Action otherwise)
    {
        IntPtr dir = IntPtr.Zero, item = IntPtr.Zero; IExplorerBrowser? browser = null; Form? host = null;
        void Close()
        {
            try { browser?.Destroy(); } catch { }
            if (browser != null) Marshal.ReleaseComObject(browser);
            browser = null; host?.Dispose();
            if (dir != IntPtr.Zero) ILFree(dir);
            if (item != IntPtr.Zero) ILFree(item);
            dir = item = IntPtr.Zero;
        }
        try
        {
            if (Path.GetDirectoryName(path) is not { } folder || SHParseDisplayName(folder, IntPtr.Zero, out dir, 0, out _) != 0 || SHParseDisplayName(path, IntPtr.Zero, out item, 0, out _) != 0) { Close(); return false; }
            host = new Form { ShowInTaskbar = false };      // never shown
            browser = (IExplorerBrowser)Activator.CreateInstance(Type.GetTypeFromCLSID(new("71f96385-ddd6-48d3-a0c1-ae06e8b055fb"))!)!;
            var r = new RECT { Right = 300, Bottom = 300 }; var fs = new FOLDERSETTINGS { Mode = 4 /*details*/ };
            if (browser.Initialize(host.Handle, ref r, ref fs) != 0) { Close(); return false; }
            browser.SetOptions(0x8 | 0x80);      // no history; the folder's view settings in Explorer stay as they are
            if (browser.BrowseToIDList(dir, 0) != 0) { Close(); return false; }
        }
        catch { Close(); return false; }

        // the view fills itself in the background; once the picture is there it is opened, and the view stays a while for the program to ask
        long start = Environment.TickCount64, opened = 0;
        var timer = new System.Windows.Forms.Timer { Interval = 15 };
        timer.Tick += (_, _) =>
        {
            try
            {
                if (opened != 0) { if (Environment.TickCount64 - opened > 20000) { timer.Dispose(); Close(); } return; }
                var iid = typeof(IShellView).GUID;
                if (browser!.GetCurrentView(ref iid, out var view) == 0)
                {
                    ((IShellView)view).SelectItem(ILFindLastID(item), 1 | 4 | 16);      // select it, nothing else, focused
                    if (((IFolderView2)view).GetSelectedItem(-1, out int at) == 0 && at >= 0)
                    {
                        if (((IFolderView2)view).InvokeVerbOnSelection(IntPtr.Zero) == 0) { opened = Environment.TickCount64; timer.Interval = 1000; return; }
                        start = 0;
                    }
                }
            }
            catch { start = 0; }
            if (Environment.TickCount64 - start > 3000) { timer.Dispose(); Close(); otherwise(); }
        };
        timer.Start();
        return true;
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct FOLDERSETTINGS { public uint Mode, Flags; }

    // The methods are in the order of the Windows interfaces; those that are not used only keep the places.
    [ComImport, Guid("dfd3b6b5-c10c-4be9-85f6-a66969f402f6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IExplorerBrowser
    {
        [PreserveSig] int Initialize(IntPtr parent, ref RECT r, ref FOLDERSETTINGS fs);
        [PreserveSig] int Destroy();
        void SetRect(); void SetPropertyBag(); void SetEmptyText(); void SetFolderSettings(); void Advise(); void Unadvise();
        [PreserveSig] int SetOptions(uint options);
        void GetOptions();
        [PreserveSig] int BrowseToIDList(IntPtr pidl, uint flags);
        void BrowseToObject(); void FillFromObject(); void RemoveAll();
        [PreserveSig] int GetCurrentView(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object view);
    }

    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        void GetWindow(); void ContextSensitiveHelp(); void TranslateAccelerator(); void EnableModeless(); void UIActivate(); void Refresh();
        void CreateViewWindow(); void DestroyViewWindow(); void GetCurrentInfo(); void AddPropertySheetPages(); void SaveViewState();
        [PreserveSig] int SelectItem(IntPtr child, uint flags);
    }

    [ComImport, Guid("1af3a467-214f-4298-908e-06b03e0b39f9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView2
    {
        void GetCurrentViewMode(); void SetCurrentViewMode(); void GetFolder(); void Item(); void ItemCount(); void Items(); void GetSelectionMarkedItem();
        void GetFocusedItem(); void GetItemPosition(); void GetSpacing(); void GetDefaultSpacing(); void GetAutoArrange(); void SelectItem(); void SelectAndPositionItems();
        void SetGroupBy(); void GetGroupBy(); void SetViewProperty(); void GetViewProperty(); void SetTileViewProperties(); void SetExtendedTileViewProperties();
        void SetText(); void SetCurrentFolderFlags(); void GetCurrentFolderFlags(); void GetSortColumnCount(); void SetSortColumns(); void GetSortColumns();
        void GetItem(); void GetVisibleItem();
        [PreserveSig] int GetSelectedItem(int start, out int item);
        void GetSelection(); void GetSelectionState();
        [PreserveSig] int InvokeVerbOnSelection(IntPtr verb);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHParseDisplayName(string name, IntPtr bind, out IntPtr pidl, uint attrIn, out uint attrOut);
    [DllImport("shell32.dll")] private static extern IntPtr ILFindLastID(IntPtr pidl);
    [DllImport("shell32.dll")] private static extern void ILFree(IntPtr pidl);
}
