namespace Twin;

// The items a panel shows: their order, the cursor and the marks. An item is known by where it is - its name, for a hit with its folder - never by
// its row or its bare name (results can hold the same name many times). Whatever happens to the list, the cursor and the marks stay on their items.
internal sealed class PaneList
{
    public List<Entry> Items { get; private set; } = new();
    private int _cursor;
    public int Cursor { get => _cursor; set => _cursor = Math.Clamp(value, 0, Math.Max(0, Items.Count - 1)); }
    public Entry? Current => _cursor < Items.Count ? Items[_cursor] : null;

    public string SortKey = "name"; public bool SortDesc;
    public Comparison<Entry>? Best;                                                   // the order of search results sorted "by name": best hits first
    private HashSet<string> _unmarked = new(StringComparer.OrdinalIgnoreCase);        // what was marked before the marks were cleared (Ctrl+W)

    public static string Key(Entry e) => string.IsNullOrEmpty(e.Folder) ? e.Name : e.Folder + "\\" + e.Name;
    public static bool Selectable(Entry e) => !e.IsUp && !e.IsDrive && !e.IsNew;

    public int Find(string key)      // the exact name first: an archive can hold "a" and "A"
    {
        int i = Items.FindIndex(x => Key(x) == key);
        return i >= 0 ? i : Items.FindIndex(x => string.Equals(Key(x), key, StringComparison.OrdinalIgnoreCase));
    }

    public bool Focus(string? key) { if (key == null || Find(key) is not (var i and >= 0)) return false; _cursor = i; return true; }
    public bool Focus(Predicate<Entry> which) { int i = Items.FindIndex(which); if (i < 0) return false; _cursor = i; return true; }

    public void Clear() { Items = new(); _cursor = 0; }

    // Another place: nothing is marked, the cursor is on `focus` or at the top.
    public void Show(List<Entry> items, string? focus) { Items = items; _cursor = 0; Sort(); if (!Focus(focus)) _cursor = 0; }

    // The same place, read again: marks, cursor and calculated folder sizes stay. An item that is gone leaves the cursor on its row.
    public void Renew(List<Entry> items)
    {
        var old = new Dictionary<string, Entry>(StringComparer.Ordinal); foreach (var e in Items) old.TryAdd(Key(e), e);
        foreach (var e in items)
            if (old.TryGetValue(Key(e), out var o)) { e.Sel = o.Sel && Selectable(e); if (e.IsDir && o.IsDir && e.Time == o.Time) e.DirSize = o.DirSize; }
        var at = Current is { } c ? Key(c) : null; int row = _cursor;
        Items = items; _cursor = 0; Sort();
        if (!Focus(at)) Cursor = row;
    }

    // Something changes the list in place; the cursor stays on its item or, when that is gone, on its row.
    public void Keep(Action<List<Entry>> change)
    {
        var at = Current; change(Items);
        int i = at == null ? -1 : Items.IndexOf(at);
        Cursor = i >= 0 ? i : _cursor;
    }

    // ---- marks ----
    public List<Entry> Marked => Items.Where(x => x.Sel).ToList();

    // What a command works on: the marked items, else the one under the cursor.
    public List<Entry> Targets() => Marked is { Count: > 0 } m ? m : Current is { } c && Selectable(c) ? new() { c } : new();

    public void Unmark()
    {
        if (Marked is { Count: > 0 } m) _unmarked = m.Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var e in Items) e.Sel = false;
    }

    public void Remark() { foreach (var e in Items) if (Selectable(e) && _unmarked.Contains(Key(e))) e.Sel = true; }

    // ---- order ----
    public void Sort() => Keep(l => l.Sort(Best != null && SortKey == "name" ? Best : Compare));

    private int Compare(Entry a, Entry b)
    {
        if (a.IsUp != b.IsUp) return a.IsUp ? -1 : 1;
        if (a.IsDir != b.IsDir) return a.IsDir ? -1 : 1;
        int r = 0;
        switch (SortKey)
        {
            case "ext": if (!a.IsDir) r = StringComparer.CurrentCultureIgnoreCase.Compare(a.Ext, b.Ext); break;
            case "size": if (!a.IsDir || a.IsDrive) r = a.Size.CompareTo(b.Size); break;
            case "date": r = a.Time.CompareTo(b.Time); break;
        }
        if (SortDesc) r = -r;
        return r != 0 ? r : ByName(a, b) * (SortDesc && SortKey == "name" ? -1 : 1);
    }

    // names that start with the same text: the shorter one first ("report.txt" before "report copy.txt"), otherwise normal culture order
    private static int ByName(Entry a, Entry b)
    {
        var cmp = StringComparer.CurrentCultureIgnoreCase;
        string x = a.IsDir ? a.Name : a.Stem, y = b.IsDir ? b.Name : b.Stem;
        if (x.Length != y.Length)
        {
            var (s, l) = x.Length < y.Length ? (x, y) : (y, x);
            if (l.StartsWith(s, StringComparison.CurrentCultureIgnoreCase)) return x.Length < y.Length ? -1 : 1;
        }
        int c = cmp.Compare(x, y);
        if (c == 0) c = cmp.Compare(a.Name, b.Name);
        return c != 0 ? c : cmp.Compare(a.Folder, b.Folder);
    }
}
