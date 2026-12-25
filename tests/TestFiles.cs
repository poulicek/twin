using System.IO.Compression;

namespace Twin.Tests;

// What tests that work on real files share: a folder of their own, archives, and a folder that stands for an online drive.
internal static class TestFiles
{
    public static string NewDir() => Directory.CreateTempSubdirectory("twin-").FullName;

    // An archive of these entries: "name=text", or a name alone for an empty one.
    public static string Zip(string path, params string[] entries)
    {
        using var za = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var e in entries)
        {
            var (name, text) = e.Split('=') is [var n, var t] ? (n, t) : (e, "");
            var entry = za.CreateEntry(name);
            if (text.Length > 0) { using var w = new StreamWriter(entry.Open()); w.Write(text); }
        }
        return path;
    }

    // every file below a folder, or every entry of an archive, as "name=text"
    public static string Show(string place)
    {
        if (!File.Exists(place)) return string.Join(" ", Directory.GetFiles(place, "*", SearchOption.AllDirectories).Select(f => f[(place.Length + 1)..] + "=" + File.ReadAllText(f)).OrderBy(x => x, StringComparer.Ordinal));
        using var za = ZipFile.OpenRead(place);
        return string.Join(" ", za.Entries.Where(e => e.Name.Length > 0).Select(e => { using var r = new StreamReader(e.Open()); return e.FullName + "=" + r.ReadToEnd(); }).OrderBy(x => x, StringComparer.Ordinal));
    }
}

// OneDrive is a folder here. Offline = nothing arrives; Broken = one name fails.
internal sealed class FakeCloud(string root) : Transfer.ICloud
{
    public string? Broken; public bool Offline; public int Calls;
    public string Map(string p) => Path.Combine(root, string.Join("\\", OnlinePath.Segments(p)));
    private void Try(string name) { Calls++; if (Offline) throw new OnlineException("offline", offline: true); if (name == Broken) throw new OnlineException("broken"); }
    private static void CopyTree(string a, string b) { if (File.Exists(a)) { File.Copy(a, b, true); return; } Directory.CreateDirectory(b); foreach (var f in Directory.GetFileSystemEntries(a)) CopyTree(f, Path.Combine(b, Path.GetFileName(f))); }
    private static void Remove(string p) { if (Directory.Exists(p)) Directory.Delete(p, true); else File.Delete(p); }
    public List<Entry> List(string dir) => PaneLocation.Of(Map(dir)).List(true, null).Items;
    public void Download(OnlineItem i, string dir, string name) { Try(name); CopyTree(Map(i.Path), Path.Combine(dir, name)); }
    public void Upload(string local, string dir, string name) { Try(name); CopyTree(local, Path.Combine(Map(dir), name)); }
    public void Copy(OnlineItem i, string dir, string name, bool move) { Try(name); CopyTree(Map(i.Path), Path.Combine(Map(dir), name)); if (move) Remove(Map(i.Path)); }
    public void Delete(string path) => Remove(Map(path));
}
