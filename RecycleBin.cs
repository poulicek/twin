using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Twin;

// Whether deleting really puts things into the Recycle Bin. Windows deletes for good - and with confirmations off it does not even say so - when
// the drive has no bin (network, USB stick), the bin is switched off, the items are larger than the bin, or a path is too long for it.
internal static class RecycleBin
{
    // capacity: bytes the bin of this path's drive can hold, 0 = there is none (tests have their own).
    public static bool Takes(IReadOnlyList<string> paths, Func<string, long>? capacity = null)
    {
        capacity ??= Capacity;
        var left = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in paths)
        {
            var path = p.TrimEnd('\\');
            if (path.Length >= 260) return false;
            var drive = Volume(path);
            if (!left.TryGetValue(drive, out long room)) room = capacity(path);
            if (room <= 0) return false;
            room -= Directory.Exists(path) ? FolderSize.Of(path, enough: room) : File.Exists(path) ? new FileInfo(path).Length : 0;
            if (room < 0) return false;
            left[drive] = room;
        }
        return true;
    }

    private static string Volume(string path)
    {
        var sb = new System.Text.StringBuilder(300);
        return GetVolumePathNameW(path, sb, sb.Capacity) ? sb.ToString() : Path.GetPathRoot(path) ?? "";      // (a drive can also be mounted in a folder)
    }

    private static long Capacity(string path)
    {
        try
        {
            var root = Volume(path);
            if (root.Length == 0 || root.StartsWith(@"\\")) return 0;
            var drive = new DriveInfo(root);
            if (drive.DriveType != DriveType.Fixed) return 0;
            const string explorer = @"Software\Microsoft\Windows\CurrentVersion\";
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
                using (var rule = hive.OpenSubKey(explorer + @"Policies\Explorer")) if (rule?.GetValue("NoRecycleFiles") is int and not 0) return 0;
            var name = new System.Text.StringBuilder(60);
            if (GetVolumeNameForVolumeMountPointW(root, name, name.Capacity) && name.ToString() is var n && n.IndexOf('{') is var from and >= 0 && n.IndexOf('}') is var to && to > from)
                using (var bin = Registry.CurrentUser.OpenSubKey(explorer + @"Explorer\BitBucket\Volume\" + n[from..(to + 1)]))
                {
                    if (bin?.GetValue("NukeOnDelete") is int and not 0) return 0;
                    if (bin?.GetValue("MaxCapacity") is int mb) return (long)(uint)mb << 20;
                }
            return drive.TotalSize / 20;      // never opened on this drive: Windows starts with at least 5 %
        }
        catch { return 0; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool GetVolumePathNameW(string path, System.Text.StringBuilder root, int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool GetVolumeNameForVolumeMountPointW(string root, System.Text.StringBuilder name, int size);
}
