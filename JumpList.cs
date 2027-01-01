using System.Runtime.InteropServices;
using System.Text;

namespace Twin;

// Tells Windows the jump list of Twin's taskbar button: the task "New text file", then the favorites (JumpRow). All are tasks: a group of their own would stand above "New text file",
// and Windows refuses it when it is set to show no recent items. On a thread of its own, the newest rows win. Windows keeps the list when Twin is closed.
internal sealed class JumpList
{
    private readonly object _gate = new();
    private List<JumpRow>? _want;
    private bool _running;

    public void Show(List<JumpRow> rows)
    {
        lock (_gate) { _want = rows; if (_running) return; _running = true; }
        var t = new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    private void Work()
    {
        while (true)
        {
            List<JumpRow> rows;
            lock (_gate) { if (_want == null) { _running = false; return; } (rows, _want) = (_want, null); }
            try { Write(rows, Environment.ProcessPath!, PadRegister.IconFile()); }
            catch (Exception) { }      // (the list stays as it was)
        }
    }

    // `id`: another button than this program's (tests).
    internal static void Write(List<JumpRow> rows, string program, string padIcon, string? id = null)
    {
        var list = (ICustomDestinationList)Activator.CreateInstance(Type.GetTypeFromCLSID(new("77F10CF0-3DB5-4966-B520-B7C54FD35ED6"))!)!;
        try
        {
            if (id != null) list.SetAppID(id);
            var kind = typeof(IObjectArray).GUID;
            list.BeginList(out _, ref kind, out _);
            var tasks = New();
            tasks.AddObject(Link(JumpRow.NewText, program, PadStart.PadArg, padIcon + ",0", "Opens an empty Twinpad"));
            foreach (var r in rows)
                try { tasks.AddObject(Link(r.Title, r.File ?? program, r.Arguments, r.Icon, r.Path)); } catch (Exception) { }      // (a path a link cannot hold)
            list.AddUserTasks((IObjectArray)tasks);
            list.CommitList();
        }
        finally { Marshal.FinalReleaseComObject(list); }
    }

    internal static void Delete(string id)
    {
        var list = (ICustomDestinationList)Activator.CreateInstance(Type.GetTypeFromCLSID(new("77F10CF0-3DB5-4966-B520-B7C54FD35ED6"))!)!;
        try { list.DeleteList(id); } finally { Marshal.FinalReleaseComObject(list); }
    }

    private static IObjectCollection New() => (IObjectCollection)Activator.CreateInstance(Type.GetTypeFromCLSID(new("2D3468C1-36A7-43B6-AC24-D3F02FD9607A"))!)!;

    private static object Link(string title, string file, string arguments, string icon, string tip)
    {
        var link = (IShellLink)Activator.CreateInstance(Type.GetTypeFromCLSID(new("00021401-0000-0000-C000-000000000046"))!)!;
        link.SetPath(file);
        link.SetArguments(arguments);
        if (icon.LastIndexOf(',') is var comma and > 0) link.SetIconLocation(icon[..comma], int.Parse(icon[(comma + 1)..]));
        if (tip.Length < 260) link.SetDescription(tip);      // (INFOTIPSIZE and MAX_PATH: a longer one is refused)
        var store = (PadRegister.IPropertyStore)link;
        PadRegister.Say(store, new() { Set = new("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), Id = 2 }, title);      // System.Title: what the row says
        store.Commit();
        return link;
    }

    [ComImport, Guid("6332DEBF-87B5-4670-90C0-5E57B408A49E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICustomDestinationList
    {
        void SetAppID([MarshalAs(UnmanagedType.LPWStr)] string id);
        void BeginList(out uint slots, ref Guid kind, [MarshalAs(UnmanagedType.IUnknown)] out object removed);
        void AppendCategory([MarshalAs(UnmanagedType.LPWStr)] string name, IObjectArray items);
        void AppendKnownCategory(int category);
        void AddUserTasks(IObjectArray items);
        void CommitList();
        void GetRemovedDestinations(ref Guid kind, [MarshalAs(UnmanagedType.IUnknown)] out object removed);
        void DeleteList([MarshalAs(UnmanagedType.LPWStr)] string id);
        void AbortList();
    }

    [ComImport, Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IObjectArray
    {
        void GetCount(out uint count);
        void GetAt(uint i, ref Guid kind, [MarshalAs(UnmanagedType.IUnknown)] out object item);
    }

    [ComImport, Guid("5632B1A4-E38A-400A-928A-D4CD63230295"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IObjectCollection
    {
        void GetCount(out uint count);
        void GetAt(uint i, ref Guid kind, [MarshalAs(UnmanagedType.IUnknown)] out object item);
        void AddObject([MarshalAs(UnmanagedType.IUnknown)] object item);
        // (the rest is not used)
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLink
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, nint data, uint flags);
        void GetIDList(out nint list);
        void SetIDList(nint list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int how);
        void SetShowCmd(int how);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(nint window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
