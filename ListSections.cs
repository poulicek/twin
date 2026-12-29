namespace Twin;

// Notes shows its list in two sections: folders in the chosen order, and the texts (what Notes opens: TextFile.IsMarkdown) by their creation, then the row that
// offers a new one. The texts of each month have its name above them, the offer an empty row; a list without texts has the offer right under the folders. The rest is put aside (PaneList); search results keep it, as a third section with an empty row above it.
// Which row an item is in and the other way round; without sections rows and items are the same. Pure. Tests: tests/ListSectionsTests.cs.
internal static class ListSections
{
    internal const int Folders = 0, Texts = 1, Rest = 2;
    public static int Of(Entry e) => e.IsUp || e.IsDir || e.IsDrive ? Folders : e.IsAdd || TextFile.IsMarkdown(e.Name) ? Texts : Rest;

    // What the list of Notes does not show (an item that is being named stays).
    public static bool PutAside(Entry e) => Of(e) == Rest && !e.IsNew;

    // A row shown as a text of Notes: its title alone, ordered by creation. notesList: PaneList.NotesList.
    public static bool TextRow(Entry e, bool notesList) => notesList && Of(e) == Texts;

    // When a text was made, for its place in the list (a service may not know: then its last change).
    public static DateTime Made(Entry e) => e.Created == default ? e.Time : e.Created;
}

internal sealed class RowMap
{
    private readonly int _items;
    private readonly List<int>? _gaps;      // the items that have a row of no item above them
    private readonly List<string> _names = new();      // what each of those rows says ("" = it is empty)

    // today: the texts are under their months, named as seen from that day; null = no months.
    public RowMap(List<Entry> items, bool sections, DateTime? today = null)
    {
        _items = items.Count;
        if (!sections) return;
        _gaps = new();
        int last = -1; string month = "";
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].IsNew && !items[i].IsAdd) continue;      // (an item being named stays in the section it was put in)
            int s = ListSections.Of(items[i]);
            if (today is { } day && s == ListSections.Texts)
            {
                string its = items[i].IsAdd || ListSections.Made(items[i]) is var made && made == default ? "" : CreatedDate.Month(made, day);
                if (its != month) { _gaps.Add(i); _names.Add(its); }
                month = its;
            }
            else if (last > ListSections.Folders && s != last) { _gaps.Add(i); _names.Add(""); }      // (nothing parts the folders from what follows)
            last = s;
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
