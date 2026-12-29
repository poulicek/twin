namespace Twin;

// The day a file was made, which orders the texts of Notes: how the header of the text view says it, and where another one can be set. It is the file's own date
// (nothing is written into the text): Windows keeps one that can be changed, a service says for itself (IOnlineService.SetsCreated). Tests: tests/CreatedDateTests.cs.
internal static class CreatedDate
{
    public static string Day(DateTime made) => made.ToString("d MMM yyyy");
    public static string Month(DateTime made) => made.ToString("MMMM yyyy");
    public static string Long(DateTime made) => "Created " + Day(made);

    // The day picked from the calendar; the time of day stays, so that texts made on one day keep their order.
    public static DateTime On(DateTime day, DateTime was) => day.Date + was.TimeOfDay;

    public static bool CanSet(string path) => OnlineServices.For(path) is { } service ? service.SetsCreated : ZipPath.Inside(path) == null;

    // The file counts as changed at `now`. Blocks: pool thread.
    public static void Set(string path, DateTime made, DateTime now)
    {
        if (OnlinePath.Is(path)) OnlineServices.Require(path).SetCreated(path, made, now);
        else { File.SetCreationTime(path, made); File.SetLastWriteTime(path, now); }
    }
}
