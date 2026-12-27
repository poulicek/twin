namespace Twin;

internal sealed record Place(string Name, string Path);

// System folders (Downloads & co.), hot paths (Ctrl+1..9) and the "go to" path resolver.
internal static class Places
{
    public static string Home => Native.Known(Native.Profile) ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static string? Ok(string? p) => !string.IsNullOrEmpty(p) && Directory.Exists(p) ? p : null;

    public static string? OneDrive()
    {
        foreach (var v in new[] { "OneDriveCommercial", "OneDrive", "OneDriveConsumer" })
            if (Ok(Environment.GetEnvironmentVariable(v)) is { } p) return p;
        return null;
    }

    // Every OneDrive root (personal + each business account folder "OneDrive - <org>").
    private static List<string>? _cloudRoots;
    public static List<string> CloudRoots()
    {
        if (_cloudRoots != null) return _cloudRoots;
        var l = new List<string>();
        foreach (var v in new[] { "OneDriveCommercial", "OneDrive", "OneDriveConsumer" })
            if (Ok(Environment.GetEnvironmentVariable(v)) is { } p && !l.Contains(p, StringComparer.OrdinalIgnoreCase)) l.Add(p.TrimEnd('\\'));
        try
        {
            foreach (var d in Directory.EnumerateDirectories(Home, "OneDrive*"))
                if (!l.Contains(d, StringComparer.OrdinalIgnoreCase)) l.Add(d.TrimEnd('\\'));
            foreach (var d in l.ToList())
                if (Path.GetFileName(d).StartsWith("OneDrive - ", StringComparison.OrdinalIgnoreCase) && Ok(Path.Combine(Home, Path.GetFileName(d)[11..])) is { } sp && !l.Contains(sp, StringComparer.OrdinalIgnoreCase)) l.Add(sp);
        }
        catch { }
        return _cloudRoots = l;
    }

    public static bool IsCloud(string path)
    {
        foreach (var r in CloudRoots())
            if (path.StartsWith(r, StringComparison.OrdinalIgnoreCase) && (path.Length == r.Length || path[r.Length] == '\\')) return true;
        return false;
    }

    // Folder with the synced SharePoint libraries: "<Home>\<organisation>" (next to "OneDrive - <organisation>"), else a library
    // mount point from the OneDrive registry data. null when nothing is synced.
    private static string? _sharePoint; private static bool _spDone;
    public static string? SharePoint()
    {
        if (_spDone) return _sharePoint;
        _spDone = true;
        try
        {
            foreach (var r in CloudRoots())
            {
                var leaf = Path.GetFileName(r);
                if (leaf.StartsWith("OneDrive - ", StringComparison.OrdinalIgnoreCase) && Ok(Path.Combine(Home, leaf[11..])) is { } org) return _sharePoint = org;
            }
            using var acc = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts");
            if (acc != null)
                foreach (var a in acc.GetSubKeyNames().Where(x => x.StartsWith("Business")))
                {
                    using var ten = acc.OpenSubKey(a + @"\Tenants");
                    if (ten == null) continue;
                    foreach (var t in ten.GetSubKeyNames())
                    {
                        using var k = ten.OpenSubKey(t);
                        foreach (var v in k?.GetValueNames() ?? Array.Empty<string>())
                            if (Ok(v) is { } p && !CloudRoots().Contains(p.TrimEnd('\\'), StringComparer.OrdinalIgnoreCase)) return _sharePoint = Path.GetDirectoryName(p.TrimEnd('\\')) is { } par && Ok(par) is { } pp && !string.Equals(pp, Home, StringComparison.OrdinalIgnoreCase) ? pp : p;
                    }
                }
        }
        catch { }
        return _sharePoint;
    }

    // A synced work folder is named after its organisation ("OneDrive - <org>", "SharePoint - <org>"), so it is not taken for the personal OneDrive that Twin opens online.
    internal static string SyncedName(string? path, string kind)
    {
        var leaf = path == null ? "" : Path.GetFileName(path.TrimEnd('\\'));
        if (leaf.StartsWith("OneDrive - ", StringComparison.OrdinalIgnoreCase)) return kind == "OneDrive" ? leaf : kind + leaf[10..];
        if (kind == "SharePoint" && leaf.Length > 0 && !leaf.Equals("SharePoint", StringComparison.OrdinalIgnoreCase)) return kind + " - " + leaf;
        return kind;
    }

    // The preset folders, in Ctrl+1..9 order.
    public static List<Place> Quick()
    {
        var l = new List<Place>();
        void Add(string n, string? p) { if (Ok(p) is { } d) l.Add(new Place(n, d)); }
        Add("User", Home);
        Add("Desktop", Native.Known(Native.Desktop));
        Add("Documents", Native.Known(Native.Documents));
        Add("Downloads", Native.Known(Native.Downloads));
        Add("Pictures", Native.Known(Native.Pictures));
        Add("Music", Native.Known(Native.Music));
        Add("Videos", Native.Known(Native.Videos));
        Add(SyncedName(OneDrive(), "OneDrive"), OneDrive());
        if (SharePoint() is { } sp) Add(SyncedName(sp, "SharePoint"), sp); else Add("Temp", Path.GetTempPath().TrimEnd('\\'));
        return l;
    }

