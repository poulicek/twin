namespace Twin;

// Notes shows its list in two sections: folders in the chosen order, and the texts (what Notes opens: TextFile.IsMarkdown) by their creation, then the row that
// offers a new one. The texts of each month have its name above them, the offer an empty row; a list without texts has the offer right under the folders. The rest is put aside (PaneList). Search results are shown the same way, without the offer.
// Which row an item is in and the other way round; without sections rows and items are the same. Pure. Tests: tests/ListSectionsTests.cs.
internal static class ListSections
{
    internal const int Folders = 0, Texts = 1, Rest = 2;
    public static int Of(Entry e) => e.IsUp || e.IsDir || e.IsDrive ? Folders : e.IsAdd || TextFile.IsMarkdown(e.Name) ? Texts : Rest;

    // What the list of Notes does not show (an item that is being named stays).
    public static bool PutAside(Entry e) => Of(e) == Rest && !e.IsNew;

    // A row shown as a text of Notes: its title alone, ordered by creation. notesList: PaneList.Sections.
    public static bool TextRow(Entry e, bool notesList) => notesList && Of(e) == Texts;

    // When a text was made, for its place in the list (a service may not know: then its last change).
    public static DateTime Made(Entry e) => e.Created == default ? e.Time : e.Created;
}

internal sealed class RowMap
{
    private readonly int _items;
    private readonly List<int>? _gaps;      // the items that have a row of no item above them
    private readonly List<string> _names = new();      // what each of those rows says ("" = it is empty)

    // today: the list is that of Notes, its texts under their months, named as seen from that day; null = another list.
    public RowMap(List<Entry> items, DateTime? today)
    {
        _items = items.Count;
        if (today is not { } day) return;
        _gaps = new();
        string month = "";
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].IsNew && !items[i].IsAdd) continue;      // (an item being named stays in the section it was put in)
            if (ListSections.Of(items[i]) != ListSections.Texts) continue;      // (nothing parts the folders from what follows)
            string its = items[i].IsAdd || ListSections.Made(items[i]) is var made && made == default ? "" : CreatedDate.Month(made, day);
            if (its != month) { _gaps.Add(i); _names.Add(its); }
            month = its;
        }
    }

    public int Count => _items + (_gaps?.Count ?? 0);

    public int RowOf(int item)
    {
        if (_gaps == null) return item;
        int n = _gaps.BinarySearch(item);
        return item + (n >= 0 ? n + 1 : ~n);
    }

    // What a row of no item says.
    public string HeadingAt(int row)
    {
        for (int n = 0; n < (_gaps?.Count ?? 0); n++) if (_gaps![n] + n == row) return _names[n];
        return "";
    }

    // The month whose name is above `top`, the first row on the screen, out of sight: the name takes the place of that row ("" = none is hidden).
    public string PinnedAt(int top)
    {
        if (_gaps == null || ItemAt(top) < 0) return "";
        for (int n = _gaps.Count - 1; n >= 0; n--) if (_gaps[n] + n < top) return _names[n];
        return "";
    }

    // How many rows over an item's are to be seen with it: its month (or the empty row of the offer).
    public int Above(int item) => RowOf(item) is > 0 and var row && (ItemAt(row - 1) < 0 || PinnedAt(row).Length > 0) ? 1 : 0;

    // The item a page (`by` rows) away; at least one further, and maybe past the ends.
    public int Paged(int item, int by)
    {
        int dir = Math.Sign(by), row = Math.Max(0, RowOf(item) + by);
        int to = ItemAt(row) is var at and >= 0 ? at : ItemAt(row + 1) - (dir > 0 ? 1 : 0);      // (on a heading: the item on the near side of it)
        return dir > 0 ? Math.Max(to, item + 1) : Math.Min(to, item - 1);
    }

    // -1 = a month or an empty row between sections; a row past the last one gives an index past the last item.
    public int ItemAt(int row)
    {
        if (_gaps == null) return row;
        int before = 0;
        foreach (var g in _gaps)
        {
            int gapRow = g + before;
            if (row < gapRow) break;
            if (row == gapRow) return -1;
            before++;
        }
        return row - before;
    }
}
