namespace Twin;

// The day a file was made: how the plain list names its month, how the header of the view says it, and where another one can be set. It is the file's own date
// (nothing is written into the text): Windows keeps one that can be changed, a service says for itself (IOnlineService.SetsCreated). Tests: tests/CreatedDateTests.cs.
internal static class CreatedDate
{
    // The date of creation, or the last change where nobody knows it (a service, an archive).
    public static DateTime Of(Entry e) => e.Created == default ? e.Time : e.Created;

    // When the contents of a file came to be, as far as its dates tell: a copied file keeps the time of its change and gets a new time of creation, other tools do the opposite. (default = not known)
    public static DateTime Oldest(Entry e) => e.Created == default || e.Time != default && e.Time < e.Created ? e.Time : e.Created;

    public static string Day(DateTime made) => made.ToString("d MMM yyyy");

    // The month as a list says it: without the year for this month and the 11 before it, where the name alone is clear.
    public static string Month(DateTime made, DateTime today)
        => made.ToString((today.Year - made.Year) * 12 + today.Month - made.Month is >= 0 and < 12 ? "MMMM" : "MMMM yyyy");

    public static string Long(DateTime made, bool taken = false) => (taken ? "Taken " : "Created ") + Day(made);

    // As it stands in a header with this much room, the longer way if it can; null = there is no room.
    public static (string Text, int Width)? Fit(DateTime made, int room, Func<string, int> wide, bool taken = false)
    {
        foreach (var s in new[] { Long(made, taken), Day(made) }) if (wide(s) is var w && w <= room) return (s, w);
        return null;
    }

    // The tooltip over it. taken: it is the day a picture was taken. more: what can be done about it. fresh: of a new text without a file.
    public static string Tip(DateTime made, bool fresh, string more, bool taken = false) => (fresh ? $"The file will be created with the date {Day(made)}" : $"{(taken ? "Taken" : "Created")} {made:d MMM yyyy, HH:mm}") + (more.Length > 0 ? $" ({more})" : "");
    public const string Click = "click to change the day";

    // The day picked from the calendar; the time of day stays, so that texts made on one day keep their order.
    public static DateTime On(DateTime day, DateTime was) => day.Date + was.TimeOfDay;

    public static bool CanSet(string path) => OnlineServices.For(path) is { } service ? service.SetsCreated : ZipPath.Inside(path) == null;

    // Set once what is being saved there is through.
    public static async Task Change(string path, DateTime made, DateTime changed, bool taken = false)
    {
        await TextSaves.Shared.After(path);
        await Task.Run(() => Set(path, made, changed, taken));
    }

    // `changed`: the date of its last change from here on. taken: the day it was taken is changed instead, in the file itself (TakenDate; only on a disk). Blocks: pool thread.
    public static void Set(string path, DateTime made, DateTime changed, bool taken = false)
    {
        if (taken) { TakenDate.Write(path, made); File.SetLastWriteTime(path, changed); return; }
        if (OnlinePath.Is(path)) OnlineServices.Require(path).SetCreated(path, made, changed);
        else { File.SetCreationTime(path, made); File.SetLastWriteTime(path, changed); }
    }
}
