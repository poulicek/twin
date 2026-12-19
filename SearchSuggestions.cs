namespace Twin;

// What the address bar offers while nothing is typed in it: the preset "Media files" and the last searches (typed text, never paths), newest first.
// Pure: the list lives in the settings, the pane shows the rows and asks here what picking, remembering and forgetting mean.
internal static class SearchSuggestions
{
    public const int Kept = 3;
    public const string MediaLabel = "Media files";

    // Label = what the row says, Query = what the box gets; Recent rows can be forgotten.
    public sealed record Row(string Label, string Query, bool Recent);

    // The rows in order: the preset (only where a wildcard search works: not in OneDrive / Google Drive), then the recent searches.
    public static List<Row> For(IEnumerable<string> recent, bool wildcards)
    {
        var rows = new List<Row>();
        if (wildcards) rows.Add(new Row(MediaLabel, Media.Query, false));
        foreach (var r in recent.Take(Kept)) rows.Add(new Row(r, r, true));
        return rows;
    }

    // A search worth remembering: some text, not the preset itself (it is always offered).
    public static bool Worth(string text) => text.Trim().Length > 0 && !Same(text.Trim(), Media.Query);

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
