using System.Collections.Specialized;
using System.Runtime.InteropServices;

namespace Twin;

// Items that were cut or copied. Local files are on the Windows clipboard (shared with Explorer and other programs). OneDrive items cannot be
// there as files, so Twin keeps that list itself and puts only a mark there: when the mark is gone, something else was copied.
internal static class Clip
{
    public sealed record Content(List<string> Paths, bool Cut, List<OnlineItem>? Online = null)
    {
        public List<OnlineItem> Items => Online ?? Paths.Select(OnlineItem.Local).ToList();
    }

    private const string DropEffect = "Preferred DropEffect";      // the shell's mark for cut (2) / copy (5 = copy + link)
    private const string OnlineMark = "Twin.OnlineItems.Copied";
    private static Content? _onlineList; private static byte[] _mark = Array.Empty<byte>();

    private static Content? Online()
    {
        if (_onlineList != null && (Clipboard.GetDataObject()?.GetData(OnlineMark) is not MemoryStream m || !m.ToArray().AsSpan().StartsWith(_mark))) _onlineList = null;
        return _onlineList;
    }

    public static bool HasItems => Online() != null || Clipboard.ContainsFileDropList() || HasVirtual;

    // Files that are not on the disk, copied in another program (Explorer inside a ZIP): Windows makes them when they are pasted.
    public static bool HasVirtual => Clipboard.GetDataObject() is { } d && IsVirtual(d);
    internal static bool IsVirtual(IDataObject data) => !data.GetDataPresent(DataFormats.FileDrop) && data.GetDataPresent("FileGroupDescriptorW");

    // Copies them into a folder of the disk.
    public static void PasteVirtual(IntPtr hwnd, string folder)
    {
        Marshal.ThrowExceptionForHR(OleGetClipboard(out var data));
        try { ShellDrag.CopyTo(hwnd, data, folder); } finally { Marshal.Release(data); }
    }
    [DllImport("ole32.dll")] private static extern int OleGetClipboard(out IntPtr data);

    public static void SetOnline(List<OnlineItem> items, bool cut)
    {
        _mark = Guid.NewGuid().ToByteArray();
        var d = new DataObject(); d.SetData(OnlineMark, new MemoryStream(_mark));
        Clipboard.SetDataObject(d, true);
        _onlineList = new Content(items.Select(i => i.Path).ToList(), cut, items);
    }

    public static bool SetText(string text)
    {
        try { Clipboard.SetText(text); return true; }
        catch (Exception e) when (e is System.Runtime.InteropServices.ExternalException or ArgumentException) { return false; }      // (held by another program; nothing to copy)
    }

    public static void SetFiles(IEnumerable<string> paths, bool cut)
    {
        _onlineList = null;
        Clipboard.SetDataObject(FileData(paths, cut), true);
    }

    // What Ctrl+V takes; null = no files.
    public static Content? Get() => Online() ?? (Clipboard.GetDataObject() is { } d ? Read(d) : null);

    // Is this still what is there? (Something else may have been copied during a long move.)
    public static bool Holds(Content c) => Get() is { } now && now.Cut == c.Cut && now.Paths.SequenceEqual(c.Paths);

    // The local files on the Windows clipboard, whoever put them there.
    public static IEnumerable<string> Files() => Clipboard.GetFileDropList().Cast<string>();

    public static void Clear() { _onlineList = null; Clipboard.Clear(); }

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
