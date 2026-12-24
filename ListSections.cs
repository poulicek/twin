namespace Twin;

// Notes shows its list in two sections: folders in the chosen order, and the texts (what Notes opens: TextFile.IsMarkdown) by their creation, then the row that
// offers a new one, right under the folders. The rest is put aside (PaneList); search results keep it, as a third section with an empty row above it.
// Which row an item is in and the other way round; without sections rows and items are the same. Pure. Tests: tests/ListSectionsTests.cs.
internal static class ListSections
{
    internal const int Folders = 0, Texts = 1, Rest = 2;
    public static int Of(Entry e) => e.IsUp || e.IsDir || e.IsDrive ? Folders : e.IsAdd || TextFile.IsMarkdown(e.Name) ? Texts : Rest;

    // What the list of Notes does not show (an item that is being named stays).
    public static bool PutAside(Entry e) => Of(e) == Rest && !e.IsNew;

    // A row shown as a text of Notes: its title alone, ordered by creation. notesList: PaneList.NotesList.
    public static bool TextRow(Entry e, bool notesList) => notesList && Of(e) == Texts;
}

internal sealed class RowMap
{
    private readonly int _items;
    private readonly List<int>? _gaps;      // the items that have an empty row above them

    public RowMap(List<Entry> items, bool sections)
    {
        _items = items.Count;
        if (!sections) return;
        _gaps = new();
        int last = -1;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].IsNew && !items[i].IsAdd) continue;      // (an item being named stays in the section it was put in)
            int s = ListSections.Of(items[i]);
            if (last > ListSections.Folders && s != last) _gaps.Add(i);      // (nothing parts the folders from what follows)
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

    // -1 = an empty row between sections; a row past the last one gives an index past the last item.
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
