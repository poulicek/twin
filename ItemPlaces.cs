namespace Twin;

// What kind of place an item is in (a folder of the disk, an archive, an online service) and what kind of place a destination is: the one way to ask.
// Made once for an operation (a copy, a paste, a drop) and handed to everything that asks (FileRoute.MayGo callers, Transfer, Transfer.Pack), so the disk
// is looked at once per path, however many rules ask. Only a path with a ".zip" part ever needs the disk (ZipPath.Split). An archive file is an item of its
// folder (Folder); an item inside an archive is Zip. Not shared between operations: the answers are not forgotten while it lives. Tests: tests/ItemPlacesTests.cs.
internal sealed class ItemPlaces
{
    private readonly Func<string, ArchiveAddress?> _inside; private readonly Func<string, PaneLocation> _place;
    private readonly Dictionary<string, ArchiveAddress?> _items = new(StringComparer.Ordinal);      // (an archive may hold names that differ only in case)
    private readonly Dictionary<string, PaneLocation> _places = new(StringComparer.Ordinal);

    public ItemPlaces(Func<string, ArchiveAddress?>? inside = null, Func<string, PaneLocation>? place = null) { _inside = inside ?? ZipPath.Inside; _place = place ?? PaneLocation.Of; }

    // The address of an item inside an archive; null for an online item, an archive file itself and anything else.
    public ArchiveAddress? Inside(string path) => OnlinePath.Is(path) ? null : _items.TryGetValue(path, out var a) ? a : _items[path] = _inside(path);

    public LocationKind KindOf(string path) => OnlinePath.Is(path) ? LocationKind.Online : Inside(path) != null ? LocationKind.Zip : LocationKind.Folder;
    public LocationKind KindOf(OnlineItem item) => KindOf(item.Path);
    public List<LocationKind> KindsOf(IEnumerable<OnlineItem> items) => items.Select(KindOf).ToList();

    // The place a destination is (a folder, an archive and the folder in it, an online folder, This PC).
    public PaneLocation Place(string dir) => _places.TryGetValue(dir, out var l) ? l : _places[dir] = _place(dir);
}
