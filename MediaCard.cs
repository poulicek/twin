namespace Twin;

// Cards and sticks with photos or videos on them: which drive is one, and which drives a message of Windows is about. A camera's folder (DCIM and the like) tells a card, also in a reader
// that reports a fixed disk; without one only a removable drive with pictures in its root or the folders right below counts. The disk Windows runs from, network drives and discs never do.
// It reads folders, so never on the UI thread. Tests: tests/MediaCardTests.cs.
internal static class MediaCard
{
    private static readonly string[] Cameras = { "DCIM", @"PRIVATE\AVCHD", @"PRIVATE\M4ROOT", @"PRIVATE\SONY", "AVCHD", "MP_ROOT" };

    public static bool Is(string root, DriveType type, bool system, Func<bool>? stop = null)
    {
        if (system || type is not (DriveType.Removable or DriveType.Fixed)) return false;
        stop ??= Within(5000);
        foreach (var c in Cameras) if (Any(Path.Combine(root, c), 8, stop)) return true;
        return type == DriveType.Removable && Any(root, 1, stop);
    }

    // Is there a picture or a video, so many folders deep? The first one is enough.
    private static bool Any(string dir, int depth, Func<bool> stop)
    {
        var how = new EnumerationOptions { RecurseSubdirectories = depth > 0, MaxRecursionDepth = depth, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System | FileAttributes.ReparsePoint };
        try { foreach (var f in Directory.EnumerateFiles(dir, "*", how)) { if (Media.Is(f)) return true; if (stop()) return false; } }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return false;
    }

    private static Func<bool> Within(int ms) { var clock = System.Diagnostics.Stopwatch.StartNew(); return () => clock.ElapsedMilliseconds > ms; }

    private static bool Is(DriveInfo d)
    {
        try { return d.IsReady && Is(d.Name, d.DriveType, d.Name.Equals(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // All that are there now; a drive that does not answer is left out.
    public static List<string> Find()
    {
        var drives = DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Removable or DriveType.Fixed).ToList();
        return drives.Zip(Promptly.Ask(drives, Is, late: false, failed: false, wait: 6000)).Where(x => x.Second).Select(x => x.First.Name).ToList();
    }

    // A drive that has just arrived may need a moment until its files can be read.
    public static async Task<bool> Arrived(string root)
    {
        if (new DriveInfo(root).DriveType == DriveType.Network) return false;      // (one that is away would hold up the next question)
        for (int i = 0; i < 20; i++)
        {
            if (await Task.Run(() => { try { return new DriveInfo(root).IsReady; } catch { return false; } })) return await Task.Run(() => Is(new DriveInfo(root)));
            await Task.Delay(500);
        }
        return false;
    }

    // ---- WM_DEVICECHANGE ----
    public const int Changed = 0x219;
    private const int ArrivedEvent = 0x8000, RemovedEvent = 0x8004;

    // The drives that came or went; null = something else has changed.
    public static (bool Came, List<string> Roots)? Read(Message m)
    {
        if (m.Msg != Changed || (int)m.WParam is not (ArrivedEvent or RemovedEvent) || m.LParam == 0) return null;
        int At(int offset) => System.Runtime.InteropServices.Marshal.ReadInt32(m.LParam, offset);      // DEV_BROADCAST_VOLUME: size, type, reserved, units, flags
        if (At(0) < 18 || At(4) != 2 /* DBT_DEVTYP_VOLUME */) return null;      // (its network flag is no help: a drive made by subst has it too; Is knows the kind)
        return ((int)m.WParam == ArrivedEvent, Roots(At(12)));
    }

    // Bit 0 is A:
    public static List<string> Roots(int units) => Enumerable.Range(0, 26).Where(i => (units >> i & 1) != 0).Select(i => (char)('A' + i) + @":\").ToList();
}
