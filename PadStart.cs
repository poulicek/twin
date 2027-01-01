namespace Twin;

// What the command line opens: Twin, Twinpad (the text editor in a window of its own), a text in Twin's preview, a favorite (from the jump list) or the import (from AutoPlay); and the name a new text is offered.
// Pure. Tests: tests/PadStartTests.cs.
internal readonly record struct PadStart(bool Pad, string? File, string? Favorite = null, bool Import = false)
{
    public const string PadArg = "--pad", ShowArg = "--preview", FavoriteArg = "--favorite", ImportArg = "--import";

    // Pad: in Twinpad (without a File: a new text). Else a File is one whose preview is shown, null = Twin with the arguments as they are.
    // A text file alone is what Windows' "Open with" gives: it is for the pad.
    public static PadStart Of(string[] args, Func<string, bool> exists)
    {
        string? Full(string path) => path.Length == 0 ? null : OnlinePath.Is(path) ? path : Path.GetFullPath(path);
        return args switch
        {
            [PadArg] => new(true, null),
            [PadArg, var file, ..] => new(true, Full(file)),
            [ShowArg, var file, ..] => new(false, Full(file)),
            [FavoriteArg, var path] => new(false, null, path),      // (as it is saved)
            [ImportArg, ..] => new(false, null, Import: true),
            [var file] when !file.StartsWith('-') && TextFile.IsMarkdown(file) && exists(file) => new(true, Full(file)),
            _ => new(false, null),
        };
    }

    // Its first words, as a Markdown file when it has any Markdown in it.
    public static string Suggest(string text)
    {
        var line = text.Split('\n').Select(l => l.Trim().TrimStart('#', '>', '-', '*', '+', ' ', '\t')).FirstOrDefault(l => l.Length > 0) ?? "";
        line = string.Concat(line.Where(c => !"*_~`[]".Contains(c)));
        line = string.Join(" ", line.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (line.Length > 50) line = line[..(line.LastIndexOf(' ', 50) is var gap and > 0 ? gap : 50)];
        line = line.Trim(' ', '.');
        return (line.Length > 0 ? line : TextTitle.Of(TextTitle.New)) + (TextConvert.Adds("", text) ? ".md" : ".txt");
    }
}
