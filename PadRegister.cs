using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Twin;

// Twinpad as a program Windows knows: its icon on the disk, its own button on the taskbar, and, when the user asks for it, an entry in "Open with" and in Windows' default apps for text
// files, with a shortcut in Start. Windows lets only the user choose the default, in its settings. Taken away by the uninstaller (installer/Twin.iss). Tests: tests/PadRegisterTests.cs.
internal static class PadRegister
{
    private const string Name = "Twinpad", ProgId = "Twinpad.Text", Capabilities = @"Software\Twin\Pad\Capabilities", Id = "Twin.Pad";
    private const string FileType = @"Software\Classes\" + ProgId;
    // The files have an icon of their own, a leaf with a folded corner (icons/pad-fold.ico); the pad's is only for the program.
    internal const string FileIcon = "pad-file.ico";
    private static string AppId => TestBuild.Name is { } test ? Id + "." + test : Id;

    // An icon as a file, for the registry, the shortcut and a pinned button (the program itself has Twin's).
    internal static string IconFile(string name = "pad.ico") => IconFile(name, out _);

    private static string IconFile(string name, out bool changed)
    {
        var file = Path.Combine(Path.GetDirectoryName(Settings.DefaultFile)!, name);
        using var from = typeof(PadRegister).Assembly.GetManifestResourceStream(name)!;
        var icon = new byte[from.Length];
        from.ReadExactly(icon);
        if (File.Exists(file) && File.ReadAllBytes(file).AsSpan().SequenceEqual(icon)) { changed = false; return file; }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, icon);
        changed = true;
        return file;
    }

    // Before the first window: a taskbar button apart from Twin's.
    public static void OwnButton() { try { SetCurrentProcessExplicitAppUserModelID(AppId); } catch (Exception) { } }

    // Before the window shows: other programs see only what the window says, not OwnButton, and one that sorts the taskbar's buttons by program would take the pad for a window of Twin.
    // Pinned to the taskbar, the button starts the pad, not Twin.
    public static void OnWindow(IntPtr window)
    {
        try
        {
            var kind = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(window, ref kind, out var store) != 0) return;
            void Set(int id, string value) => Say(store, Key(id), value);
            Set(2, $"\"{Environment.ProcessPath}\" {PadStart.PadArg}");      // RelaunchCommand
            Set(4, Name);                                                   // RelaunchDisplayNameResource
            Set(3, IconFile() + ",0");                                      // RelaunchIconResource
            Set(5, AppId);                                                  // ID
            Marshal.ReleaseComObject(store);
        }
        catch (Exception) { }      // (only the pinning would be less good)
    }

    private static PropertyKey Key(int id) => new() { Set = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = id };      // System.AppUserModel

    internal static void Say(IPropertyStore store, PropertyKey key, string value)
    {
        var v = new PropVariant { Type = 31 /* VT_LPWSTR */, Text = Marshal.StringToCoTaskMemUni(value) };
        try { store.SetValue(ref key, ref v); } finally { Marshal.FreeCoTaskMem(v.Text); }
    }

    // What the window, or the shortcut, says it is; "" = nothing (for tests).
    internal static string IdOf(IntPtr window)
    {
        var kind = typeof(IPropertyStore).GUID;
        Marshal.ThrowExceptionForHR(SHGetPropertyStoreForWindow(window, ref kind, out var store));
        return Read(store);
    }

    internal static string IdOf(string shortcut)
    {
        var kind = typeof(IPropertyStore).GUID;
        Marshal.ThrowExceptionForHR(SHGetPropertyStoreFromParsingName(shortcut, 0, 0, ref kind, out var store));
        return Read(store);
    }

    private static string Read(IPropertyStore store)
    {
        var key = Key(5);
        store.GetValue(ref key, out var v);
        try { return v.Type == 31 ? Marshal.PtrToStringUni(v.Text) ?? "" : ""; } finally { PropVariantClear(ref v); Marshal.ReleaseComObject(store); }
    }

    // The entries under HKEY_CURRENT_USER (`root` for tests).
    internal static void Write(RegistryKey root, string exe, string icon, string fileIcon)
    {
        void Set(string key, string? name, string value) { using var k = root.CreateSubKey(key); k.SetValue(name, value); }
        const string type = FileType;
        Set(type, null, "Text document");
        Set(type + @"\DefaultIcon", null, $"{fileIcon},0");
        Set(type + @"\Application", "ApplicationName", Name);
        Set(type + @"\Application", "ApplicationIcon", $"{icon},0");
        Set(type + @"\shell\open\command", null, $"\"{exe}\" {PadStart.PadArg} \"%1\"");
        Set(Capabilities, "ApplicationName", Name);
        Set(Capabilities, "ApplicationDescription", "Text and Markdown editor");
        Set(Capabilities, "ApplicationIcon", $"{icon},0");
        foreach (var ending in TextFile.Endings)
        {
            Set(Capabilities + @"\FileAssociations", ending, ProgId);
            Set($@"Software\Classes\{ending}\OpenWithProgids", ProgId, "");
        }
        Set(@"Software\RegisteredApplications", Name, Capabilities);
    }

    // An entry made when the files had another icon; true = corrected. Nothing is written where the pad is not registered.
    internal static bool RefreshFileIcon(RegistryKey root, string fileIcon)
    {
        using var k = root.OpenSubKey(FileType + @"\DefaultIcon", true);
        if (k == null || k.GetValue(null) as string == $"{fileIcon},0") return false;
        k.SetValue(null, $"{fileIcon},0");
        return true;
    }

    public static void RefreshFileIcon()
    {
        try
        {
            var file = IconFile(FileIcon, out var changed);      // (another picture under the same name: Windows would go on showing the one it remembers)
            if (RefreshFileIcon(Registry.CurrentUser, file) || changed) TypesChanged();
        }
        catch (Exception) { }      // (only the look of the files)
    }

    private static void TypesChanged() => SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, 0, 0);

    // Not from a test build: its program is gone one day.
    public static bool Offered => TestBuild.Name is null or "";

    public static void MakeEditor()
    {
        string exe = Environment.ProcessPath!, icon = IconFile();
        Write(Registry.CurrentUser, exe, icon, IconFile(FileIcon));
        Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk"), exe, icon);
        TypesChanged();
        Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=" + Uri.EscapeDataString(Name)) { UseShellExecute = true })?.Dispose();
    }

    // With the pad's ID: pinned from Start without it, it would be a second button of Twin.
    internal static void Shortcut(string file, string exe, string icon)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        var link = shell.CreateShortcut(file);
        (link.TargetPath, link.Arguments, link.IconLocation, link.Description) = (exe, PadStart.PadArg, icon + ",0", "Text and Markdown editor");
        link.Save();
        var kind = typeof(IPropertyStore).GUID;
        Marshal.ThrowExceptionForHR(SHGetPropertyStoreFromParsingName(file, 0, 2 /* GPS_READWRITE */, ref kind, out var store));
        try { Say(store, Key(5), AppId); store.Commit(); } finally { Marshal.ReleaseComObject(store); }
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint i, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
        void SetValue(ref PropertyKey key, ref PropVariant value);
        void Commit();
    }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] internal struct PropertyKey { public Guid Set; public int Id; }
    [StructLayout(LayoutKind.Sequential)] internal struct PropVariant { public ushort Type, A, B, C; public IntPtr Text, More; }
    [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid kind, out IPropertyStore store);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHGetPropertyStoreFromParsingName(string path, nint context, int flags, ref Guid kind, out IPropertyStore store);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant v);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SetCurrentProcessExplicitAppUserModelID(string id);
    [DllImport("shell32.dll")] private static extern void SHChangeNotify(int what, uint flags, nint a, nint b);
}
