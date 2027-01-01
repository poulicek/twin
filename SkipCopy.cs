using System.ComponentModel;
using System.IO.Enumeration;
using System.Runtime.InteropServices;

namespace Twin;

// Folder to folder with "Skip existing" (SkipExisting has the rules): the whole transfer is one piece of work with one progress window and no question, whatever number of folders it
// goes to. Each file arrives under a temporary name and gets its own at the end, so a stopped copy leaves nothing that looks complete. A move takes away only what arrived.
// Blocking, for a pool thread. Tests: tests/SkipCopyTests.cs.
internal static class SkipCopy
{
    // One chosen item and the full path it is meant to get; of a folder everything below it goes along (into a folder of that name that is there already, too).
    public sealed record Item(string From, bool IsDir, string To);

    public sealed class Result
    {
        public bool Cancelled;
        public int Done, Skipped, Renamed, Left;      // files: arrived (Renamed of them under a numbered name), there already, not begun because it ended early
        public List<string> Arrived = new();      // the full paths they got
        public List<(string Name, string Problem)> Failed = new();
    }

    private sealed record Step(string From, string To, long Size);

    public static Result Run(IReadOnlyList<Item> items, bool move, IWorkProgress? progress = null)
    {
        var r = new Result(); var files = new List<Step>(); var folders = new List<(string From, string To)>();
        foreach (var i in items)
        {
            if (progress?.Cancelled == true) { r.Cancelled = true; return r; }
            try
            {
                if (!i.IsDir) { files.Add(new(i.From, i.To, new FileInfo(i.From).Length)); continue; }
                if (FileRoute.IntoItself(i.From, true, i.To)) throw new IOException("a folder cannot go into itself");
                Walk(i.From, i.To, files, folders, r);
            }
            catch (Exception ex) when (Ordinary(ex)) { r.Failed.Add((Path.GetFileName(i.From), ex.Message)); }
        }
        foreach (var (from, to) in folders) try { Directory.CreateDirectory(to); } catch (Exception ex) when (Ordinary(ex)) { r.Failed.Add((Path.GetFileName(from), ex.Message)); }

        long total = files.Sum(f => f.Size), done = 0;
        for (int n = 0; n < files.Count; n++)
        {
            var f = files[n];
            if (progress?.Cancelled == true) { r.Cancelled = true; r.Left = files.Count - n; break; }
            progress?.Report(done, total);
            try { One(f, move, r, progress, done, total); }
            catch (OperationCanceledException) { r.Cancelled = true; r.Left = files.Count - n; break; }
            catch (Exception ex) when (Ordinary(ex))
            {
                r.Failed.Add((Path.GetFileName(f.From), ex.Message));
                // a full disk, a card that was pulled out: the others would only fail one by one
                if ((ex.HResult & 0xFFFF) is 0x70 or 0x27 || !Directory.Exists(Path.GetPathRoot(f.From)) || !Directory.Exists(Path.GetPathRoot(f.To))) { r.Left = files.Count - n - 1; break; }
            }
            done += f.Size;
        }
        // the folders that were emptied, the deepest first; one that still holds something stays
        if (move) foreach (var (from, _) in Enumerable.Reverse(folders)) try { Directory.Delete(from); } catch (Exception ex) when (Ordinary(ex)) { }
        return r;
    }

    private static bool Ordinary(Exception ex) => ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException;

    private static void One(Step f, bool move, Result r, IWorkProgress? progress, long done, long total)
    {
        var dir = Path.GetDirectoryName(f.To)!;
        string In(string name) => Path.Combine(dir, name);
        var fate = SkipExisting.Of(Path.GetFileName(f.To), n => Path.Exists(In(n)), n => SkipExisting.Same(f.From, In(n)));
        if (fate.Skip) { r.Skipped++; return; }
        Directory.CreateDirectory(dir);
        var to = In(fate.Name);
        if (move && string.Equals(Path.GetPathRoot(f.From), Path.GetPathRoot(to), StringComparison.OrdinalIgnoreCase)) File.Move(f.From, to);
        else
        {
            var part = Transfer.Part(to);
            try { Copy(f.From, part, n => progress?.Report(done + n, total), () => progress?.Cancelled == true); File.Move(part, to); }
            catch { try { if (File.Exists(part)) { File.SetAttributes(part, FileAttributes.Normal); File.Delete(part); } } catch (Exception ex) when (Ordinary(ex)) { } throw; }
        }
        r.Done++; r.Arrived.Add(to); if (fate.Renamed) r.Renamed++;
        if (!move || !File.Exists(f.From)) return;
        try { File.SetAttributes(f.From, FileAttributes.Normal); File.Delete(f.From); }      // (a picture protected in the camera is read-only)
        catch (Exception ex) when (Ordinary(ex)) { r.Failed.Add((Path.GetFileName(f.From), "copied, but the original is still there: " + ex.Message)); }
    }

    // Everything below a folder, hidden files too. Links to folders are not followed: said, and a move leaves them where they are.
    private static void Walk(string from, string to, List<Step> files, List<(string, string)> folders, Result r)
    {
        folders.Add((from, to));
        var opt = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false, ReturnSpecialDirectories = false };
        foreach (var (name, dir, enter, size) in new FileSystemEnumerable<(string, bool, bool, long)>(from, static (ref FileSystemEntry e) => (e.FileName.ToString(), e.IsDirectory, e.IsDirectory && FolderSize.Enters(ref e), e.IsDirectory ? 0 : e.Length), opt))
        {
            string a = Path.Combine(from, name), b = Path.Combine(to, name);
            if (!dir) files.Add(new(a, b, size));
            else if (!enter) r.Failed.Add((name, "links to folders are not copied"));
            else try { Walk(a, b, files, folders, r); } catch (Exception ex) when (Ordinary(ex)) { r.Failed.Add((name, ex.Message)); }
        }
    }

    // Windows' own copy (times, attributes and streams go along), which tells how far it is and can be stopped.
    private static void Copy(string from, string to, Action<long> at, Func<bool> stop)
    {
        int cancel = 0;
        CopyProgress tell = (total, done, _, _, _, _, _, _, _) => { at(done); return stop() ? 1u /* PROGRESS_CANCEL */ : 0u; };
        bool ok = CopyFileExW(Long(from), Long(to), tell, 0, ref cancel, 1 /* COPY_FILE_FAIL_IF_EXISTS */);
        int error = ok ? 0 : Marshal.GetLastWin32Error(); GC.KeepAlive(tell);
        if (error == 1235 /* ERROR_REQUEST_ABORTED */) throw new OperationCanceledException();
        if (!ok) throw new IOException(new Win32Exception(error).Message, unchecked((int)0x80070000) | error);
    }

    private static string Long(string path) => path.Length < 240 || path.StartsWith(@"\\?\") ? path : path.StartsWith(@"\\") ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;

    private delegate uint CopyProgress(long total, long done, long streamSize, long streamDone, uint stream, uint reason, IntPtr from, IntPtr to, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CopyFileExW(string from, string to, CopyProgress progress, IntPtr data, ref int cancel, uint flags);
}
