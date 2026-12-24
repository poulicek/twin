namespace Twin;

// A text file made Markdown (asked when a command adds what only Markdown has): renamed to .md, or copied to a .md beside it. A name already there is never
// written over. Blocks. Tests: tests/TextConvertTests.cs.
internal static class TextConvert
{
    // Does a formatting command that makes `now` of `text` add Markdown? Lists, levels and what is taken away do not: a text file has those, too.
    public static bool Adds(string text, string now) => Marks(now) > Marks(text);

    private static int Marks(string text) =>
        text.Count(c => "*_~`[".Contains(c)) + MarkdownStyle.Of(text).Count(l => l.Block is MdBlock.Heading1 or MdBlock.Heading2 or MdBlock.Heading3 or MdBlock.Quote or MdBlock.Fence or MdBlock.Table or MdBlock.Rule);

    // The same of a key, which repeats the marks of a list ("* ", "[ ] ") without adding any: only a new table counts.
    public static bool AddsTable(string text, string now) => Tables(now) > Tables(text);

    private static int Tables(string text) => MarkdownStyle.Of(text).Count(l => l is { Block: MdBlock.Table, Depth: 3 });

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
