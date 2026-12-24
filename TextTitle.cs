namespace Twin;

// The name of a text file as the title over it while it is edited: without its ending, which stays what it is. Pure; PaneView.Title carries it out. Tests: tests/TextTitleTests.cs.
internal static class TextTitle
{
    public const string New = "New text file.txt";      // what a new one is called without a title

    // The free name of a new text's file: its title, what a name cannot hold replaced; without one the default.
    public static string Draft(string title, Func<string, bool> taken)
    {
        title = string.Join("-", title.Split(Path.GetInvalidFileNameChars()));
        return Transfer.FreeName(Name(title, New) ?? New, false, taken, first: true);
    }

    public static string Of(string name) => Cut(name).Title;

    // The file name a typed title comes to; null = the file keeps its name (nothing new was typed, or nothing at all). The ending typed by habit is not doubled.
    public static string? Name(string typed, string name)
    {
        var (title, ending) = Cut(name);
        if (typed == title) return null;
        typed = typed.Trim();
        if (ending.Length > 0 && typed.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) typed = typed[..^ending.Length].TrimEnd();
        return typed.Length == 0 || typed == title ? null : typed + ending;
    }

    private static (string Title, string Ending) Cut(string name) => name.LastIndexOf('.') is var i && i > 0 && i < name.Length - 1 ? (name[..i], name[i..]) : (name, "");
}
