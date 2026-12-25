using System.Diagnostics;

namespace Twin;

// A drive locked by BitLocker: asked when a place on it could not be opened, and unlocked by Windows' own dialog (the password never passes through Twin).
internal static class DriveUnlock
{
    private const int LockedState = 6;      // System.Volume.BitLockerProtection: what Windows' own "Unlock Drive..." verb applies to

    // The drive a path is on ("D:\"); null when it is no path with a drive letter.
    public static string? RootOf(string path) => path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\' ? path[..3] : null;

    // Looks at the drive (pool thread).
    public static bool Locked(string root) => ShellProps.Number(root, "System.Volume.BitLockerProtection") == LockedState;

    // Returns when the dialog is closed, however it ended.
    public static async Task Run(string root)
    {
        using var p = Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "bdeunlock.exe"), root) { UseShellExecute = true });
        if (p != null) await p.WaitForExitAsync();
    }
}
