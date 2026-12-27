namespace Twin;

// The favorites shown as a folder (`favorites:\`, Ctrl+Shift+O): one row for each, in the order of their keys. A row only points to its folder (`Entry.Target`,
// which PaneView.PathOf gives), so changing the list (rename, delete, adding by copy / paste / drop) never touches the folders. No window, no disk.
// Tests: tests/FavoritesFolderTests.cs.
internal static class FavoritesFolder
{
    public const string Root = @"favorites:\";
    public const string Name = "Favorites";

    public static bool Is(string path) => path.TrimEnd('\\').Equals("favorites:", StringComparison.OrdinalIgnoreCase);

    // What can be typed in the address bar for it.
    public static bool Typed(string text) => Is(text) || text.Equals(Name, StringComparison.OrdinalIgnoreCase);

    // Names are what a list knows its items by, so two favorites with one name are told apart: "docs", "docs (2)".
    public static List<Entry> Entries(IEnumerable<SavedPlaces.Favorite> favorites)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var list = new List<Entry>();
        foreach (var f in favorites)
        {
            var name = f.Name;
            for (int i = 2; !used.Add(name); i++) name = $"{f.Name} ({i})";
            list.Add(new Entry { IsDir = true, Name = name, Stem = name, Target = f.Path, Number = f.Number, Hidden = !f.There });      // (dim: cannot be reached now)
        }
        return list;
    }

    // What can become a favorite: a folder, or an archive, which opens as one.
    public static bool Takes(string path, bool isDir) => isDir || ArchiveFormats.Named(Path.GetFileName(path.TrimEnd('\\')));
}
