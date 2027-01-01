using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Twin;

internal static class Native
{
    // ---- known folders ------------------------------------------------------------------------------------------
    public static readonly Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");
    public static readonly Guid Desktop = new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641");
    public static readonly Guid Documents = new("FDD39AD0-238F-46AF-ADB4-6C85480369C7");
    public static readonly Guid Pictures = new("33E28130-4E1E-4676-835A-98395C3BC3BB");
    public static readonly Guid Music = new("4BD8D571-6D19-48D3-BE97-422220080E43");
    public static readonly Guid Videos = new("18989B1D-99B5-455B-841C-AB7C74E4DDFC");
    public static readonly Guid Profile = new("5E6C858F-0E22-4760-9AFE-EA3317B67173");
    public static readonly Guid Roaming = new("3EB685DB-65F9-4CF6-A03A-E3EF65729F3D");
    public static readonly Guid Local = new("F1B32785-6FBA-4FCF-9D55-7B8E7F157091");

    public static string? Known(Guid id)
    {
        try
        {
            if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var p) != 0) return null;
            try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
        }
        catch { return null; }
    }

    // ---- sizes --------------------------------------------------------------------------------------------------
    public static string FormatSize(long b)
    {
        if (b < 0) return "";
        string[] u = { "B", "KB", "MB", "GB", "TB" };
        double v = b; int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{b} B" : (v < 10 ? $"{v:0.0} {u[i]}" : $"{v:0} {u[i]}");
    }

    // Files named "note." or "note " can exist (made by Linux programs, or on a NAS), but Windows cuts the end off and would work with "note" instead.
    // With this prefix it takes the path as it is; the shell refuses such paths altogether, so nothing happens to the wrong file.
    // Exact gives the path as it has to be used; a prefix that is not needed (any more) goes away.
    private const string Raw = @"\\?\";
    public static string Exact(string path)
    {
        path = Plain(path);
        for (int i = 2; i < path.Length; i++)
            if (path[i] is '.' or ' ' && (i + 1 == path.Length || path[i + 1] == '\\')) return path.StartsWith(@"\\") ? Raw + "UNC" + path[1..] : Raw + path;
        return path;
    }

    public static string Plain(string path) => !path.StartsWith(Raw, StringComparison.Ordinal) ? path : path.StartsWith(Raw + @"UNC\", StringComparison.Ordinal) ? @"\\" + path[(Raw.Length + 4)..] : path[Raw.Length..];
    public static bool Unusable(string path) => Exact(path).StartsWith(Raw);
    public static string WhyUnusable(string path) => $"Windows cannot use the name \"{Plain(path).Split('\\').First(n => n.EndsWith('.') || n.EndsWith(' '))}\" (a dot or space at the end). Rename it, or delete it with Shift+Del";

    // ---- shell operations (one native progress dialog, conflict prompts, Recycle Bin) -----------------------------
    public const int FO_MOVE = 1, FO_COPY = 2, FO_DELETE = 3;

    public static bool FileOp(IntPtr owner, int func, IEnumerable<string> from, string? to, bool recycle = false, bool noConfirm = false)
    {
        var paths = from.ToList();
        if (func != FO_COPY && paths.Find(p => Path.GetPathRoot(p) is { } root && root.TrimEnd('\\') == p.TrimEnd('\\')) is { } drive) throw new IOException($"A whole drive cannot be moved or deleted: {drive}");
        if (paths.Append(to ?? "").FirstOrDefault(Unusable) is { } odd)
        {
            if (func != FO_DELETE || recycle) throw new IOException(WhyUnusable(odd));
            foreach (var p in paths.Where(Unusable).Select(Exact)) { if (!Directory.Exists(p)) File.Delete(p); else Directory.Delete(p, new DirectoryInfo(p).LinkTarget == null); }
            paths.RemoveAll(Unusable);
            if (paths.Count == 0) return true;
        }
        // one that is not there any more would stop Windows from doing anything, without a word
        var gone = paths.Where(p => !Path.Exists(p)).ToList(); paths = paths.Except(gone).ToList();
        bool done = paths.Count == 0 || FileOp(owner, func, paths, to, recycle, noConfirm, recycle && !RecycleBin.Takes(paths));
        return gone.Count > 0 ? throw Missing(gone) : done;
    }
    public static FileNotFoundException Missing(List<string> gone) => new($"No longer there: {Path.GetFileName(gone[0].TrimEnd('\\'))}" + (gone.Count > 1 ? $" and {gone.Count - 1} more" : ""));

    private static bool FileOp(IntPtr owner, int func, List<string> paths, string? to, bool recycle, bool noConfirm, bool forGood)
    {
        if (forGood) noConfirm = false;      // Windows asks before it deletes for good, but only when confirmations are on
        var op = new SHFILEOPSTRUCT
        {
            hwnd = owner,
            wFunc = (uint)func,
            pFrom = string.Join("\0", paths) + "\0",
            pTo = to == null ? null : to + "\0",
            // 0x2000: without it Windows takes "page_files" along with "page.htm" (and the other way round), also when it deletes
            fFlags = (ushort)(0x200 | 0x2000 | (recycle ? 0x40 | 0x4000 /*warn when it cannot be recycled*/ : 0) | (noConfirm ? 0x10 : 0)),
        };
        int r = SHFileOperationW(ref op);
        return r == 0 && op.fAnyOperationsAborted == 0;
    }

    // A progress or question window of the shell is open in this process: it is still copying, moving or deleting.
    public static bool ShellAtWork()
    {
        for (IntPtr h = IntPtr.Zero; (h = FindWindowExW(IntPtr.Zero, h, "OperationStatusWindow", null)) != IntPtr.Zero;)
            if (GetWindowThreadProcessId(h, out uint pid) != 0 && pid == (uint)Environment.ProcessId) return true;
        return false;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

    // SHObjectProperties opens the real Properties sheet for any path (ShellExecuteEx "properties" failed with "Unspecified error" for
    // the profile folder); the old verb call stays as a fallback, with its own error UI suppressed.
    public static void Properties(IntPtr owner, string path)
    {
        try { if (SHObjectProperties(owner, 2, path, null)) return; } catch { }
        var sei = new SHELLEXECUTEINFO
        {
            cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(), fMask = 0x0000000C | 0x400, hwnd = owner,
            lpVerb = "properties", lpFile = path, nShow = 5,
        };
        ShellExecuteExW(ref sei);
    }

    // Several items: one sheet for all of them, as in File Explorer, also for items of different folders. False: one is not there any more.
    public static bool Properties(IntPtr owner, IReadOnlyList<string> paths)
    {
        if (paths.Count == 1) { Properties(owner, paths[0]); return true; }
        var data = ShellDrag.CreateData(paths);
        if (data == IntPtr.Zero) return false;
        try { return SHMultiFileProperties(data, 0) == 0; }
        finally { Marshal.Release(data); }
    }

    [DllImport("shell32.dll")] private static extern int SHMultiFileProperties(IntPtr data, uint flags);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool SHObjectProperties(IntPtr hwnd, uint type, string obj, string? page);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct OPENASINFO { public string File; public string? Class; public uint Flags; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHOpenWithDialog(IntPtr hwnd, ref OPENASINFO info);

    // The "Open with" dialog (list of programs, "always use this app"); the chosen program opens the file.
    public static void OpenWith(IntPtr owner, string path)
    {
        var oi = new OPENASINFO { File = path, Flags = 1 /*ALLOW_REGISTRATION*/ | 4 /*EXEC*/ };
        int hr = SHOpenWithDialog(owner, ref oi);
        if (hr == 0 || hr == unchecked((int)0x800704C7)) return;      // done, or cancelled by the user
        var sei = new SHELLEXECUTEINFO
        {
            cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(), fMask = 0, hwnd = owner,
            lpVerb = "openas", lpFile = path, nShow = 5,
        };
        ShellExecuteExW(ref sei);
    }

    // ---- Windows Share sheet (the Win 11 "Share" command) ----------------------------------------------------------------
    [DllImport("combase.dll")] private static extern int RoGetActivationFactory(IntPtr cls, ref Guid iid, out IntPtr factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string s, int len, out IntPtr h);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr h);

    // Sharing needs two libraries that are inside Twin.exe and normally loaded at the first use. An update puts another file in its place while this
    // window goes on, and they could not be found there any more: so they are loaded at the start (8 ms, under 1 MB).
    public static void LoadForShare() { foreach (var n in new[] { "Microsoft.Windows.SDK.NET", "WinRT.Runtime" }) try { System.Reflection.Assembly.Load(n); } catch { } }

    private static List<string> _sharePaths = new();
    private static Windows.ApplicationModel.DataTransfer.DataTransferManager? _dtm;
    private static IntPtr _dtmWnd;

    // Share: the shell's own Share command (Explorer share sheet, or OneDrive's share for synced files) first, the Windows share sheet as fallback.
    public static bool ShareItems(IntPtr hwnd, IReadOnlyList<string> paths)
    {
        bool cloud = paths.Count > 0 && paths.All(Places.IsCloud);
        if (cloud && ShellMenu.InvokeByName(hwnd, paths, new[] { "Share", "Sd\u00edlet" })) return true;     // OneDrive's own share dialog
        return Share(hwnd, paths) || !cloud && ShellMenu.InvokeByName(hwnd, paths, new[] { "Share", "Sd\u00edlet" });
    }

    public static string LastShareError = "";
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetForWindowFn(IntPtr self, IntPtr hwnd, ref Guid riid, out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ShowUiFn(IntPtr self, IntPtr hwnd);
    public static bool Share(IntPtr hwnd, IEnumerable<string> paths)
    {
        try
        {
            _sharePaths = paths.ToList();
            var iid = new Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8");
            WindowsCreateString("Windows.ApplicationModel.DataTransfer.DataTransferManager", 57, out var hs);
            int hrf = RoGetActivationFactory(hs, ref iid, out var fac); WindowsDeleteString(hs); if (hrf != 0) { LastShareError = "Factory 0x" + hrf.ToString("X"); return false; }
            var vt = Marshal.ReadIntPtr(fac);
            var getFor = Marshal.GetDelegateForFunctionPointer<GetForWindowFn>(Marshal.ReadIntPtr(vt, 3 * IntPtr.Size));
            var showUi = Marshal.GetDelegateForFunctionPointer<ShowUiFn>(Marshal.ReadIntPtr(vt, 4 * IntPtr.Size));
            if (_dtm == null || _dtmWnd != hwnd)
            {
                var dt = new Guid("A5CAEE9B-8708-49D1-8D36-67D25A8DA00C");
                int hr0 = getFor(fac, hwnd, ref dt, out var p);
                if (hr0 != 0) { LastShareError = "GetForWindow 0x" + hr0.ToString("X"); return false; }
                _dtm = Windows.ApplicationModel.DataTransfer.DataTransferManager.FromAbi(p); _dtmWnd = hwnd;
                _dtm.DataRequested += async (_, a) =>
                {
                    var d = a.Request.GetDeferral();
                    try
                    {
                        var items = new List<Windows.Storage.IStorageItem>();
                        foreach (var f in _sharePaths)
                            items.Add(Directory.Exists(f) ? await Windows.Storage.StorageFolder.GetFolderFromPathAsync(f) : await Windows.Storage.StorageFile.GetFileFromPathAsync(f));
                        a.Request.Data.Properties.Title = items.Count == 1 ? items[0].Name : items.Count + " items";
                        a.Request.Data.SetStorageItems(items);
                    }
                    catch (Exception ex) { a.Request.FailWithDisplayText(ex.Message); }
                    finally { d.Complete(); }
                };
            }
            int hr = showUi(fac, hwnd); if (hr != 0) LastShareError = "ShowShareUI 0x" + hr.ToString("X"); return hr == 0;
        }
        catch (Exception ex) { LastShareError = ex.GetType().Name + ": " + ex.Message; return false; }
    }

    // Opening this file would run it.
    public static bool Runs(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant(); if (ext.Length == 0) return false;
        return ext is ".py" or ".pyw" or ".rb" or ".pl" or ".jar" or ".sh" || AssocIsDangerous(ext) || (Environment.GetEnvironmentVariable("PATHEXT") ?? "").ToLowerInvariant().Split(';').Contains(ext);
    }
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] private static extern bool AssocIsDangerous(string ext);

    public static void Terminal(string dir)
    {
        if (dir.Length == 0) return;
        // "C:\" would end in an escaped quote; ";" separates commands there
        var at = (dir.EndsWith('\\') ? dir + "." : dir).Replace(";", @"\;");
        try { Process.Start(new ProcessStartInfo("wt.exe", $"-d \"{at}\"") { UseShellExecute = false }); }
        catch { try { Process.Start(new ProcessStartInfo("cmd.exe") { WorkingDirectory = dir, UseShellExecute = true }); } catch { } }
    }

    // OneDrive: "Always keep on this device" (pinned) / "Free up space" (unpinned), for a folder with everything in it, hidden files too.
    public static Task CloudPin(IEnumerable<string> paths, bool keep)
    {
        const int Pinned = 0x80000, Unpinned = 0x100000;
        var all = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true };
        void Mark(FileSystemInfo i)
        {
            try { i.Attributes = (FileAttributes)((int)i.Attributes & ~(Pinned | Unpinned) | (keep ? Pinned : Unpinned)); } catch { }      // no rights, or in use
            if (i is DirectoryInfo { LinkTarget: null } d) try { foreach (var x in d.EnumerateFileSystemInfos("*", all)) Mark(x); } catch { }
        }
        var list = paths.ToList();
        return Task.Run(() => { foreach (var p in list) Mark(Directory.Exists(p) ? new DirectoryInfo(p) : new FileInfo(p)); });
    }

    // Smart App Control (or a company's policy) refuses a program: Windows says so in its own window only when it may show errors, so it is asked once
    // more with them. Other errors stay in the status bar. (start: true = Windows may show its errors)
    internal static void AskWindowsWhenBlocked(Action<bool> start)
    {
        try { start(false); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode is 4551 or >= 4556 and <= 4559 or >= 4580 and <= 4583) { start(true); }
    }

    // Where a .lnk leads; "" when not to a file or folder. (WScript.Shell would lose characters outside the system's code page.)
    public static string ShortcutTarget(string lnk)
    {
        var link = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"))!)!;
        try
        {
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Load(lnk, 0);
            var target = new System.Text.StringBuilder(1024);
            ((IShellLinkW)link).GetPath(target, target.Capacity, IntPtr.Zero, 0);
            return target.ToString();
        }
        finally { Marshal.ReleaseComObject(link); }
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW { void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder file, int max, IntPtr data, uint flags); }

    public static void Open(string path, string? workDir = null)
    {
        if (OnlinePath.Is(path)) throw new InvalidOperationException("Online items are opened through a temporary copy");
        void Plain()
        {
            var psi = new ProcessStartInfo(path) { UseShellExecute = true };
            if (workDir != null) psi.WorkingDirectory = workDir;
            AskWindowsWhenBlocked(ui => { psi.ErrorDialog = ui; if (ui) psi.ErrorDialogParentHandle = Form.ActiveForm?.Handle ?? IntPtr.Zero; Process.Start(psi)?.Dispose(); });
        }
        if (!FolderView.Wants(path) || !FolderView.Open(path, () => { try { Plain(); } catch { } })) Plain();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd; public uint wFunc; public string pFrom; public string? pTo; public ushort fFlags;
        public int fAnyOperationsAborted; public IntPtr hNameMappings; public string? lpszProgressTitle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHELLEXECUTEINFO
    {
        public int cbSize; public uint fMask; public IntPtr hwnd; public string lpVerb; public string lpFile;
        public string? lpParameters; public string? lpDirectory; public int nShow; public IntPtr hInstApp; public IntPtr lpIDList;
        public string? lpClass; public IntPtr hkeyClass; public uint dwHotKey; public IntPtr hIcon; public IntPtr hProcess;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHFileOperationW(ref SHFILEOPSTRUCT op);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool ShellExecuteExW(ref SHELLEXECUTEINFO info);
    [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
}

// Small system icons by extension (no disk access), per-file icons for exe / lnk / ico loaded in the background.
internal static class ShellIcons
{
    private static readonly Dictionary<string, Bitmap?> Cache = new();
    private static readonly HashSet<string> Pending = new();
    private static SynchronizationContext? _ui;
    public static event Action? Loaded;

    public static Bitmap? Get(Entry e, string fullPath)
    {
        _ui ??= SynchronizationContext.Current;
        string key;
        bool perFile = false;
        if (Commands.IsDevice(e))
        {
            if (!Cache.TryGetValue("device:", out var d)) using (var camera = SystemIcons.GetStockIcon(StockIconId.DeviceCamera, StockIconOptions.SmallIcon)) Cache["device:"] = d = camera.ToBitmap();
            return d;
        }
        if (e.IsDrive) { key = "drive:" + e.Name; perFile = new DriveInfo(e.Name).DriveType != DriveType.Fixed; }      // (a network drive may not answer: not while painting)
        else if (e.IsDir)
        {
            // system folders (Downloads, Music, OneDrive…) and folders customised via desktop.ini (flagged ReadOnly/System) get their own icon
            if (!e.IsUp && (IsSpecial(fullPath) || (e.Attr & (FileAttributes.ReadOnly | FileAttributes.System)) != 0)) { perFile = true; key = "f:" + fullPath; }
            else key = "<dir>";
        }
        else
        {
            var ext = e.Ext.ToLowerInvariant();
            if (ext is "exe" or "lnk" or "ico" or "url" or "scr" && !OnlinePath.Is(fullPath)) { perFile = true; key = "f:" + fullPath; }
            else key = "." + ext;
        }
        if (Cache.TryGetValue(key, out var b)) return b;
        if (perFile)
        {
            string gk = e.IsDir ? "<dir>" : "." + e.Ext.ToLowerInvariant();
            if (!Cache.TryGetValue(gk, out var g)) { g = e.IsDir ? Load("folder", true, true) : Load("file" + gk, false, true); Cache[gk] = g; }
            if (Pending.Add(key))
            {
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    Bitmap? bmp = null;
                    try { bmp = Load(e.IsDrive ? e.Name : fullPath, false, false); } catch { }
                    // a failed per-item load keeps the generic icon (it used to cache "nothing", leaving the row without an icon)
                    _ui?.Post(_ => { Cache[key] = bmp ?? g; Pending.Remove(key); Loaded?.Invoke(); }, null);
                });
            }
            return g;
        }
        Bitmap? bm = e.IsDrive ? Load(e.Name, false, false) : Load(e.IsDir ? "folder" : "file" + key, e.IsDir, true);
        Cache[key] = bm;
        return bm;
    }

    private static HashSet<string>? _special;
    private static bool IsSpecial(string path)
    {
        if (_special == null)
        {
            var h = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var p in Places.Quick()) if (p.Path.Length > 0) h.Add(p.Path.TrimEnd('\\'));
                foreach (var p in Places.Extra()) h.Add(p.Path.TrimEnd('\\'));
                foreach (var p in Places.CloudRoots()) h.Add(p);
                h.Add(Places.Home.TrimEnd('\\'));
            }
            catch { }
            _special = h;
        }
        return _special.Contains(path.TrimEnd('\\'));
    }

    // type name ("Text Document") and small icon of an extension, from the registry (no file needed)
    public static (string Type, Bitmap? Icon) ForExt(string ext)
    {
        var sfi = new SHFILEINFO();
        var r = SHGetFileInfo("file." + ext, 0x80, ref sfi, (uint)Marshal.SizeOf<SHFILEINFO>(), 0x100 | 0x1 | 0x10 | 0x400);
        Bitmap? bmp = null;
        if (r != IntPtr.Zero && sfi.hIcon != IntPtr.Zero)
        {
            try { using var ic = Icon.FromHandle(sfi.hIcon); bmp = ic.ToBitmap(); } finally { DestroyIcon(sfi.hIcon); }
        }
        return (sfi.szTypeName ?? "", bmp);
    }

    public static Bitmap? FolderIcon() => Load("folder", true, true);

    // The first icon loads much of the shell: done ahead on another thread, so the first drawing does not wait for it.
    public static void Warm() { try { Load("folder", true, true)?.Dispose(); } catch { } }

    private static Bitmap? Load(string path, bool dir, bool attrOnly)
    {
        var sfi = new SHFILEINFO();
        uint flags = 0x100 | 0x1;                    // SHGFI_ICON | SHGFI_SMALLICON
        if (attrOnly) flags |= 0x10;                  // SHGFI_USEFILEATTRIBUTES
        var r = SHGetFileInfo(path, dir ? 0x10u : 0x80u, ref sfi, (uint)Marshal.SizeOf<SHFILEINFO>(), flags);
        if (r == IntPtr.Zero || sfi.hIcon == IntPtr.Zero) return null;
        try { using var ic = Icon.FromHandle(sfi.hIcon); return ic.ToBitmap(); }
        finally { DestroyIcon(sfi.hIcon); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon; public int iIcon; public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SHGetFileInfo(string path, uint attr, ref SHFILEINFO sfi, uint size, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);
}
