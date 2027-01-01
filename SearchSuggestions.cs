namespace Twin;

// What the address bar offers while nothing is typed in it: the presets "Media files" and "Duplicate files" (in a folder on a disk) and the last searches (typed text, never paths), newest first.
// Pure: the list lives in the settings, the pane shows the rows and asks here what picking, remembering and forgetting mean.
internal static class SearchSuggestions
{
    public const int Kept = 3;
    public const string MediaLabel = "Media files";

    // Label = what the row says, Query = what the box gets; Recent rows can be forgotten.
    public sealed record Row(string Label, string Query, bool Recent);

    // The rows in order: the presets, then the recent searches. duplicates = they can be looked for in this place.
    public static List<Row> For(IEnumerable<string> recent, bool duplicates = false)
    {
        var rows = new List<Row> { new(MediaLabel, Media.Query, false) };
        if (duplicates) rows.Add(new(Duplicates.Label, Duplicates.Query, false));
        foreach (var r in recent.Take(Kept)) rows.Add(new Row(r, r, true));
        return rows;
    }

    // A search worth remembering: some text, not a preset itself (it is always offered).
    public static bool Worth(string text) => text.Trim().Length > 0 && !Same(text.Trim(), Media.Query) && !Same(text.Trim(), Duplicates.Query);

    public static void Record(List<string> l, string text)
    {
        text = text.Trim();
        if (!Worth(text)) return;
        l.RemoveAll(x => Same(x, text));
        l.Insert(0, text);
        if (l.Count > Kept) l.RemoveRange(Kept, l.Count - Kept);
    }

    public static void Forget(List<string> l, string text) => l.RemoveAll(x => Same(x, text));

    private static bool Same(string a, string b) => string.Equals(a, b, Search.Same);
}
