namespace Twin;

// What the plain list beside a view shows (GLOSSARY: Plain list): all files in the chosen order, or only the texts (TextFile.IsMarkdown) or only the pictures and videos, both by their creation (a picture or video by the day it was taken, TakenDate.Order) under the
// name of each month. The folders are always there, first, in the chosen order. With the texts a new one is offered, by an item of the list that is no row: a button below the rows, which do not scroll it away. Pure; PaneList carries it out. Tests: tests/PlainListTests.cs.
internal enum PlainFilter { All, Text, Media }

internal static class PlainList
{
    // The filter under which the list begins, by the item its cursor is on.
    public static PlainFilter For(Entry? e) => e == null || Folder(e) ? PlainFilter.All : e.IsAdd || TextFile.IsMarkdown(e.Name) ? PlainFilter.Text : Media.Is(e) ? PlainFilter.Media : PlainFilter.All;

    // (an item that is being named stays)
    public static bool Shows(Entry e, PlainFilter filter) => filter == PlainFilter.All || Folder(e) || e.IsNew || For(e) == filter;

    public static bool ByCreation(PlainFilter? filter) => filter is PlainFilter.Text or PlainFilter.Media;

    // Files as they were made, the newest at the bottom, under them the offer of a new text; folders: 0 = the chosen order.
    public static int Order(Entry a, Entry b)
    {
        if (Folder(a) != Folder(b)) return Folder(a) ? -1 : 1;
        if (Folder(a)) return 0;
        return a.IsAdd != b.IsAdd ? a.IsAdd ? 1 : -1 : TakenDate.Order(a).CompareTo(TakenDate.Order(b));
    }

    private static bool Folder(Entry e) => e.IsUp || e.IsDir || e.IsDrive;

    // The months of the first `count` items, which are ordered by the day they were made: the item each begins with and its name as seen from `today` ("" = files without a date).
    public static List<(int Item, string Name)> Months(List<Entry> items, int count, DateTime today)
    {
        var months = new List<(int, string)>();
        int month = 0;      // (0 = none: a file without a date)
        for (int i = 0; i < count; i++)
        {
            if (items[i].IsNew || Folder(items[i])) continue;      // (an item being named stays in the section it was put in; nothing parts the folders from what follows)
            var made = TakenDate.Order(items[i]);
            int its = made == default ? 0 : made.Year * 12 + made.Month;
            if (its != month) months.Add((i, its == 0 ? "" : CreatedDate.Month(made, today)));
            month = its;
        }
        return months;
    }
}

// Which row an item is in and the other way round: with months between the items a row is not an item.
internal sealed class RowMap
{
    private readonly int _items, _all;      // (_all: with the offer of a new text, the last item, which has no row)
    private readonly List<int>? _gaps;      // the items that have a row of no item above them
    private readonly List<string> _names = [];      // what each of those rows says ("" = it is empty)

    // today: the files are ordered by creation, each month under its name as seen from that day; null = rows are items.
    public RowMap(List<Entry> items, DateTime? today)
    {
        _all = items.Count; _items = _all > 0 && items[^1].IsAdd ? _all - 1 : _all;
        if (today is not { } day) return;
        var months = PlainList.Months(items, _items, day);
        _gaps = months.ConvertAll(m => m.Item); _names = months.ConvertAll(m => m.Name);
    }

    public int Count => _items + (_gaps?.Count ?? 0);

    // (of the offer: the one past the last, so that the list is at its end with it)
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

    // How many rows over an item's are to be seen with it: its month.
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
        if (row >= Count) return _all + row - Count;      // (never the offer)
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
