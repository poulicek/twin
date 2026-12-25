namespace Twin;

// What Twin opens as a folder, by the file's name. ZIP is read and changed; 7z and RAR are only read, and only where Windows can (LibArchive).
internal static class ArchiveFormats
{
    public const string ReadOnlyText = "7z and RAR archives are read-only";

    public static bool ReadOnly(ReadOnlySpan<char> path) => path.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".rar", StringComparison.OrdinalIgnoreCase);

    public static bool Named(ReadOnlySpan<char> path) => path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || ReadOnly(path) && LibArchive.Available;
}

// A place inside an archive as a value: the archive file and the folder (or file) inside it, in the archive's own '/' form.
// Made once from a path by ZipPath.Split / ZipPath.Inside (the only things that look at the disk) and handed down; everything that
// is arithmetic on entry names lives here: joining, the '\' path shown on screen and back, the folder above.
internal readonly record struct ArchiveAddress(string Zip, string Inner)
{
    public static ArchiveAddress Root(string zip) => new(zip, "");

    public bool IsRoot => Inner.Length == 0;

    public bool ReadOnly => ArchiveFormats.ReadOnly(Zip);

    // The path on screen: "C:\a\b.zip\docs\x".
    public string Display => IsRoot ? Zip : Zip + "\\" + Inner.Replace('/', '\\');

    // The folder above (null at the root of the archive).
    public ArchiveAddress? Parent => IsRoot ? null : this with { Inner = Inner.Contains('/') ? Inner[..Inner.LastIndexOf('/')] : "" };

    // The entry name of something below this place: its name, with the folder it is in relative to this place ('\' or '/' separated, or null).
    public string EntryOf(string? folder, string name) =>
        string.Join('/', new[] { Inner, folder?.Replace('\\', '/') ?? "", name }.Where(p => p.Length > 0));

    // A listed item (a search hit has a Folder, an item of a folder none).
    public string EntryOf(Entry e) => EntryOf(e.Folder, e.Name);

    // The path on screen of an entry of this archive (any depth, '/' or '\' separated).
    public string DisplayOf(string entry) => Zip + "\\" + entry.Replace('/', '\\');

    // The entry name of a path on screen that lies below the archive file ("C:\a\b.zip\x\y" -> "x/y").
    public string EntryBelow(string displayPath) => displayPath[(Zip.Length + 1)..].Trim('\\').Replace('\\', '/');

    // "x\y" typed or listed -> "x/y".
    public static string ToEntry(string relative) => relative.Trim('\\').Replace('\\', '/');
}
