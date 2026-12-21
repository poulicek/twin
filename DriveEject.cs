namespace Twin;

// Eject of a removable drive: Windows' own "Eject" command of the drive's shell menu (the same one Explorer runs), so it also works for external disks that report as fixed.
internal static class DriveEject
{
    private static readonly string[] Names = { "eject", "Eject", "Vysunout" };

    // Whether the drive's shell menu offers Eject (asked only when a drive menu is opened).
    public static bool Can(string root) { try { return ShellMenu.InvokeByName(IntPtr.Zero, new[] { root }, Names, null, true); } catch { return false; } }

    public static bool Run(IntPtr hwnd, string root) { try { return ShellMenu.InvokeByName(hwnd, new[] { root }, Names); } catch { return false; } }

    // Whether a place is on the drive (so the panel has to leave it before the drive can go).
    public static bool On(string root, string path) => path.Length > 0 && path.StartsWith(root, StringComparison.OrdinalIgnoreCase);
}
