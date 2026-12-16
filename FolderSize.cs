using System.IO.Enumeration;

namespace Twin;

// How much is in a folder, with everything below. Links to other folders are not followed (some lead back to where they are).
internal static class FolderSize
{
    public const long Counting = -2;      // Entry.DirSize while it is being counted (-1 = not known)

    // May stop early once it is over `enough`.
    public static long Of(string folder, CancellationToken stop = default, long enough = long.MaxValue)
    {
        long t = 0;
        try
        {
            var o = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
            foreach (var l in new FileSystemEnumerable<long>(folder, static (ref FileSystemEntry fe) => fe.IsDirectory ? 0 : fe.Length, o) { ShouldRecursePredicate = Enters })
            { stop.ThrowIfCancellationRequested(); if ((t += l) > enough) break; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }      // what could be counted
        return t;
    }

    // Symbolic links and junctions are not entered (AppData has loops); folders of OneDrive carry the same attribute, but are not links.
    public static bool Enters(ref FileSystemEntry fe) => (fe.Attributes & FileAttributes.ReparsePoint) == 0 || IsReal(fe.ToFullPath());
    private static bool IsReal(string path) { try { return new DirectoryInfo(path).LinkTarget == null; } catch { return false; } }
}
