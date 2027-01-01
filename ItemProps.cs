namespace Twin;

internal sealed record PropFact(string Label, string Value);

// What Twin knows of an item without asking the disk (the list already has it).
internal sealed record PropItem(bool IsDir, long Size, long DirSize, DateTime Time, FileAttributes Attr, string? Folder);

// The properties of an item for the status bar: the facts the columns would show (for a window too narrow to show them), then what Windows knows of a file
// (type, and for pictures, videos and music: date taken, dimensions, length, camera...). The rows are rules (tests/ItemPropsTests.cs); ShellProps reads the rest.
internal static class ItemProps
{
    public static List<PropFact> Basic(PropItem it)
    {
        var rows = new List<PropFact>();
        long size = it.IsDir ? it.DirSize : it.Size;
        var sizeRow = size >= 0 ? new PropFact("Size", size < 1024 ? $"{size} B" : $"{Native.FormatSize(size)} ({size:N0} bytes)") : null;
        if (sizeRow != null && !it.IsDir) rows.Add(sizeRow);
        if (it.Time != default) rows.Add(Modified(it.Time));
        var flags = new List<string>();
        if ((it.Attr & FileAttributes.ReadOnly) != 0) flags.Add("Read-only");
        if ((it.Attr & FileAttributes.Hidden) != 0) flags.Add("Hidden");
        if ((it.Attr & FileAttributes.System) != 0) flags.Add("System");
        if (flags.Count > 0) rows.Add(new("Attributes", string.Join(", ", flags)));
        if (!string.IsNullOrEmpty(it.Folder)) rows.Add(new("Folder", it.Folder));
        if (sizeRow != null && it.IsDir) rows.Add(sizeRow);      // (a folder's size comes when it has been counted: at the end, so the rest stays where it is)
        return rows;
    }

    // All the status line says in a plain list (PaneView.Plain): the file's type in words, with its ending.
    public static string Kind(Entry e) => e.IsUp || e.IsDir ? "Folder" : Path.GetExtension(e.IsAdd ? TextTitle.New : e.Name).ToLowerInvariant() switch
    {
        "" => "File",
        ".txt" => "Text file (.txt)",
        var md when md is ".md" or ".markdown" => $"Markdown file ({md})",
        var other => $"{other[1..].ToUpperInvariant()} file ({other})",
    };

    public static PropFact Modified(DateTime t) => new("Modified", t.ToString("d MMM yyyy, HH:mm"));

    private const string Gap = "  ·  ";      // between the facts of the status line

    // The status line as a tooltip shows it (when the window is too narrow for it): one fact per line.
    public static string Tip(string status) => status.Replace(Gap, "\n");

    // What is known at once comes first and stays as it is; what Windows tells later (type, media properties) is added after it, so the text only grows.
    public static string Status(PropItem it, string? extra, IReadOnlyList<PropFact> shell)
        => string.Join(Gap, new[] { Line(Basic(it)), extra ?? "", Line(shell) }.Where(s => s.Length > 0));

    // One line: type, size, date and attributes say only their value, the rest says what it is ("Dimensions: 4000 x 3000").
    public static string Line(IEnumerable<PropFact> rows) => string.Join(Gap, rows.Select(r => r.Label is "Type" or "Size" or "Modified" or "Attributes" ? r.Value : r.Label + ": " + r.Value));
}

// Properties from the Windows property system (what Explorer's Details pane shows), formatted by Windows too (so as the user's language and settings say).
// A blocking call for a pool thread. `fast`: only what is stored without opening the file (a file that is only online must not be downloaded to show its properties).
internal static class ShellProps
{
    private static readonly (string Label, string Key)[] Wanted =
    {
        ("Type", "System.ItemTypeText"),
        ("Date taken", "System.Photo.DateTaken"), ("Date encoded", "System.Media.DateEncoded"),
        ("Dimensions", "System.Image.Dimensions"), ("Length", "System.Media.Duration"),
        ("Camera", "System.Photo.CameraModel"), ("Aperture", "System.Photo.FNumber"), ("Exposure", "System.Photo.ExposureTime"), ("ISO", "System.Photo.ISOSpeed"), ("Focal length", "System.Photo.FocalLength"),
        ("Frame rate", "System.Video.FrameRate"), ("Video bit rate", "System.Video.EncodingBitrate"), ("Audio bit rate", "System.Audio.EncodingBitrate"),
        ("Title", "System.Title"), ("Artist", "System.Music.Artist"), ("Album", "System.Music.AlbumTitle"), ("Genre", "System.Music.Genre"), ("Year", "System.Media.Year"),
    };

    public static List<PropFact> Read(string path, bool fast)
    {
        var rows = new List<PropFact>();
        try
        {
            using var store = PropertyStore.Open(path, fast) ?? (fast ? null : PropertyStore.Open(path, true));      // (the full handler of some types fails)
            if (store == null) return rows;
            foreach (var (label, name) in Wanted)
                if (store.Text(name) is { Length: > 0 } t) rows.Add(new(label, t));
            if (!rows.Any(r => r.Label == "Dimensions") && store.Number("System.Video.FrameWidth") is > 0 and var w && store.Number("System.Video.FrameHeight") is > 0 and var h)
            {
                int at = rows.FindIndex(r => r.Label == "Length");      // (a video says its frame size, not "dimensions")
                rows.Insert(at >= 0 ? at : rows.Count, new("Dimensions", $"{w} x {h}"));
            }
        }
        catch { }
        return rows;
    }

    // One number of an item's properties; 0 when it has none.
    public static int Number(string path, string name)
    {
        try
        {
            using var store = PropertyStore.Open(path, false);
            return store?.Number(name) ?? 0;
        }
        catch { return 0; }
    }
}
