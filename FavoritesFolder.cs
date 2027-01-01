namespace Twin;

// The favorites shown as a folder (`favorites:\`, Ctrl+Shift+O): one row for each, in the order of their keys. A row only points to its folder or file (`Entry.Target`,
// which PaneView.PathOf gives), so changing the list (rename, delete, adding by copy / paste / drop) never touches them. No window, no disk.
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
            var name = Transfer.FreeName(f.Name, true, used.Contains, first: true);
            used.Add(name);
            var e = new Entry { IsDir = !f.IsFile, Name = name, Stem = name, Target = f.Path, Number = f.Number, Hidden = !f.There };      // (dim: cannot be reached now)
            if (f.IsFile)      // the type is the target's, whatever the favorite is called
            {
                var ext = Path.GetExtension(f.Path);
                e.Ext = ext.TrimStart('.');      // (no size: the target is not read)
                if (ext.Length > 0 && name.Length > ext.Length && name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) e.Stem = name[..^ext.Length];
            }
            list.Add(e);
        }
        return list;
    }

    // What Ctrl+D works on: the marked items, else the one under the cursor; none = the folder that is shown (on "..", or nothing to point at).
    public static List<Entry> Aim(Entry? cursor, List<Entry> marked) =>
        marked.Count > 0 ? marked : cursor is { IsUp: false, IsNew: false, IsAdd: false } ? new() { cursor } : new();
}
