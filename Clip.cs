using System.Collections.Specialized;

namespace Twin;

// Items that were cut or copied. Local files are on the Windows clipboard (shared with Explorer and other programs). OneDrive items cannot be
// there as files, so Twin keeps that list itself until something else is copied, here or in another program.
internal static class Clip
{
    public sealed record Content(List<string> Paths, bool Cut, List<OnlineDrive.Item>? Online = null)
    {
        public List<OnlineDrive.Item> Items => Online ?? Paths.Select(OnlineDrive.Item.Local).ToList();
    }

    private const string DropEffect = "Preferred DropEffect";      // the shell's mark for cut (2) / copy (5 = copy + link)
    private static Content? _online;

    public static bool HasItems => _online != null || Clipboard.ContainsFileDropList();

    public static void SetOnline(List<OnlineDrive.Item> items, bool cut)
    {
        Clipboard.Clear();
        _online = new Content(items.Select(i => i.Path).ToList(), cut, items);
    }

    public static void SetFiles(IEnumerable<string> paths, bool cut)
    {
        _online = null;
        Clipboard.SetDataObject(FileData(paths, cut), true);
    }

    // What Ctrl+V takes; null = no files. Files that came from outside replace a OneDrive list.
    public static Content? Get()
    {
        if (Clipboard.ContainsFileDropList()) _online = null;
        return _online ?? (Clipboard.GetDataObject() is { } d ? Read(d) : null);
    }

    // The local files on the Windows clipboard, whoever put them there.
    public static IEnumerable<string> Files() => Clipboard.GetFileDropList().Cast<string>();

    public static void Clear() { _online = null; Clipboard.Clear(); }

    // The first line of the text on the clipboard (Ctrl+V with a path goes there), or null.
    public static string? TextLine() => Clipboard.ContainsText() && Clipboard.GetText() is var t && !string.IsNullOrWhiteSpace(t) ? t.Split('\n')[0] : null;

    internal static DataObject FileData(IEnumerable<string> paths, bool cut)
    {
        var sc = new StringCollection(); sc.AddRange(paths.ToArray());
        var d = new DataObject();
        d.SetFileDropList(sc);
        d.SetData(DropEffect, new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
        return d;
    }

    internal static Content? Read(IDataObject data)
    {
        if (data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return null;
        bool cut = data.GetData(DropEffect) is MemoryStream m && m.Length >= 4 && (BitConverter.ToInt32(m.ToArray(), 0) & 2) != 0;
        return new Content(files.ToList(), cut);
    }
}
