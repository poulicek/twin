namespace Twin;

// Notes shows its list in two sections: folders in the chosen order, and the texts (what Notes opens: TextFile.IsMarkdown) by their creation, then the row that
// offers a new one, with an empty row between the sections. The rest is put aside (PaneList); search results keep it, as a third section. Which row an item is in and the other way round; without sections rows and items are the same. Pure. Tests: tests/ListSectionsTests.cs.
internal static class ListSections
{
    public static int Of(Entry e) => e.IsUp || e.IsDir || e.IsDrive ? 0 : e.IsAdd || TextFile.IsMarkdown(e.Name) ? 1 : 2;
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
            if (last >= 0 && s != last) _gaps.Add(i);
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
