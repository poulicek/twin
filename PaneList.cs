using System.Text.RegularExpressions;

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
    private PlainFilter? _filter;                                                     // the plain list beside a view: what it shows, also while the tiles are on; null = another list
    public PlainFilter? Filter { get => _filter; set { if (value == _filter) return; _filter = value; Sort(); } }
    public bool Adds;                                                                 // a text can be made in this place: one is offered below the texts (not below search results)
    private bool _pictures;                                                           // tiles: only pictures and videos (and duplicates of every kind)
    public bool Pictures { get => _pictures; set { if (value == _pictures) return; _pictures = value; Sort(); } }
    private readonly List<Entry> _aside = new();                                      // what the tiles or the filter of the plain list do not show
    private readonly Entry _add = new() { IsAdd = true, IsNew = true, Name = "<new>", Stem = TextTitle.Of(TextTitle.New) };      // (no file can have this name)
    public IEnumerable<Entry> All => Items.Where(x => !x.IsAdd).Concat(_aside);             // everything that is in the place, shown or not
    private (RowMap Map, List<Entry> Of, int Count, DateTime Day)? _rows;             // (asked many times while the list is drawn)
    public RowMap Rows
    {
        get
        {
            var day = DateTime.Today;
            if (_rows is not { } r || r.Of != Items || r.Count != Items.Count || r.Day != day) _rows = r = (new(Items, PlainList.ByCreation(_filter) ? day : null), Items, Items.Count, day);
            return r.Map;
        }
    }
    public bool ByTaken { get; private set; }                                         // the tiles in the order "date": by the day taken, under their months (not duplicates, whose groups stay together)
    private (List<(int Item, string Name)> Months, List<Entry> Of, int Count, DateTime Day)? _months;
    public List<(int Item, string Name)>? Months      // null = the order has none
    {
        get
        {
            if (!ByTaken) return null;
            var day = DateTime.Today;
            if (_months is not { } m || m.Of != Items || m.Count != Items.Count || m.Day != day) _months = m = (PlainList.Months(Items, Items.Count, day), Items, Items.Count, day);
            return m.Months;
        }
    }
    public bool Offers => Items.Count > 0 && Items[^1].IsAdd;
    private HashSet<string> _unmarked = new(StringComparer.OrdinalIgnoreCase);        // what was marked before the marks were cleared (Ctrl+W)

    public static string Key(Entry e) => string.IsNullOrEmpty(e.Folder) ? e.Name : e.Folder + "\\" + e.Name;
    public static bool Selectable(Entry e) => !e.IsUp && !e.IsDrive && !e.IsNew;      // (the offered new text is IsNew, too)

    public int Find(string key)      // the exact name first: an archive can hold "a" and "A"
    {
        int i = Items.FindIndex(x => Key(x) == key);
        return i >= 0 ? i : Items.FindIndex(x => string.Equals(Key(x), key, StringComparison.OrdinalIgnoreCase));
    }

    public bool Focus(string? key) { if (key == null || Find(key) is not (var i and >= 0)) return false; _cursor = i; return true; }
    public bool Focus(Predicate<Entry> which) { int i = Items.FindIndex(which); if (i < 0) return false; _cursor = i; return true; }

    // The cursor goes to an item that the filter may hide: it then gives way to one that shows it.
    public bool Reveal(string? key)
    {
        if (Focus(key)) return true;
        if (key == null || _filter == null || _aside.Find(x => string.Equals(Key(x), key, StringComparison.OrdinalIgnoreCase)) is not { } e) return false;
        Filter = PlainList.For(e);
        return Focus(key);
    }

    public event Action? Changed;                                                     // other items than before, in another order, or one has another name

    public void Clear() { Items = new(); _aside.Clear(); _cursor = 0; Changed?.Invoke(); }

    // Another place: nothing is marked, the cursor is on `focus` or at the top.
    public void Show(List<Entry> items, string? focus) { Items = items; _aside.Clear(); _cursor = 0; Order(); if (!Focus(focus)) _cursor = 0; Changed?.Invoke(); }

    // The same place, read again: marks, cursor and calculated folder sizes stay. An item that is gone leaves the cursor on its row.
    public void Renew(List<Entry> items)
    {
        var old = new Dictionary<string, Entry>(StringComparer.Ordinal); foreach (var e in Items.Concat(_aside)) old.TryAdd(Key(e), e);
        foreach (var e in items)
            if (old.TryGetValue(Key(e), out var o)) { e.Sel = o.Sel && Selectable(e); if (e.IsDir && o.IsDir && e.Time == o.Time) e.DirSize = o.DirSize; if (o.TakenKnown && !e.TakenKnown && (e.Time, e.Size, e.Attr) == (o.Time, o.Size, o.Attr)) (e.Taken, e.TakenKnown) = (o.Taken, true); }
        var at = Current is { } c ? Key(c) : null; int row = _cursor;
        Items = items; _aside.Clear(); _cursor = 0; Order();
        if (!Focus(at)) Cursor = row;
        Changed?.Invoke();
    }

    // Something changes the list in place; the cursor stays on its item or, when that is gone, on its row.
    public void Keep(Action<List<Entry>> change)
    {
        int had = Items.Count;
        InPlace(change);
        if (Items.Count != had) Changed?.Invoke();
    }

    // More hits of a search have come. Where not everything is shown they are sorted in at once (which puts aside what it does not show), and a cursor nobody has moved stays at the top.
    public void Arrive(Action<List<Entry>> take)
    {
        int had = Items.Count; bool top = _cursor == 0;
        Keep(take);
        if (_filter == null && !_pictures || Items.Count == had) return;
        Sort();
        if (top) _cursor = 0;
    }

    // Where the cursor of a finished search goes: to the best hit, whatever the order of the plain list.
    public void FocusBest()
    {
        _cursor = 0;
        if (PlainList.ByCreation(_filter) && Best is { } best && Items.Where(x => x.IsItem && !x.IsDir).Order(Comparer<Entry>.Create(best)).FirstOrDefault() is { } e) _cursor = Items.IndexOf(e);
    }

    // Items go, also ones that are not shown.
    public void Remove(Entry e) => Drop(l => l.Remove(e));
    public void Drop(Action<List<Entry>> remove) { remove(_aside); Keep(remove); }

    private void InPlace(Action<List<Entry>> change)
    {
        var at = Current; change(Items); _rows = null; _months = null;
        int i = at == null ? -1 : Items.IndexOf(at);
        Cursor = i >= 0 ? i : _cursor;
    }

    // An item has a new name on the disk: it stays where it is, with its mark; hits inside a renamed folder are in the folder of the new name.
    public void Rename(Entry e, string name)
    {
        string old = Key(e);
        e.Rename(name);
        if (e.IsDir && !string.IsNullOrEmpty(e.Folder))
            foreach (var x in All)
                if (x.Folder is { } f && (f.Equals(old, StringComparison.OrdinalIgnoreCase) || f.StartsWith(old + "\\", StringComparison.OrdinalIgnoreCase))) x.Folder = Key(e) + f[old.Length..];
        Changed?.Invoke();
    }

    // The names in this place, shown or not, as they are now.
    public HashSet<string> Names(Entry? but = null) => All.Where(x => !x.IsUp && x != but).Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    // ---- marks ----
    public List<Entry> Marked => Items.Where(x => x.Sel).ToList();

    // What a command works on: the marked items, else the one under the cursor.
    public List<Entry> Targets() => Marked is { Count: > 0 } m ? m : Current is { } c && Selectable(c) ? new() { c } : new();

    // What Properties shows: the targets; a drive cannot be marked, but under the cursor it has properties too.
    public List<Entry> Inspected() => Targets() is { Count: > 0 } t ? t : Current is { IsItem: true } c ? new() { c } : new();

    public void Unmark()
    {
        if (Marked is { Count: > 0 } m) _unmarked = m.Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var e in Items) e.Sel = false;
    }

    public void Remark() { foreach (var e in Items) if (Selectable(e) && _unmarked.Contains(Key(e))) e.Sel = true; }

    // The files are marked as they are in another list of the same place.
    public void TakeMarks(PaneList from)
    {
        var marked = from.Marked.Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var e in Items) if (Selectable(e) && !e.IsDir) e.Sel = marked.Contains(Key(e));
    }

    public void MarkAll(bool on) { foreach (var e in Items) if (Selectable(e)) e.Sel = on; }
    public void Invert() { foreach (var e in Items) if (Selectable(e)) e.Sel = !e.Sel; }

    // The extra copies among duplicates are marked, nothing else; a group of which nothing would be left stays as it is, unmarked.
    public void MarkExtra(ICollection<Entry> extra)
    {
        var stays = All.Where(e => !extra.Contains(e)).Select(e => e.Group).ToHashSet();
        foreach (var e in Items) e.Sel = Selectable(e) && extra.Contains(e) && stays.Contains(e.Group);
    }

    public void InvertFiles() { foreach (var e in Items) if (Selectable(e) && !e.IsDir) e.Sel = !e.Sel; }

    // A rubber band: marked is what it covers now and what was marked before it began (with Ctrl), by key.
    public void MarkBand(ICollection<string> kept, Func<int, bool> covered)
    {
        for (int i = 0; i < Items.Count; i++) Items[i].Sel = Selectable(Items[i]) && (kept.Contains(Key(Items[i])) || covered(i));
    }

    // Files only: each is marked when it matches, unmarked otherwise (the folder comparison).
    public void MarkFiles(Func<Entry, bool> which) { foreach (var e in Items) if (Selectable(e) && !e.IsDir) e.Sel = which(e); }

    // Files whose name matches a mask (MaskRegex): marked or unmarked; the others stay as they are.
    public void MarkMatching(Regex rx, bool on) { foreach (var e in Items) if (Selectable(e) && !e.IsDir && rx.IsMatch(e.Name)) e.Sel = on; }

    // Files with the same ending as the one under the cursor (or the same name without it).
    public void MarkSame(bool on, bool nameOnly)
    {
        if (Current is not { } c || !Selectable(c) || c.IsDir) return;
        foreach (var e in Items)
            if (Selectable(e) && !e.IsDir && (nameOnly ? string.Equals(e.Stem, c.Stem, StringComparison.OrdinalIgnoreCase) : string.Equals(e.Ext, c.Ext, StringComparison.OrdinalIgnoreCase)))
                e.Sel = on;
    }

    // Shift+arrows / Home / End / PgUp / PgDn: the items passed over are marked (or unmarked, when the cursor item is marked); the cursor goes to the target.
    // inclusive = false: the target itself is not marked (one step at a time marks the item that is left).
    public void ShiftMark(int target, bool inclusive)
    {
        if (Items.Count == 0) return;
        int a = _cursor; target = Math.Clamp(target, 0, Items.Count - 1);
        bool on = !Items[a].Sel;
        for (int i = Math.Min(a, target); i <= Math.Max(a, target); i++)
        {
            if (!inclusive && i == target && target != a) continue;
            if (Selectable(Items[i])) Items[i].Sel = on;
        }
        _cursor = target;
    }

    // A plain left click on item idx (list row or tile). Ctrl (or the tile's check badge) toggles its mark; Shift marks the range from the cursor
    // to it; a plain single click on a selectable item is a drag candidate (in an archive too).
    // The cursor always goes to the item.
    public enum Clicked { Nothing, Marked, Drag }
    public Clicked Click(int idx, bool ctrl, bool shift, bool badge, int clicks)
    {
        if (idx < 0 || idx >= Items.Count) return Clicked.Nothing;
        var it = Items[idx];
        if (badge || ctrl) { if (Selectable(it)) it.Sel = !it.Sel; _cursor = idx; return Clicked.Marked; }
        if (shift)
        {
            for (int i = Math.Min(_cursor, idx); i <= Math.Max(_cursor, idx); i++) if (Selectable(Items[i])) Items[i].Sel = true;
            _cursor = idx; return Clicked.Marked;
        }
        _cursor = idx;
        return clicks == 1 && Selectable(it) ? Clicked.Drag : Clicked.Nothing;
    }

    // The next marked item in that direction (end: the last / first one); -1 = none.
    public int NextMarked(int dir, bool end)
    {
        if (end) return dir > 0 ? Items.FindLastIndex(x => x.Sel) : Items.FindIndex(x => x.Sel);
        for (int i = _cursor + dir; i >= 0 && i < Items.Count; i += dir) if (Items[i].Sel) return i;
        return -1;
    }

    // Size, files and folders of the list or of the marked items (a folder counts with its size when it is known).
    public (long Size, int Files, int Dirs) Summary(bool markedOnly)
    {
        long size = 0; int files = 0, dirs = 0;
        foreach (var e in Items)
        {
            if (!e.IsItem || e.IsDrive || (markedOnly && !e.Sel)) continue;
            if (e.IsDir) { dirs++; if (e.DirSize >= 0) size += e.DirSize; } else { files++; size += Math.Max(0, e.Size); }
        }
        return (size, files, dirs);
    }

    // Several masks: "*.jpg;*.png" (a space can be a part of a name).
    public static Regex MaskRegex(string mask)
    {
        var parts = mask.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(m => m == "*.*" ? "*" : m).Select(m => "^" + Regex.Escape(m).Replace("\\*", ".*").Replace("\\?", ".") + "$");
        return new Regex(string.Join("|", parts), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    // Comparing two folders: the files of this list that the other one lacks, or has older (2 s tolerance) or of another size.
    public static Func<Entry, bool> DiffersFrom(IEnumerable<Entry> other)
    {
        var o = other.Where(e => !e.IsDir && e.IsItem).DistinctBy(Key, StringComparer.OrdinalIgnoreCase).ToDictionary(Key, StringComparer.OrdinalIgnoreCase);
        return e => !o.TryGetValue(Key(e), out var x) || e.Time > x.Time.AddSeconds(2) || e.Size != x.Size;
    }

    // ---- order ----
    public void Sort() { Order(); Changed?.Invoke(); }
    private void Order() => InPlace(l =>
    {
        Comparison<Entry> order = Best != null && SortKey == "name" ? Best : Compare;
        l.Remove(_add); l.AddRange(_aside); _aside.Clear();
        Predicate<Entry>? hidden = _filter is { } f ? e => !PlainList.Shows(e, f) : _pictures ? e => e.Group == 0 && !Media.Is(e) : null;      // (the plain list comes before tiles: they are back after it)
        bool byDay = PlainList.ByCreation(_filter);
        ByTaken = _pictures && _filter == null && SortKey == "date" && !l.Exists(e => e.Group != 0);
        if (hidden != null)
        {
            _aside.AddRange(l.FindAll(hidden));
            l.RemoveAll(hidden);
            foreach (var e in _aside) e.Sel = false;      // (a marked item that is not shown would be worked on unseen)
        }
        if (_filter == PlainFilter.Text && Adds && Best == null) l.Add(_add);
        l.Sort(!byDay ? order : (a, b) => a.IsUp != b.IsUp ? a.IsUp ? -1 : 1 : PlainList.Order(a, b) is var r and not 0 ? r : a.IsDir ? order(a, b) : ByName(a, b));
        if (!byDay) Duplicates.Arrange(l, own: Best != null && SortKey == "name");
    });

    private int Compare(Entry a, Entry b)
    {
        if (a.IsUp != b.IsUp) return a.IsUp ? -1 : 1;
        if (a.IsDir != b.IsDir) return a.IsDir ? -1 : 1;
        if (Commands.IsDevice(a) != Commands.IsDevice(b)) return Commands.IsDevice(a) ? 1 : -1;      // (below the drives)
        int r = 0;
        switch (SortKey)
        {
            case "ext": if (!a.IsDir) r = StringComparer.CurrentCultureIgnoreCase.Compare(a.Ext, b.Ext); break;
            case "size": if (!a.IsDir || a.IsDrive) r = a.Size.CompareTo(b.Size); break;
            case "date": r = ByTaken ? TakenDate.Order(a).CompareTo(TakenDate.Order(b)) : a.Time.CompareTo(b.Time); break;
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
