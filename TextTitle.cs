namespace Twin;

// The name of a text file as the title over it while it is edited: without its ending, which stays unless another one is typed. Pure but for asking Windows which endings it knows; PaneView.Title carries it out. Tests: tests/TextTitleTests.cs.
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

    // The file name a typed title comes to; null = the file keeps its name (nothing new was typed, or nothing at all). An ending typed with it (a known one, so that
    // "v1.3" stays a title) takes the place of the file's; the file's own, typed by habit, is not doubled.
    public static string? Name(string typed, string name)
    {
        var (title, ending) = Cut(name);
        if (typed == title) return null;
        typed = typed.Trim();
        if (ending.Length > 0 && typed.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) typed = typed[..^ending.Length].TrimEnd();
        else if (typed.LastIndexOf('.') is var dot and >= 0 && Known(typed[dot..])) (typed, ending) = (typed[..dot].TrimEnd(), typed[dot..]);
        else if (typed.Length == 0) return null;
        var full = (typed.Length == 0 ? title : typed) + ending;
        return full == name ? null : full;
    }

    private static readonly HashSet<string> Usual = new(StringComparer.OrdinalIgnoreCase) { ".txt", ".md", ".markdown", ".log", ".csv", ".json", ".xml", ".yml", ".yaml", ".ini" };

    private static bool Known(string ending)
    {
        if (ending.Length < 2 || ending.Contains(' ') || !ending.Any(char.IsLetter) || ending.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
        if (Usual.Contains(ending)) return true;
        using var key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(ending);
        return key != null;
    }

    // The variables of renaming in a typed title, filled in for the file `name` in `folder`. An untouched title is text: a name may contain "[D]".
    public static string Expand(string typed, string name, string folder, DateTime now)
    {
        var (title, ending) = Cut(name);
        if (typed == title || !RenameMask.HasVars(typed)) return typed;
        var e = new Entry { Name = name, Stem = title, Ext = ending.TrimStart('.'), Time = now };
        return RenameMask.Expand(typed, e, folder, 0, now);
    }

    private static (string Title, string Ending) Cut(string name) => name.LastIndexOf('.') is var i && i > 0 && i < name.Length - 1 ? (name[..i], name[i..]) : (name, "");
}
