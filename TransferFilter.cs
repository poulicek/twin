namespace Twin;

// F5 / F6 on "..": which files of the folder are meant, told by a filter that reads like the text of a search (SearchQuery) and is offered the same suggestions. Pure: what the field shows
// stands for, the name its files start with, what is said about them. Tests: tests/TransferFilterTests.cs.
internal static class TransferFilter
{
    // Pictures and videos go into a folder for their year, below it one for their month, by the day they were taken.
    public const string MediaName = @"[DT:yyyy]\[DT:yyyy-MM]\[Name].[E]";

    // The field shows "Media files" for the long list of endings behind it.
    public static bool IsMedia(string text) => text.Trim().Equals(SearchSuggestions.MediaLabel, StringComparison.OrdinalIgnoreCase) || text.Trim().Equals(Media.Query, StringComparison.OrdinalIgnoreCase);
    public static string Query(string text) => IsMedia(text) ? Media.Query : text.Trim();
    public static string Shown(SearchSuggestions.Row row) => row.Recent ? row.Query : row.Label;

    // What the name field starts with.
    public static string NameFor(string text) => IsMedia(text) ? MediaName : TransferName.Many;

    // The same rows as under the search box, but for the duplicates, which are no filter.
    public static List<SearchSuggestions.Row> Rows(IEnumerable<string> recent) => SearchSuggestions.For(recent.Where(r => !Duplicates.Is(r)));

    public static string? Problem(string text) =>
        text.Trim().Length == 0 ? "Which files?" : Duplicates.Is(text) ? "Not a filter" : new SearchQuery(@"C:\", Query(text)).CanRun ? null : "Which files?";

    // At the end of the field. files = null while they are looked for, fresh = null where it is not known how many would arrive.
    public static string Note(int? files, int? fresh) => files switch
    {
        null => "Looking…", 0 => "No files", 1 => "1 file" + New(fresh), var n => $"{n:N0} files" + New(fresh),
    };
    private static string New(int? fresh) => fresh is { } n ? $", {n:N0} new" : "";
}
