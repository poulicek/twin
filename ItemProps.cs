using System.Runtime.InteropServices;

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

    // All the status line says beside Notes: the file's type in words, with its ending; of a search hit also its folder, which the list there does not show.
    public static string Beside(Entry e) => Kind(e) + (string.IsNullOrEmpty(e.Folder) ? "" : Gap + e.Folder);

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
            var iid = typeof(IPropertyStore).GUID;
            int hr = SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, fast ? 8 : 0, ref iid, out var store);
            if (hr != 0 && !fast) hr = SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 8, ref iid, out store);      // (the full handler of some types fails)
            if (hr != 0 || store == null) return rows;
            try
            {
                foreach (var (label, name) in Wanted)
                    if (Text(store, name) is { Length: > 0 } t) rows.Add(new(label, t));
                if (!rows.Any(r => r.Label == "Dimensions") && Number(store, "System.Video.FrameWidth") is > 0 and var w && Number(store, "System.Video.FrameHeight") is > 0 and var h)
                {
                    int at = rows.FindIndex(r => r.Label == "Length");      // (a video says its frame size, not "dimensions")
                    rows.Insert(at >= 0 ? at : rows.Count, new("Dimensions", $"{w} x {h}"));
                }
            }
            finally { Marshal.FinalReleaseComObject(store); }
        }
        catch { }
        return rows;
    }

    private static string? Text(IPropertyStore store, string name)
    {
        var key = default(PROPERTYKEY);
        if (PSGetPropertyKeyFromName(name, ref key) != 0 || store.GetValue(ref key, out var v) != 0) return null;
        try
        {
            if (v.vt == 0) return null;
            if (PSFormatForDisplayAlloc(ref key, ref v, 0, out var s) != 0 || s == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUni(s)?.Trim(); } finally { Marshal.FreeCoTaskMem(s); }
        }
        finally { PropVariantClear(ref v); }
    }

    // One number of an item's properties; 0 when it has none.
    public static int Number(string path, string name)
    {
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0, ref iid, out var store) != 0 || store == null) return 0;
            try { return Number(store, name); }
            finally { Marshal.FinalReleaseComObject(store); }
        }
        catch { return 0; }
    }

    private static int Number(IPropertyStore store, string name)
    {
        var key = default(PROPERTYKEY);
        if (PSGetPropertyKeyFromName(name, ref key) != 0 || store.GetValue(ref key, out var v) != 0) return 0;
        try { return v.vt is 19 or 3 or 22 or 23 ? v.i : 0; } finally { PropVariantClear(ref v); }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct PROPERTYKEY { public Guid fmtid; public uint pid; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] private struct PROPVARIANT { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public int i; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint c);
        [PreserveSig] int GetAt(uint i, out PROPERTYKEY k);
        [PreserveSig] int GetValue(ref PROPERTYKEY k, out PROPVARIANT v);
        [PreserveSig] int SetValue(ref PROPERTYKEY k, ref PROPVARIANT v);
        [PreserveSig] int Commit();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr bc, int flags, ref Guid iid, out IPropertyStore store);
    [DllImport("propsys.dll", CharSet = CharSet.Unicode)] private static extern int PSGetPropertyKeyFromName(string name, ref PROPERTYKEY key);
    [DllImport("propsys.dll")] private static extern int PSFormatForDisplayAlloc(ref PROPERTYKEY key, ref PROPVARIANT v, int flags, out IntPtr text);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT v);
}
