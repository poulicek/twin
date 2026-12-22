namespace Twin;

// A plain text file made Markdown (asked for by the first formatting of it): renamed to .md, or copied to a .md beside it. A name already there is never
// written over. Blocks. Tests: tests/TextConvertTests.cs.
internal static class TextConvert
{
    // "notes.txt" -> "notes.md", or "notes (2).md" …
    public static string FreeName(string name, Func<string, bool> taken)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        var free = stem + ".md";
        for (int i = 2; taken(free); i++) free = $"{stem} ({i}).md";
        return free;
    }

    // Where `path` would go.
    public static string Target(string path)
    {
        if (!OnlinePath.Is(path))
        {
            var dir = Path.GetDirectoryName(path)!;
            return Path.Combine(dir, FreeName(Path.GetFileName(path), n => File.Exists(Path.Combine(dir, n)) || Directory.Exists(Path.Combine(dir, n))));
        }
        var parent = OnlinePath.Parent(path);
        var names = OnlineServices.Of(path).Read(parent, null).Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return OnlinePath.Join(parent, FreeName(OnlinePath.Leaf(path), names.Contains));
    }

    public static void Make(string path, string to, bool overwrite)
    {
        if (!OnlinePath.Is(path))
        {
            if (overwrite) File.Move(path, to); else File.Copy(path, to);
            return;
        }
        var service = OnlineServices.Of(path);
        if (overwrite) service.Rename(path, OnlinePath.Leaf(to));
        else service.CreateFile(OnlinePath.Parent(to), OnlinePath.Leaf(to), TextStores.For(path).Read(TextDocument.MaxBytes));
    }
}
