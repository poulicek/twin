using System.ComponentModel;
using System.Globalization;

namespace Twin;

// The day a picture or video was taken, as the file itself says it (EXIF "date taken", of a video "date encoded"), by Windows' property system: it stands for the file's date of creation
// wherever Twin orders, sorts into folders or shows media by the day they were made. Files on the disk say it when they are read (Entry.TakenKnown; PaneView.Taken does it in the background, one that
// is only online is never fetched for it), an online drive in its listing. Changed together with the date of creation (CreatedDate.Set). Tests: tests/TakenDateTests.cs.
internal static class TakenDate
{
    // When an item was made: taken, else created, else (a service or an archive may not know) its last change.
    public static DateTime Made(Entry e) => e.Taken != default ? e.Taken : e.Created != default ? e.Created : e.Time;

    // Is it certain whether the item has such a date?
    public static bool Settled(Entry e) => e.TakenKnown || !Media.Is(e);

    // Does this name ask for it ("[DT]", "[DT:yyyy]")?
    public static bool In(string mask) => mask.Contains("[DT]", StringComparison.OrdinalIgnoreCase) || mask.Contains("[DT:", StringComparison.OrdinalIgnoreCase);

    // Before a name with [DT] is worked out: what is not known yet is read now.
    public static void Ready(string mask, IEnumerable<Entry> items, Func<Entry, string>? pathOf)
    {
        if (pathOf == null || !In(mask)) return;
        foreach (var e in items) Ready(e, pathOf(e));
    }
    public static void Ready(Entry e, string path) { if (!Settled(e)) (e.Taken, e.TakenKnown) = (Read(path), true); }

    // default = the file says none, or is not on this disk. Blocks: pool thread.
    public static DateTime Read(string path)
    {
        if (!Media.Is(path) || OnlinePath.Is(path)) return default;
        try
        {
            if (File.GetAttributes(path) is var a && (CloudRule.OnlineOnly(a) || CloudRule.SlowStorage(a))) return default;
            using var store = PropertyStore.Open(path, false);
            return store?.Date(Key(path)) is { } t && Sane(t, path) ? t : default;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException or NotSupportedException) { return default; }
    }

    // Into the file itself (the picture stays as it is); the date of its last change is the caller's to put back. Blocks: pool thread.
    public static void Write(string path, DateTime taken)
    {
        using var store = PropertyStore.Open(path, false, write: true, out int hr);
        if (store != null) hr = store.SetDate(Key(path), taken);
        if (hr == 0) return;
        throw new IOException((hr & 0xFFFF0000) == 0x80070000 ? new Win32Exception(hr & 0xFFFF).Message : "Windows cannot change the date taken of this kind of file");
    }

    // The date as an online drive tells it: the clock of the camera, without a zone ("2024:05:06 07:08:09"). default = not one.
    public static DateTime Parse(string exif) => DateTime.TryParseExact(exif, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : default;

    private static bool Video(string path) { var e = new Entry(); e.Rename(Path.GetFileName(path)); return Media.IsVideo(e); }
    private static string Key(string path) => Video(path) ? "System.Media.DateEncoded" : "System.Photo.DateTaken";
    // A video without a date often says the first day of its format's calendar (1904, 1970).
    private static bool Sane(DateTime t, string path) => !Video(path) || t.Year > 1970;

    // ---- the date of creation set to it, for many files -------------------------------------------------------------
    // Files: what is to be changed, and to which date. None: how many say no such date; Same: how many have it already.
    public sealed record Plan(List<(string Path, DateTime Taken)> Files, int None, int Same)
    {
        public string? Nothing => Files.Count > 0 ? null : Same > 0 ? "Already created on the date taken" + (None > 0 ? $" ({None:N0} without one)" : "") : "No date taken in " + (None == 1 ? "this file" : "these files");
        public string Question
        {
            get
            {
                var q = Files.Count == 1 ? $"Set the date of creation of “{Path.GetFileName(Files[0].Path)}” to the date it was taken, {CreatedDate.Day(Files[0].Taken)}?" : $"Set the date of creation of {Files.Count:N0} files to the date each was taken?";
                return None == 0 ? q : q + $"\n\n{(None == 1 ? "1 file has no date taken and stays as it is." : $"{None:N0} files have no date taken and stay as they are.")}";
            }
        }
    }

    // Blocks: pool thread.
    public static Plan Look(IEnumerable<string> paths)
    {
        var files = new List<(string, DateTime)>(); int none = 0, same = 0;
        foreach (var p in paths)
            if (Read(p) is var t && t == default) none++;
            else if (Math.Abs((File.GetCreationTime(p) - t).TotalSeconds) < 1) same++;
            else files.Add((p, t));
        return new(files, none, same);
    }

    // Every file on its own: one that fails does not stop the others. Only the date of creation changes, nothing in the file. Blocks: pool thread.
    public static (List<(string Path, DateTime Taken)> Done, string? Problem) Carry(Plan plan)
    {
        var done = new List<(string, DateTime)>(); string? problem = null;
        foreach (var (path, taken) in plan.Files)
            try { File.SetCreationTime(path, taken); done.Add((path, taken)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { problem ??= Path.GetFileName(path) + ": " + ex.Message; }
        return (done, problem);
    }

    public static string Said(int done, int asked, string? problem) =>
        problem == null ? $"Date of creation set for {(done == 1 ? "1 file" : $"{done:N0} files")}" : $"Date of creation set for {done:N0} of {asked:N0} files · {problem}";
}
