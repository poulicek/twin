namespace Twin;

// The places the user has saved: home (Ctrl+;), the hot paths (Ctrl+1..9) and the favorites (Ctrl+Shift+1..9), of every kind a panel can show.
// A saved place stays what it is when it cannot be reached at the moment (a drive is unplugged): it keeps its number and is only shown as missing.
internal sealed class SavedPlaces(Settings s)
{
    public sealed record Favorite(int Number, string Path, string Name, bool There);      // Number: 1 = the first one

    // ---- home: the folder the user marked, else the user folder ----
    public string Home => s.HomePath ?? Places.Home;
    public bool OwnHome => s.HomePath != null;
    public bool IsHome(string path) => PaneLocation.Same(path, Home);
    public void SetHome(string? path) => s.Change(x => x.HomePath = path);

    // ---- hot paths: what the user put on the number, else the system folder there ----
    public string? Hot(int n) => s.HotPaths.TryGetValue(n.ToString(), out var p) ? p : Places.Quick() is var q && n >= 1 && n <= q.Count ? q[n - 1].Path : null;
    public bool OwnHot(int n) => s.HotPaths.ContainsKey(n.ToString());
    public void SetHot(int n, string path) => s.Change(x => x.HotPaths[n.ToString()] = path);

    // ---- favorites ----
    public string? FavoriteAt(int n) => n >= 1 && n <= s.Favorites.Count ? s.Favorites[n - 1] : null;
    private static int IndexOf(Settings x, string path) => x.Favorites.FindIndex(f => PaneLocation.Same(f, path));
    public bool IsFavorite(string path) => IndexOf(s, path) >= 0;

    // The view a favorite opens in: tiles or the list.
    public bool InTiles(string path) => s.FavoriteTiles.Any(t => PaneLocation.Same(t, path));
    private static void Mark(Settings x, string path, bool tiles) { x.FavoriteTiles.RemoveAll(t => PaneLocation.Same(t, path)); if (tiles) x.FavoriteTiles.Add(path); }
    public void SetTiles(string path, bool tiles) { if (IsFavorite(path) && InTiles(path) != tiles) s.Change(x => Mark(x, path, tiles)); }

    // Returns its number.
    public int Add(string path, string? name, bool tiles = false)
    {
        s.Change(x => { if (IndexOf(x, path) < 0) x.Favorites.Add(path); if (name is { Length: > 0 }) x.FavoriteNames[path] = name; Mark(x, path, tiles); });
        return IndexOf(s, path) + 1;
    }

    public void Remove(string path) => s.Change(x => { if (IndexOf(x, path) is var i and >= 0) { Mark(x, x.Favorites[i], false); x.FavoriteNames.Remove(x.Favorites[i]); x.Favorites.RemoveAt(i); } });

    public List<Favorite> Favorites()
    {
        var paths = s.Favorites.ToList(); var there = There(paths);
        return paths.Select((p, i) => new Favorite(i + 1, p, Places.NameOf(p), there[i])).ToList();
    }

    // Which of them can be opened. A drive that does not answer within a moment counts as there: opening it will tell.
    public static bool[] There(IReadOnlyList<string> paths, Func<string, bool>? exists = null) => Promptly.Ask(paths, exists ?? Exists, late: true, failed: false);

    public static bool Exists(string path) => OnlinePath.Is(path) ? OnlineServices.Of(path).KnownMount(path) : PaneLocation.Exists(path);
}
