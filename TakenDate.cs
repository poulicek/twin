using System.ComponentModel;
using System.Globalization;

namespace Twin;

// The day a picture or video was taken, as the file itself says it (EXIF "date taken", of a video "date encoded"), by Windows' property system: it stands for the file's date of creation
// wherever Twin orders, sorts into folders or shows media by the day they were made. Files on the disk say it when they are read (Entry.TakenKnown; PaneView.Taken does it in the background, one that
// is only online is never fetched for it), an online drive in its listing. Changed without the date of creation (CreatedDate.Set). Tests: tests/TakenDateTests.cs.
internal static class TakenDate
{
    // When an item was made: taken, else created, else (a service or an archive may not know) its last change.
    public static DateTime Made(Entry e) => e.Taken != default ? e.Taken : e.Created != default ? e.Created : e.Time;

    // The day files are ordered, put under months and named ("[DT]") by. A picture or video that does not say when it was taken goes by the older of its two dates: a transfer often gives it a new date of creation.
    public static DateTime Order(Entry e) => e.Taken == default && Media.Is(e) ? CreatedDate.Oldest(e) : Made(e);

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
}
