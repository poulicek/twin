using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Twin;

// One object of a device. Id = what the device calls it (only valid while it is connected). Size -1 = the device does not say.
internal sealed record DeviceItem(string Id, string Name, bool IsDir, long Size = -1, DateTime Time = default, DateTime Created = default, bool Hidden = false);

// The way to the devices (Windows' portable devices: PortableDevices; the tests have their own). Every call blocks; a device that fails throws.
internal interface IDeviceLink
{
    IReadOnlyList<(string Id, string Name)> Present();            // what is connected now, without the sticks and cards that have a drive letter
    IReadOnlyList<DeviceItem> Children(string device, string? parent);      // null = its storages
    Stream Open(string device, DeviceItem file);
    byte[]? Thumbnail(string device, string id);                   // the small picture the device keeps; null = none
    void Drop(string device);                                      // forgets the connection
}

// Cameras, phones and players without a drive letter as places: device:\<device>\<storage>\<folder>. A device knows its objects by ids, a place by names: this is where
// the one becomes the other, and where what a folder holds is remembered. Read-only. Pool threads, but for a drag. Tests: tests/DevicesTests.cs.
internal sealed class Devices(IDeviceLink link, Func<long>? now = null)
{
    public static readonly Devices Shared = new(new PortableDevices());

    public const string ReadOnlyText = "Devices are read-only in Twin";
    private const long Fresh = 2000;      // ms: how long the list of devices is believed (it is asked for every thumbnail)
    private const long LargestPicture = 40L << 20;

    private readonly Func<long> _now = now ?? (() => Environment.TickCount64);
    private readonly ConcurrentDictionary<string, Dictionary<string, DeviceItem>> _folders = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private List<(string Id, string Name)> _present = new(); private long _asked = long.MinValue / 2;

    // ---- which devices there are ------------------------------------------------------------------------------------
    public List<(string Id, string Name)> Present(bool again = false)
    {
        lock (_gate)
        {
            if (!again && _now() - _asked < Fresh) return _present;
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _present = link.Present().OrderBy(d => d.Id, StringComparer.OrdinalIgnoreCase).Select(d => (d.Id, Free(d.Name, "Device", true, used))).ToList();
            _asked = _now();
            return _present;
        }
    }

    public static string PathOf(string name) => OnlinePath.DeviceRoot + name;
    public List<string> Roots() => Present().Select(d => PathOf(d.Name)).ToList();
    public bool Connected(string path) => OnlinePath.DeviceOf(path) is { } name && Find(name, false) != null;
    private string? Find(string name, bool again) => Present(again).FirstOrDefault(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Id;

    // A device came or went (by its id). Returns the place it is or was; null = not known.
    public string? Changed(string id)
    {
        string? name; lock (_gate) name = Named(_present);
        name ??= Named(Present(true));
        lock (_gate) _asked = long.MinValue / 2;
        link.Drop(id);
        if (name == null) return null;
        Forget(PathOf(name));
        return PathOf(name);
        string? Named(List<(string Id, string Name)> all) => all.FirstOrDefault(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase)).Name;
    }

    private void Forget(string root) { foreach (var k in _folders.Keys) if (FileRoute.IntoItself(root, true, k)) _folders.TryRemove(k, out _); }

    // ---- what they hold ---------------------------------------------------------------------------------------------
    public List<Entry> Read(string path, Regex? filter)
    {
        var items = List(path);
        var all = new List<Entry>();
        foreach (var (name, i) in items)
        {
            var e = new Entry { IsDir = i.IsDir, Size = i.IsDir ? -1 : i.Size, Time = i.Time, Created = i.Created, Hidden = i.Hidden };
            e.Rename(name);
            if (filter == null || e.IsDir || filter.IsMatch(e.Name)) all.Add(e);
        }
        return all;
    }

