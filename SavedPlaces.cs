namespace Twin;

// The places the user has saved: home (Ctrl+;), the hot paths (Ctrl+1..9) and the favorites (Ctrl+Shift+1..9), of every kind a panel can show.
// A saved place stays what it is when it cannot be reached at the moment (a drive is unplugged): it keeps its number and is only shown as missing.
// A favorite whose folder is gone from a drive that is there is removed when the favorites are listed (the ones after it move up).
internal sealed class SavedPlaces(Settings s)
{
    public sealed record Favorite(int Number, string Path, string Name, bool There, bool IsFile = false);      // Number: 1 = the first one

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

    public bool IsFile(string path) => In(s.FavoriteFiles, path);

    // The view a favorite opens in.
    public PanelView ViewOf(string path) => In(s.FavoriteNotes, path) ? PanelView.Notes : In(s.FavoriteTiles, path) ? PanelView.Tiles : PanelView.List;
    private static bool In(List<string> paths, string path) => paths.Any(p => PaneLocation.Same(p, path));
    private static void Mark(Settings x, string path, PanelView view)
    {
        foreach (var (list, its) in new[] { (x.FavoriteTiles, PanelView.Tiles), (x.FavoriteNotes, PanelView.Notes) })
        { list.RemoveAll(p => PaneLocation.Same(p, path)); if (view == its) list.Add(path); }
    }
    public void SetView(string path, PanelView view) { if (IsFavorite(path) && ViewOf(path) != view) s.Change(x => Mark(x, path, view)); }

    // Returns its number.
    public int Add(string path, string? name, PanelView view = PanelView.List, bool file = false)
    {
        s.Change(x => { if (IndexOf(x, path) < 0) x.Favorites.Add(path); if (name is { Length: > 0 }) x.FavoriteNames[path] = name; Mark(x, path, view); x.FavoriteFiles.RemoveAll(p => PaneLocation.Same(p, path)); if (file) x.FavoriteFiles.Add(path); });
        return IndexOf(s, path) + 1;
    }

    // What was copied, pasted, dropped or picked (Ctrl+D) to be a favorite. Left out: what is one already, a preset folder, and a temporary copy (what
    // Copy in an archive puts on the clipboard: it is gone soon). Number: of the last one added; Why: said instead of the count.
    public (int Added, int Number, string? Why) AddAll(IReadOnlyList<(string Path, bool IsDir)> items, Func<string, bool> preset, TempCopies temp, string? name = null, PanelView view = PanelView.List)
    {
        int number = 0; var offer = Offer(items, preset, temp);
        foreach (var (path, isDir) in offer.New) number = Add(path, name, view, !isDir);
        return (offer.New.Count, number, offer.Why);
    }

    // What Ctrl+D (and its row in the places menu) would do with these: favorites all of them = take them out, else add those that can be one; Why: what kept one out.
    public readonly record struct Offered(bool Remove, List<(string Path, bool IsDir)> New, string? Why) { public bool Any => Remove || New.Count > 0; }
    public Offered Offer(IReadOnlyList<(string Path, bool IsDir)> items, Func<string, bool> preset, TempCopies temp)
    {
        if (items.Count > 0 && items.All(i => IsFavorite(i.Path))) return new(true, [], null);
        var add = new List<(string Path, bool IsDir)>(); string? why = null;
        foreach (var (path, isDir) in items)
            if (isDir && preset(path)) why = "A preset folder already has its own shortcut";
            else if (temp.Holds(path)) why = "A temporary copy cannot be a favorite";
            else if (!IsFavorite(path) && !add.Any(a => PaneLocation.Same(a.Path, path))) add.Add((path, isDir));
        return new(false, add, why);
    }

    public void Rename(string path, string name) => s.Change(x => { if (IndexOf(x, path) is var i and >= 0) x.FavoriteNames[x.Favorites[i]] = name; });

    public void Remove(string path) => s.Change(x => { if (IndexOf(x, path) is var i and >= 0) { Mark(x, x.Favorites[i], PanelView.List); x.FavoriteNames.Remove(x.Favorites[i]); x.JumpHidden.RemoveAll(p => PaneLocation.Same(p, x.Favorites[i])); x.FavoriteFiles.RemoveAll(p => PaneLocation.Same(p, x.Favorites[i])); x.Favorites.RemoveAt(i); } });

    // Surely deleted: the drive answers and the folder (or the archive it is in) is not there. An online place is never asked.
    private static bool Gone(string path)
    {
        if (OnlinePath.Is(path) || Path.GetPathRoot(path) is not { Length: > 0 } root || !Directory.Exists(root)) return false;
        if (ZipPath.Split(path) != null) return false;      // (a folder inside an archive that is there; not found inside shows as dimmed)
        try { File.GetAttributes(path); return false; }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return true; }
    }

    public List<Favorite> Favorites()
    {
        var all = s.Favorites.ToList();
        foreach (var (path, gone) in all.Zip(Promptly.Ask(all, Gone, late: false, failed: false))) if (gone) Remove(path);
        var paths = s.Favorites.ToList(); var there = There(paths);
        return paths.Select((p, i) => new Favorite(i + 1, p, NameOf(p), there[i], IsFile(p))).ToList();
    }

    private string NameOf(string path) => s.FavoriteNames.GetValueOrDefault(path) is { Length: > 0 } given ? given : Places.NameOf(path);

    // For the jump list of the taskbar button (JumpRow): without those the user took off it, and without asking whether they are there.
    public List<Favorite> ForJumpList() => s.Favorites.Select((p, i) => new Favorite(i + 1, p, NameOf(p), true, IsFile(p))).Where(f => !In(s.JumpHidden, f.Path)).ToList();
    public void HideFromJumpList(List<string> paths) => s.Change(x => x.JumpHidden.AddRange(paths.Where(p => !In(x.JumpHidden, p))));
    public string JumpListState => string.Join('\n', s.Favorites.Select(p => $"{p}|{s.FavoriteNames.GetValueOrDefault(p)}|{IsFile(p)}|{In(s.JumpHidden, p)}"));      // (changes when the list does)

    // Which of them can be opened. A drive that does not answer within a moment counts as there: opening it will tell.
    public static bool[] There(IReadOnlyList<string> paths, Func<string, bool>? exists = null) => Promptly.Ask(paths, exists ?? Exists, late: true, failed: false);

    public static bool Exists(string path) => OnlinePath.Is(path) ? OnlineServices.Of(path).KnownMount(path) : PaneLocation.Exists(path) || File.Exists(path) || ZipPath.Split(path) is { Inner.Length: > 0 } z && ZipOps.Kind(z.Zip, z.Inner) == 'f';
}
