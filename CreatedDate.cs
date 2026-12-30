namespace Twin;

// The day a file was made, which orders the texts of Notes: how the header of the text view says it, and where another one can be set. It is the file's own date
// (nothing is written into the text): Windows keeps one that can be changed, a service says for itself (IOnlineService.SetsCreated). Tests: tests/CreatedDateTests.cs.
internal static class CreatedDate
{
    public static string Day(DateTime made) => made.ToString("d MMM yyyy");

    // The month as the list of Notes says it: without the year for this month and the 11 before it, where the name alone is clear.
    public static string Month(DateTime made, DateTime today)
        => made.ToString((today.Year - made.Year) * 12 + today.Month - made.Month is >= 0 and < 12 ? "MMMM" : "MMMM yyyy");

    public static string Long(DateTime made) => "Created " + Day(made);

    // As it stands in a header with this much room, the longer way if it can; null = there is no room.
    public static (string Text, int Width)? Fit(DateTime made, int room, Func<string, int> wide)
    {
        foreach (var s in new[] { Long(made), Day(made) }) if (wide(s) is var w && w <= room) return (s, w);
        return null;
    }

    // The tooltip over it. fresh: of a new text without a file. more: what can be done about it.
    public static string Tip(DateTime made, bool fresh, string more) => (fresh ? $"The file will be created with the date {Day(made)}" : $"Created {made:d MMM yyyy, HH:mm}") + (more.Length > 0 ? $" ({more})" : "");
    public const string Click = "click to change the day";

    // The day picked from the calendar; the time of day stays, so that texts made on one day keep their order.
    public static DateTime On(DateTime day, DateTime was) => day.Date + was.TimeOfDay;

    public static bool CanSet(string path) => OnlineServices.For(path) is { } service ? service.SetsCreated : ZipPath.Inside(path) == null;

    // Set once what is being saved there is through.
    public static async Task Change(string path, DateTime made, DateTime now)
    {
        await TextSaves.Shared.After(path);
        await Task.Run(() => Set(path, made, now));
    }

    // The file counts as changed at `now`. Blocks: pool thread.
    public static void Set(string path, DateTime made, DateTime now)
    {
        if (OnlinePath.Is(path)) OnlineServices.Require(path).SetCreated(path, made, now);
        else { File.SetCreationTime(path, made); File.SetLastWriteTime(path, now); }
    }
}