    // Read from the device and remembered; a connection that has gone stale is made once again.
    private Dictionary<string, DeviceItem> List(string path)
    {
        var (device, name) = Device(path);
        var found = Ask(device, name, () => link.Children(device, OnlinePath.IsRoot(path) ? null : Item(path).Id));
        if (found.Count == 0 && OnlinePath.IsRoot(path)) throw Refused(name + " shows no files. A phone has to be unlocked and allow access to them");
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var items = new Dictionary<string, DeviceItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in found) items[Free(i.Name, "Unnamed", i.IsDir, used)] = i;
        return _folders[Key(path)] = items;
    }

    private DeviceItem Item(string path)
    {
        string folder = OnlinePath.Parent(path), leaf = OnlinePath.Leaf(path);
        if (_folders.TryGetValue(Key(folder), out var known) && known.TryGetValue(leaf, out var i) || List(folder).TryGetValue(leaf, out i)) return i;
        throw new OnlineException("Not on the device any more: " + leaf) { Data = { ["status"] = 404 } };
    }

    private static string Key(string path) => path.TrimEnd('\\');

    public Stream Open(string path)
    {
        var (device, name) = Device(path);
        return Ask(device, name, () => link.Open(device, Item(path)));
    }

    public DateTime TimeOf(string path) => Item(path).Time;

    // The device's own small picture. Where a larger one is wanted, or it has none, the picture itself, when it is one .NET can draw and not too large: a cable is no network.
    public byte[]? Thumbnail(string path, int size)
    {
        var (device, name) = Device(path); var item = Item(path);
        bool drawn = Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".jpe" or ".png" or ".gif" or ".bmp" && item.Size is > 0 and <= LargestPicture;
        if (!(drawn && size > 512) && Ask(device, name, () => link.Thumbnail(device, item.Id)) is { Length: > 0 } small) return small;
        if (!drawn) return null;
        using var from = Open(path); using var all = new MemoryStream((int)item.Size);
        from.CopyTo(all);
        return all.ToArray();
    }

    private (string Id, string Name) Device(string path)
    {
        var name = OnlinePath.DeviceOf(path) ?? "";
        return (Find(name, false) ?? Find(name, true) ?? throw Away(name), name);
    }

    private static OnlineException Away(string name) => new((name.Length == 0 ? "The device" : name) + " is not connected", offline: true);
    private static OnlineException Refused(string why) => new(why) { Data = { ["status"] = 403 } };

    private T Ask<T>(string device, string name, Func<T> question)
    {
        for (int i = 0; ; i++)
            try { return question(); }
            catch (Exception ex) when (ex is not (OnlineException or OperationCanceledException))
            {
                link.Drop(device); Forget(PathOf(name));      // (the ids may be others on a new connection)
                if (Find(name, true) == null) throw Away(name);
                if (ex is UnauthorizedAccessException) throw Refused(name + " refused access. Unlock it and allow access to its files");
                if (i > 0) throw new OnlineException($"{name} did not answer: {ex.Message}");      // (not as refused: a search would leave the folder out and an import miss its photos)
            }
    }

    // A name that can stand in a path and on a disk, and only once in its folder.
    internal static string Free(string? name, string otherwise, bool isDir, HashSet<string> used)
    {
        var bad = Path.GetInvalidFileNameChars();
        var clean = string.Concat((name ?? "").Select(c => bad.Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        clean = Transfer.FreeName(clean.Length == 0 ? otherwise : clean, isDir, used.Contains, first: true);
        used.Add(clean);
        return clean;
    }
}

// Where on a device its photos and videos are, for the import: the camera's folder of each storage; without one the storage itself, when they lie in it or one folder below
// (an iPhone). Tests: tests/DevicesTests.cs.
internal static class DeviceMedia
{
    private const int Deepest = 3, MostFolders = 40;

    public static List<string> Find(Func<string, List<Entry>> list, string device)
    {
        var found = new List<string>();
        foreach (var storage in list(device).Where(e => e.IsDir))
        {
            var root = OnlinePath.Join(device, storage.Name); var inside = list(root);
            if (inside.FirstOrDefault(e => e.IsDir && e.Name.Equals("DCIM", StringComparison.OrdinalIgnoreCase)) is { } camera)
            {
                var dcim = OnlinePath.Join(root, camera.Name); int left = MostFolders;
                if (Any(list, list(dcim), dcim, Deepest, ref left)) found.Add(dcim);
            }
            else { int left = MostFolders; if (Any(list, inside, root, 1, ref left)) found.Add(root); }
        }
        return found;
    }

    private static bool Any(Func<string, List<Entry>> list, List<Entry> items, string path, int depth, ref int left)
    {
        if (items.Any(Media.Is)) return true;
        if (depth == 0) return false;
        foreach (var d in items.Where(Enters))
        {
            if (left-- <= 0) return false;
            var below = OnlinePath.Join(path, d.Name); List<Entry> there;
            try { there = list(below); } catch (OnlineException ex) when (!ex.Offline) { continue; }      // (one that is not ours to see)
            if (Any(list, there, below, depth - 1, ref left)) return true;
        }
        return false;
    }

    // ".thumbnails" and the like hold no pictures anybody took.
    public static bool Enters(Entry e) => e.IsDir && !e.Name.StartsWith('.');

    // On all devices that are there; one that does not show its files is left out.
    public static List<string> Find(Devices devices)
    {
        var all = new List<string>();
        foreach (var root in devices.Roots()) try { all.AddRange(Find(p => devices.Read(p, null), root)); } catch (OnlineException) { }
        return all;
    }

    // One that has just come shows its files only once it is unlocked and access is allowed: asked again for a while. null = nothing to import.
    public static async Task<string?> Arrived(Devices devices, string root, int tries = 30, int wait = 2000)
    {
        for (int i = 0; i < tries; i++)
        {
            try { return await Task.Run(() => Find(p => devices.Read(p, null), root)).ConfigureAwait(true) is { Count: > 0 } all ? all[0] : null; }
            catch (OnlineException ex) when (!ex.Offline) { }
            catch (OnlineException) { return null; }
            await Task.Delay(wait);
        }
        return null;
    }
}
