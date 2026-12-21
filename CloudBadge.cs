using System.IO.Enumeration;

namespace Twin;

// The OneDrive / Files On-Demand badge of an item: the rule from its flags, and the answer for a folder (which carries no usable flag) from a background scan, cached.
internal static class CloudRule
{
    public const int RecallOnOpen = 0x40000, Pinned = 0x80000, RecallOnData = 0x400000;

    // online = the place is an online service (nothing of it is on this device); synced = the place is inside a synced OneDrive folder;
    // folder = what a folder of such a place is (asked only then; the scan runs in the background and answers None until it is known); syncing = OneDrive is transferring the item (beats Local / Pinned).
    public static Cloud Of(bool isUp, bool isDrive, bool isDir, int attr, bool online, bool synced, Func<Cloud> folder, Func<bool>? syncing = null)
    {
        if (isUp || isDrive) return Cloud.None;
        if (online) return Cloud.Online;
        if ((attr & (RecallOnData | RecallOnOpen)) != 0) return Cloud.Online;
        if ((attr & Pinned) != 0) return synced && syncing?.Invoke() == true ? Cloud.Syncing : Cloud.Pinned;
        if (!synced) return Cloud.None;
        if (syncing?.Invoke() == true) return Cloud.Syncing;
        return isDir ? folder() : Cloud.Local;
    }
}

internal interface IDirScan { Cloud Scan(string folder); }      // Online when any file of the folder's first level must be downloaded, else Local

internal sealed class DiskDirScan : IDirScan
{
    public Cloud Scan(string folder)
    {
        try
        {
            var opt = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false, AttributesToSkip = 0, ReturnSpecialDirectories = false };
            foreach (var a in new FileSystemEnumerable<int>(folder, (ref FileSystemEntry fe) => (int)fe.Attributes, opt))
                if ((a & 0x10) == 0 && (a & (CloudRule.RecallOnData | CloudRule.RecallOnOpen)) != 0) return Cloud.Online;
        }
        catch { }
        return Cloud.Local;
    }
}

// Answers per folder path and generation (a generation = one listing of the panel). A value of an older generation is still given while the folder is scanned again,
// so the badge does not flicker; its answer is stored with the generation it was asked in. `run` starts a scan off the UI thread, `post` brings its answer back to it;
// `changed` is called when a stored answer differs from the one before (or was new).
internal sealed class DirCloudCache
{
    private readonly IDirScan _scan; private readonly Action<Action> _run, _post; private readonly Action _changed;
    private readonly Dictionary<string, (Cloud C, int Gen)> _known = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _busy = new(StringComparer.OrdinalIgnoreCase);

    public DirCloudCache(IDirScan scan, Action<Action> run, Action<Action> post, Action changed) { _scan = scan; _run = run; _post = post; _changed = changed; }

    public int Count => _known.Count;

    public Cloud Get(string folder, int gen)
    {
        bool have = _known.TryGetValue(folder, out var v);
        if ((!have || v.Gen != gen) && _busy.Add(folder))
            _run(() =>
            {
                var c = _scan.Scan(folder);
                _post(() =>
                {
                    _busy.Remove(folder);
                    bool same = _known.TryGetValue(folder, out var o) && o.C == c;
                    _known[folder] = (c, gen);
                    if (!same) _changed();
                });
            });
        return have ? v.C : Cloud.None;
    }

    // What was seen of older places is kept for a quick return, but not without end.
    public void Trim(int gen, int above)
    {
        if (_known.Count > above) foreach (var k in _known.Where(d => d.Value.Gen < gen - 1).Select(d => d.Key).ToList()) _known.Remove(k);
    }
}
