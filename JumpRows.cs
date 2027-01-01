namespace Twin;

// The jump list of Twin's taskbar button (right-click) as rows: which favorites it has and what each one starts. Pure, the disk is not touched.
// Windows is told by JumpList. Tests: tests/JumpRowsTests.cs.
internal sealed record JumpRow(string Path, string Title, string? File, string Arguments, string Icon)      // File: opened itself, by its program; null = Twin is started with the arguments
{
    public const string Group = "Favorites", NewText = "New text file";
    private const string Folder = "imageres.dll,-3", Document = "imageres.dll,-2", Archive = "zipfldr.dll,0";

    public static List<JumpRow> Of(IEnumerable<SavedPlaces.Favorite> favorites) => favorites.Select(f =>
    {
        bool packed = f.Path.Split('\\').Any(x => ArchiveFormats.Named(x)), own = f.IsFile && !packed && !OnlinePath.Is(f.Path);
        return new JumpRow(f.Path, f.Name, own ? f.Path : null, own ? "" : $"{PadStart.FavoriteArg} {Quoted(f.Path)}",
            own ? "" : !f.IsFile ? Folder : ArchiveFormats.Named(f.Path) ? Archive : Document);
    }).ToList();

    // As a program reads its command line: a backslash before the closing quote would take the quote for a letter ("C:\").
    private static string Quoted(string path) => '"' + path + new string('\\', path.Length - path.TrimEnd('\\').Length) + '"';

    // Is it the one Windows says the user took off the list?
    public bool Is(string file, string arguments) => File == null ? Arguments == arguments : arguments.Length == 0 && File.Equals(file, StringComparison.OrdinalIgnoreCase);
}
