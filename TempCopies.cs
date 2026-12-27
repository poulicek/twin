using System.Security.Cryptography;
using System.Text;

namespace Twin;

// Local copies of things that are not files on the disk (inside an archive, on OneDrive), all below one temp folder. A copy to open is read-only:
// changes cannot go back to where it came from, so the program asks for another place to save them. CleanUp deletes what nobody needs any more.
internal sealed class TempCopies
{
    public static readonly TempCopies Default = new(Path.Combine(Path.GetTempPath(), "Twin"));

    private static readonly TimeSpan Keep = TimeSpan.FromDays(1);      // a program may still be starting, or have read the file without keeping it open
    private static readonly EnumerationOptions All = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
    private readonly string _root;

    public TempCopies(string root) { _root = root; }

    public bool Holds(string path) => path.StartsWith(_root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    // A copy to open with its program. source = everything that identifies the contents (path, time), so the same file gets the same copy;
    // fill writes it. A copy that is open right now is used as it is, one that somebody changed is left alone.
    public string ToOpen(string source, string name, Action<string> fill)
    {
        name = Path.GetFileName(name);
        if (name.Trim(' ', '.').Length == 0) throw new IOException("Unsafe file name");
        var dir = Path.Combine(_root, "open", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source.ToLowerInvariant())))[..16]);
        var file = Path.Combine(dir, name);
        if (File.Exists(file))
        {
            if (!ReadOnly(new FileInfo(file))) file = Path.Combine(NewFolder("open"), name);
            else if (InUse(file)) return file;
            else Delete(file);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        fill(file);
        File.SetCreationTimeUtc(file, DateTime.UtcNow);      // its age; Windows gives a file that replaces another one the old time
        File.SetAttributes(file, File.GetAttributes(file) | FileAttributes.ReadOnly);
        return file;
    }

    // An empty folder for copies that go somewhere else from here: "clip" (the clipboard), "transfer", "edit" and "new" (online saves and new files).
    public string NewFolder(string use) => Directory.CreateDirectory(Path.Combine(_root, use, Guid.NewGuid().ToString("N"))).FullName;

    // Deletes copies older than a day, except those open in a program, changed by the user, or on the clipboard (asked only when it matters).
    public void CleanUp(Func<IEnumerable<string>> clipboard)
    {
        string[]? clip = null;
        foreach (var use in new[] { "open", "clip", "drag", "transfer", "pdf", "edit", "new", "zip", "online" })      // the last two: up to version 1.6; "drag": up to 1.16
        {
            var area = new DirectoryInfo(Path.Combine(_root, use));
            if (!area.Exists) continue;
            foreach (var dir in area.GetDirectories())
                try
                {
                    var files = dir.GetFiles("*", All);
                    if (DateTime.UtcNow - files.Select(f => f.CreationTimeUtc).Append(dir.CreationTimeUtc).Max() < Keep) continue;
                    if (files.Any(f => InUse(f.FullName)) || !Untouched(use, files.Where(f => !Leftover(f.Name)).ToList())) continue;
                    if (use == "clip" && (clip ??= clipboard().ToArray()).Any(p => p.StartsWith(dir.FullName + "\\", StringComparison.OrdinalIgnoreCase))) continue;
                    foreach (var f in files) Delete(f.FullName);
                    dir.Delete(true);
                }
                catch { }      // next time
        }
    }

    // Only what Twin put there, as it was? Anything else may be the only copy of somebody's work.
    private static bool Untouched(string use, List<FileInfo> files) => use switch
    {
        "open" => files.All(ReadOnly),
        "pdf" => true,                                                                          // the page and the browser's profile (TextPdf)
        "zip" => files.All(f => f.LastWriteTimeUtc < f.CreationTimeUtc),                        // unpacked with the time from the archive
        "online" => files.Count <= 1 && !files.Any(Changed),
        _ => !files.Any(Changed),
    };

    private static bool ReadOnly(FileInfo f) => (f.Attributes & FileAttributes.ReadOnly) != 0;

    private static bool Changed(FileInfo f) => f.LastWriteTimeUtc > f.CreationTimeUtc.AddSeconds(10);

    private static bool Leftover(string name) => name.StartsWith("~$") || name.StartsWith(".~lock.") || name.EndsWith(".part");      // of Office, LibreOffice, an interrupted download

    private static bool InUse(string file)
    {
        try { using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None); return false; } catch { return true; }
    }

    private static void Delete(string file) { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); }
}