    public static List<Place> Extra()
    {
        var l = new List<Place>();
        void Add(string n, string? p) { if (Ok(p) is { } d) l.Add(new Place(n, d)); }
        Add("AppData (Roaming)", Native.Known(Native.Roaming));
        Add("AppData (Local)", Native.Known(Native.Local));
        Add("Startup", Environment.GetFolderPath(Environment.SpecialFolder.Startup));
        Add("Program Files", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        Add("Windows", Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        return l;
    }

    public static string NameOf(string path)
    {
        if (OnlinePath.Is(path)) return OnlineServices.Of(path).DisplayName(path);
        var q = Quick().FirstOrDefault(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
        if (q != null) return q.Name;
        var leaf = Path.GetFileName(path.TrimEnd('\\'));
        return leaf.Length > 0 ? leaf : path;
    }

    private static readonly Dictionary<string, Func<string?>> Shell = new(StringComparer.OrdinalIgnoreCase)
    {
        ["downloads"] = () => Native.Known(Native.Downloads),
        ["desktop"] = () => Native.Known(Native.Desktop),
        ["documents"] = () => Native.Known(Native.Documents),
        ["personal"] = () => Native.Known(Native.Documents),
        ["my pictures"] = () => Native.Known(Native.Pictures),
        ["pictures"] = () => Native.Known(Native.Pictures),
        ["my music"] = () => Native.Known(Native.Music),
        ["music"] = () => Native.Known(Native.Music),
        ["my video"] = () => Native.Known(Native.Videos),
        ["videos"] = () => Native.Known(Native.Videos),
        ["profile"] = () => Home,
        ["home"] = () => Home,
        ["appdata"] = () => Native.Known(Native.Roaming),
        ["local appdata"] = () => Native.Known(Native.Local),
        ["startup"] = () => Environment.GetFolderPath(Environment.SpecialFolder.Startup),
        ["onedrive"] = () => OneDrive(),
        ["temp"] = () => Path.GetTempPath().TrimEnd('\\'),
    };

    public static string Normalize(string p)
    {
        if (p.Length == 0) return "";
        var full = Path.GetFullPath(p);
        var root = Path.GetPathRoot(full) ?? "";
        return full.Length > root.Length ? full.TrimEnd('\\') : full;
    }

    // Typed path -> (directory, file to put the cursor on). Understands ~, %ENV%, shell:downloads, bare names
    // like "downloads", relative paths, files (opens the containing folder) and "" / "this pc".
    public static (string Dir, string? Focus)? Resolve(string input, string cwd)
    {
        var s = input.Trim().Trim('"');
        // the bare word gives way to a folder or file of that name where one stands
        if (FavoritesFolder.Is(s) || FavoritesFolder.Typed(s) && !(cwd.Length > 0 && !OnlinePath.Is(cwd) && Path.Exists(Path.Combine(cwd, s)))) return (FavoritesFolder.Root, null);
        if (FavoritesFolder.Is(cwd)) cwd = "";
        if (OnlinePath.Parse(s) is { } op) return OnlineServices.Of(op).KnownMount(op) ? (op, null) : null;      // onedrive:\Mount\folder (the link form is handled by the panel)
        if (s.Length == 0 || s.Equals("this pc", StringComparison.OrdinalIgnoreCase) || s.Equals("computer", StringComparison.OrdinalIgnoreCase)) return ("", null);
        if (s.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            var name = s[6..].Trim();
            return Shell.TryGetValue(name, out var f) && Ok(f()) is { } d ? (d, null) : null;
        }
        if (s == "~" || s.StartsWith("~\\") || s.StartsWith("~/")) s = Path.Combine(Home, s.Length > 2 ? s[2..] : "");
        s = Environment.ExpandEnvironmentVariables(s);
        try
        {
            string full;
            if (s == "\\" || s == "/") full = Path.GetPathRoot(cwd.Length > 0 ? cwd : Home) ?? "";
            else full = Path.IsPathRooted(s) ? s : (cwd.Length > 0 ? Path.Combine(cwd, s) : s);
            if (full.Length == 2 && full[1] == ':') full += "\\";
            full = Path.GetFullPath(full);
            if (DriveUnlock.RootOf(full) == full && Environment.GetLogicalDrives().Contains(full, StringComparer.OrdinalIgnoreCase)) return (full, null);      // a drive is opened even when it cannot be read: that says what is wrong (locked, no disc)
            // what is inside a .zip is a folder or a file when the archive holds it; a drive that does not answer: a full path is opened as a folder (that says what is wrong), anything else is not a path
            var kind = Promptly.Ask(new[] { full }, f => Directory.Exists(f) ? 'd' : ZipPath.Split(f) is { Inner.Length: > 0 } z ? ZipOps.Kind(z.Zip, z.Inner) : File.Exists(f) ? 'f' : '-', late: Path.IsPathRooted(s) ? 'd' : '-', failed: '-', wait: 1500)[0];
            if (kind == 'd') return (Normalize(full), null);
            if (kind == 'f') return (Normalize(Path.GetDirectoryName(full)!), Path.GetFileName(full));
        }
        catch { }
        if (Shell.TryGetValue(s, out var g) && Ok(g()) is { } dd) return (dd, null);
        return null;
    }
}
