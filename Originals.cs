namespace Twin;

// Taking the originals away: after a move (or a move as ZIP, or a delete) the items leave the place they were in, whatever kind of place it is:
// an online service deletes them (to its bin or trash), an archive drops the entries, a folder on the disk hands them to the Recycle Bin.
// One answer to "what does removing this item mean and what is left when it fails": a failure never throws out of the loop, the item is recorded
// as Kept with a reason and the others go on. The disk is reached through ILocal, so no Windows call is needed to test it. Meant for pool threads.
internal static class Originals
{
    // An item to take away. Entry = it is a name inside an archive (the archive file, the name in it); MovedAlready = a step of the transfer
    // moved it (within one online account), so it is gone and needs no delete.
    public sealed record Item(string Path, bool IsDir, string Name = "", bool MovedAlready = false, (string Zip, string Inner)? Entry = null)
    {
        public string Label => Name.Length > 0 ? Name : OnlinePath.Leaf(Path);
    }

    // What the folders on the disk need (FileCommands: Native, the Recycle Bin and the folder watcher).
    public interface ILocal
    {
        string? Unusable(string path);                     // why Windows cannot work with this path (null = it can); such an original stays
        bool Exists(string path);                          // one that is not there any more is not an original any more
        bool Recycle(IReadOnlyList<string> paths);         // false = stopped, or not all done; may throw
    }

    public sealed class Result
    {
        public List<string> Gone = new();                      // online items that are not there any more (search results there cannot look)
        public List<string> Kept = new();                      // the original is still where it was
        public List<(string Name, string Problem)> Failed = new();
        public List<string> Pending = new();                   // local items nobody was asked to take (no ILocal given)
    }

    // deleting = F8 itself, not the end of a move: only the wording of the reasons differs.
    public static Result Remove(IEnumerable<Item> items, Transfer.ICloud cloud, ILocal? local, IWorkProgress? progress, bool deleting = false)
    {
        var r = new Result(); string still = deleting ? "not deleted: " : "copied, but the original is still there: ";
        var fromZip = new Dictionary<string, List<(string, bool)>>(StringComparer.OrdinalIgnoreCase); var onDisk = new List<Item>();
        foreach (var item in items)
            if (item.Entry is { } e)
            {
                if (!fromZip.TryGetValue(e.Zip, out var l)) fromZip[e.Zip] = l = new();
                l.Add((e.Inner, item.IsDir));
            }
            else if (OnlinePath.Is(item.Path))
                try { if (!item.MovedAlready) cloud.Delete(item.Path); r.Gone.Add(item.Path); }
                catch (Exception ex) { r.Kept.Add(item.Path); r.Failed.Add((item.Label, still + ex.Message)); }
            else onDisk.Add(item);
        foreach (var (zip, entries) in fromZip)
            try { ZipOps.Delete(zip, entries, progress); }
            catch (Exception ex)
            {
                var left = ZipOps.Still(zip, entries);      // stopped on the way: some are out already
                if (left.Count == 0) continue;
                r.Kept.AddRange(left.Select(x => zip + "\\" + x.Name.Replace('/', '\\')));
                r.Failed.Add((Path.GetFileName(zip), (deleting ? "" : "extracted, but ") + $"{left.Count} still in the archive: " + ex.Message));
            }
        if (onDisk.Count == 0) return r;
        if (local == null) { r.Pending.AddRange(onDisk.Select(i => i.Path)); return r; }
        var paths = new List<string>();
        foreach (var i in onDisk)
            if (local.Unusable(i.Path) is { } why) { r.Kept.Add(i.Path); r.Failed.Add((i.Label, still + why)); }
            else if (local.Exists(i.Path)) paths.Add(i.Path);
        if (paths.Count == 0) return r;
        Exception? thrown = null; bool all;
        try { all = local.Recycle(paths); } catch (Exception ex) { all = false; thrown = ex; }
        if (all) return r;
        var kept = paths.Where(local.Exists).ToList(); r.Kept.AddRange(kept);
        if (thrown != null) r.Failed.Add(("Originals", thrown.Message));
        else if (kept.Count > 0) r.Failed.Add(("Originals", deleting ? $"{kept.Count} of them could not be deleted" : $"copied, but {kept.Count} of them could not be removed"));
        return r;
    }
}
