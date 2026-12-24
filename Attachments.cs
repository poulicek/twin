using System.Text.RegularExpressions;

namespace Twin;

// What is known of the file a link leads to. File: null for a folder, or where nobody could tell. Missing: it is certain that nothing is there.
internal readonly record struct Found(Entry? File, bool Missing = false);

// Something to be attached: a file (local or online) or, without a path, the bytes of a picture that is no file yet.
internal sealed record Attachment(string Name, string Path = "", byte[]? Bytes = null)
{
    public static Attachment File(string path) => new(OnlinePath.Leaf(path), path);
}

// Files pasted into a Markdown text: stored in its folder (uploaded, where the text is online), and the links to them.
// Links is pure, the rest blocks (pool threads). Tests: tests/AttachmentsTests.cs.
internal static class Attachments
{
    // The names they got (one already there is never written over), and what could not be stored.
    public static (List<string> Names, string Problem) Store(string note, IReadOnlyList<Attachment> items)
    {
        var names = new List<string>();
        var problems = new List<string>();
        bool online = OnlinePath.Is(note);
        var dir = online ? OnlinePath.Parent(note) : Path.GetDirectoryName(note)!;
        HashSet<string>? there = null;      // the names in the folder
        foreach (var item in items)
            try
            {
                if (item.Bytes == null && !OnlinePath.Is(item.Path) && Directory.Exists(item.Path)) throw new IOException("a folder cannot be attached");
                if (item.Bytes == null && !OnlinePath.Is(item.Path) && !File.Exists(item.Path)) throw new IOException("the file is not there any more");
                if (item.Path.Length > 0 && FileRoute.AlreadyIn(item.Path, dir)) { names.Add(item.Name); continue; }
                there ??= Names(dir);
                if (!online && Same(item.Path, Path.Combine(dir, item.Name))) { names.Add(item.Name); continue; }
                var name = Transfer.FreeName(item.Name, false, there.Contains, first: true);
                if (online) Upload(item, dir, name); else Save(item, Path.Combine(dir, name));
                there.Add(name);
                names.Add(name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OnlineException) { problems.Add($"{item.Name}: {ex.Message}"); }
        return (names, problems.Count == 0 ? "" : "Not attached: " + problems[0] + (problems.Count > 1 ? $" (and {problems.Count - 1} more)" : ""));
    }

    private static HashSet<string> Names(string dir)
    {
        IEnumerable<string> names;
        if (OnlinePath.Is(dir))
        {
            var service = OnlineServices.Of(dir);
            if (!service.Ready(dir)) throw new OnlineException("Not signed in");
            names = service.Read(dir, null).Select(e => e.Name);
        }
        else names = new DirectoryInfo(dir).EnumerateFileSystemInfos().Select(f => f.Name);
        return names.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    // Pasted once more: the copy that is there does.
    private static bool Same(string path, string copy) =>
        path.Length > 0 && !OnlinePath.Is(path) && new FileInfo(path) is { Exists: true } a && new FileInfo(copy) is { Exists: true } b && a.Length == b.Length && a.LastWriteTimeUtc == b.LastWriteTimeUtc;

    // Under another name until it is whole.
    private static void Save(Attachment item, string to)
    {
        var part = Transfer.Part(to);
        try
        {
            if (item.Bytes != null) File.WriteAllBytes(part, item.Bytes);
            else if (OnlinePath.Is(item.Path)) Local(item, local => File.Move(local, part));
            else File.Copy(item.Path, part);
            File.Move(part, to);
        }
        finally { if (File.Exists(part)) { File.SetAttributes(part, FileAttributes.Normal); File.Delete(part); } }
    }

    private static void Upload(Attachment item, string dir, string name) => Local(item, local => OnlineServices.Of(dir).Upload(local, dir, name));

    // Runs `with` on a file of this PC that has the contents.
    private static void Local(Attachment item, Action<string> with)
    {
        if (item.Bytes == null && !OnlinePath.Is(item.Path)) { with(item.Path); return; }
        var folder = TempCopies.Default.NewFolder("transfer");
        try
        {
            var local = Path.Combine(folder, "file");
            if (item.Bytes != null) File.WriteAllBytes(local, item.Bytes);
            else
            {
                var service = OnlineServices.Of(item.Path);
                if (!service.Ready(item.Path)) throw new OnlineException("Not signed in");
                service.Download(new OnlineItem(item.Path, false, DateTime.Now), folder, "file");
            }
            with(local);
        }
        finally { try { Directory.Delete(folder, true); } catch { } }
    }

    // An online drive is only asked where that opens no sign-in; without an answer nothing is called missing.
    public static Dictionary<string, Found> Find(IEnumerable<string> paths)
    {
        var found = new Dictionary<string, Found>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in paths.GroupBy(p => OnlinePath.Is(p) ? OnlinePath.Parent(p) : "", StringComparer.OrdinalIgnoreCase))
        {
            List<Entry>? listed = null; bool gone = false;
            if (folder.Key.Length > 0) try { if (OnlineServices.Of(folder.Key) is var s && s.Ready(folder.Key)) listed = s.Read(folder.Key, null); } catch (OnlineException ex) when (ex.Data["status"] is 404) { gone = true; } catch { }
            foreach (var p in folder)
                try
                {
                    if (folder.Key.Length > 0) 
                    {
                        var e = listed?.Find(e => e.Name.Equals(OnlinePath.Leaf(p), StringComparison.OrdinalIgnoreCase));
                        found[p] = new(e is { IsDir: false } ? e : null, (gone || listed != null && e == null) && !OnlinePath.IsRoot(p));
                        continue;
                    }
                    var f = new FileInfo(p);
                    if (!f.Exists) { found[p] = new(null, !Directory.Exists(p)); continue; }
                    var file = new Entry { Size = f.Length, Time = f.LastWriteTime, Attr = f.Attributes };
                    file.Rename(f.Name);
                    found[p] = new(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { found[p] = default; }
        }
        return found;
    }

    // The links put in the place of the selection. One stands where the cursor is, like any word; several have a line each, in a list as further lines of
    // the item, so that they stay under its words. A table's cell has one line: there they stand side by side.
    public static MdChange Links(string text, int start, int length, IReadOnlyList<string> names)
    {
        var links = names.Select(LinkTarget.Write).ToList();
        var lines = MarkdownStyle.Of(text);
        var l = lines[MarkdownStyle.LineIndex(text, start)];
        if (links.Count < 2 || l is { Block: MdBlock.Table, Depth: > 0 }) return Put(string.Join(" ", links), 0);
        var next = MarkdownEdit.NewLine(text, start).Text;
        // (a bullet, an emoji or a box to tick is no word yet: the first link goes behind it)
        var before = l.Text[..(start - l.Start)];
        before = Box.Replace(before[Math.Min(before.Length, MarkdownStyle.Item.Match(l.Text).Length)..], "");
        int end = text.IndexOf('\n', start + length);
        var after = text[(start + length)..(end < 0 ? text.Length : end)];
        return Put((before.Any(char.IsLetterOrDigit) ? next : "") + string.Join(next, links), after.Trim().Length > 0 ? next.Length : 0, next);

        MdChange Put(string s, int behind, string line = "") => new(start, length, s + (behind > 0 ? line : ""), start + s.Length, 0);
    }

    private static readonly Regex Box = new(@"^\[[ xX]\]");
}
