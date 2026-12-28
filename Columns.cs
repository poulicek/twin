namespace Twin;

// The columns of a list: which are switched on (the `Columns` setting), which of them a list wants, what fits beside the name, where each stands and what
// the size cells say. Pure; PaneView draws it. Tests: tests/ColumnsTests.cs.
[Flags] internal enum Col { Ext = 1, Status = 2, Size = 4, Bytes = 8, Date = 16, Time = 32, Attr = 64, Path = 128, Git = 256 }

internal readonly record struct ColumnWidths(int Ext, int Status, int Git, int Size, int Path, int Bytes, int Date, int Time, int Attr)
{
    public static ColumnWidths At(Func<float, int> px) => new(px(56), px(56), px(40), px(74), px(150), px(92), px(96), px(52), px(46));
}

internal static class ColumnSet
{
    // What a click on a header sorts by; "" = the column has no order. (0 is the name.)
    public static string SortKey(Col col) => col switch { 0 => "name", Col.Ext => "ext", Col.Size or Col.Bytes => "size", Col.Date or Col.Time => "date", _ => "" };

    // Off unless the setting names them; Status and Git are on unless it says "nostatus" / "nogit".
    private static readonly (Col Col, string Key)[] Keys = [(Col.Ext, "ext"), (Col.Size, "size"), (Col.Bytes, "bytes"), (Col.Date, "date"), (Col.Time, "time"), (Col.Attr, "attr")];
    private static readonly (Col Col, string Key)[] Off = [(Col.Status, "nostatus"), (Col.Git, "nogit")];

    public static Col Parse(string setting)
    {
        var words = setting.Split(',');
        Col on = 0;
        foreach (var (col, key) in Keys) if (words.Contains(key)) on |= col;
        foreach (var (col, key) in Off) if (!words.Contains(key)) on |= col;
        return on;
    }

    public static string Write(Col on) =>
        string.Join(",", Keys.Where(k => (on & k.Col) != 0).Select(k => k.Key).Concat(Off.Where(k => (on & k.Col) == 0).Select(k => k.Key)));

    // Of the switched on ones those that say something here; search results have the folder of each hit instead of Ext, status and Git.
    public static Col Wanted(Col on, bool results, bool sections, bool cloud, bool repo)
    {
        var want = on & ~Col.Path;
        if (results) return want & ~(Col.Ext | Col.Status | Col.Git) | Col.Path;
        if (sections) want &= ~Col.Ext;
        if (!cloud) want &= ~Col.Status;
        if (!repo) want &= ~Col.Git;
        return want;
    }

    // Columns drop out from the right (Attr, Time, Date, Bytes, [Path in results], Size, Git, Status, Ext) as the room beside the name gets smaller.
    private static readonly Col[] Order = [Col.Ext, Col.Status, Col.Git, Col.Size, Col.Path, Col.Bytes, Col.Date, Col.Time, Col.Attr];

    // `right`: where the last column ends.
    public static ColumnLayout Fit(Col want, int room, ColumnWidths w, int right, Func<float, int> px)
    {
        int Wide(Col c) => c switch { Col.Ext => w.Ext, Col.Status => w.Status, Col.Git => w.Git, Col.Size => w.Size, Col.Path => w.Path, Col.Bytes => w.Bytes, Col.Date => w.Date, Col.Time => w.Time, _ => w.Attr };
        var first = Order.FirstOrDefault(c => (want & c) != 0);
        bool nameOnly = (first == 0 ? w.Ext : Wide(first)) > room;
        int used = 0; Col shown = 0;
        foreach (var c in Order)
        {
            if ((want & c) == 0) continue;
            if (used + Wide(c) > room) break;                         // this one and everything right of it are hidden
            used += Wide(c); shown |= c;
        }
        // the folder column also takes what the others leave over
        if ((shown & Col.Path) != 0) w = w with { Path = Math.Min(px(380), w.Path + room - used) };
        return new(shown, nameOnly, w, right);
    }

    // The Size column (friendly) or the Bytes column. A folder shows its size once counted.
    public static string SizeText(Entry e, bool bytes)
    {
        string Number(long n) => bytes ? n.ToString("N0") : Native.FormatSize(n);
        if (!e.IsDir) return Number(e.Size);
        if (e.IsDrive) return Native.FormatSize(e.Size);
        if (e.DirSize >= 0) return Number(e.DirSize);
        if (bytes) return e.DirSize == FolderSize.Counting ? "…" : "";
        return e.IsNew ? "" : e.DirSize == FolderSize.Counting ? "…" : "<DIR>";
    }
}

// Where the columns stand. A hidden one has the place where it would end, so that what is measured from it stays right.
internal readonly record struct ColumnLayout(Col Shown, bool NameOnly, ColumnWidths Widths, int Right)
{
    private static readonly Col[] FromRight = [Col.Attr, Col.Time, Col.Date, Col.Bytes, Col.Size, Col.Git, Col.Status, Col.Path, Col.Ext];

    public bool Has(Col c) => (Shown & c) != 0;
    public int W(Col c) => c switch { Col.Ext => Widths.Ext, Col.Status => Widths.Status, Col.Git => Widths.Git, Col.Size => Widths.Size, Col.Path => Widths.Path, Col.Bytes => Widths.Bytes, Col.Date => Widths.Date, Col.Time => Widths.Time, _ => Widths.Attr };

    public int X(Col col)
    {
        int x = Right;
        foreach (var c in FromRight)
        {
            if (Has(c)) x -= W(c);
            if (c == col) break;
        }
        return x;
    }

    public int NameEnd => X(Col.Ext);

    // The shown column at `x`; null = none (the name, or past the last one).
    public Col? At(int x)
    {
        foreach (var c in FromRight) if (Has(c) && x >= X(c) && x < X(c) + W(c)) return c;
        return null;
    }
}
