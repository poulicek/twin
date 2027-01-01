namespace Twin;

// A transfer: items copied or moved from one place to another, where at least one side is not a plain folder (folder to folder is the shell's
// job, with its own dialogs). Plan looks at both sides and fixes every path; the caller asks about Clashes; Run carries it out and removes
// the originals of a move only when their copy arrived. No window needed. Everything here is meant for pool threads.
internal sealed class Transfer
{
    // What a transfer needs from OneDrive (the real one is OnlineServices.Cloud; tests have their own).
    public interface ICloud
    {
        List<Entry> List(string dir);
        void Download(OnlineItem item, string localDir, string name);      // a folder with everything below; an existing file is replaced
        void Upload(string local, string dir, string name);
        void Copy(OnlineItem item, string dir, string name, bool move);      // within OneDrive
        void Delete(string path);
    }

    public sealed class Result
    {
        public bool Cancelled;                                  // the user stopped it: what did not arrive is in Left
        public int Renamed;                                     // files that arrived under a numbered name, because another file has theirs (Plan with `sizes`)
        public int Done, Skipped;                               // chosen items of which something arrived; files left out because they exist
        public List<string> Originals = new();                  // local items to put into the Recycle Bin (a move), when Run was given no ILocal to do it
        public List<string> Gone = new();                       // OneDrive items that are not there any more
        public List<(string Name, string Problem)> Failed = new();
        public List<OnlineItem> Left = new();             // what did not arrive
        public List<string> Targets = new();                    // where the chosen items arrived
        public List<string> Kept = new();                       // a move: the copy arrived, but the original is still where it was

        // A stopped transfer: what was only not reached is no problem to tell, the user knows.
        public void ForgetStopped() { if (Cancelled) Failed.RemoveAll(f => f.Problem.EndsWith("Cancelled")); }

        public string Summary(bool move)
        {
            int kept = move ? Math.Min(Kept.Count, Done) : 0;      // (of a merged folder each part counts)
            return (Cancelled && (Left.Count > 0 || kept > 0) ? "Cancelled: " : "") + (kept == 0 ? $"{Done} item(s) {(move ? "moved" : "copied")}" : kept == Done ? $"{Done} item(s) copied, the originals are still there" : $"{Done - kept} item(s) moved, {kept} only copied")
                + (Skipped > 0 ? $", {Skipped} skipped" : "");
        }
    }

    private enum State { Waiting, Arrived, Skipped, Failed }

    // One step: a file, or a folder that does not exist there yet. A folder that does is merged: its Children are the steps.
    private sealed class Node
    {
        public OnlineItem Item; public string Dir = "", Name = ""; public bool Clash, Renamed; public State State; public string Problem = ""; public List<Node>? Children;
        public bool Complete => Children?.All(c => c.Complete) ?? State == State.Arrived;
        public IEnumerable<Node> Steps => Children?.SelectMany(c => c.Steps) ?? new[] { this };
        public IEnumerable<Node> Arrived => Complete ? new[] { this } : Children?.SelectMany(c => c.Arrived) ?? Array.Empty<Node>();      // the largest complete parts
        public void Fail(string problem) { State = State.Failed; Problem = problem; }
    }

    private readonly string _dest; private readonly bool _move; private readonly ICloud _cloud; private readonly PaneLocation _to; private readonly ItemPlaces _places;
    private readonly List<Node> _top;
    private readonly Func<OnlineItem, string>? _names;      // the name an item gets there (copying under another name); null = its own
    private string NameOf(OnlineItem i) => _names?.Invoke(i) ?? OnlinePath.Leaf(i.Path);

    private Transfer(List<OnlineItem> items, string dest, bool move, ICloud cloud, Func<OnlineItem, string>? names, ItemPlaces places, IReadOnlyDictionary<string, long>? sizes)
    {
        _sizes = sizes == null ? null : new(sizes, StringComparer.OrdinalIgnoreCase); _dest = dest; _move = move; _cloud = cloud; _places = places; _to = places.Place(dest); _names = names;
        if (FileRoute.MayGo(places.KindsOf(items), _to.Kind) is { Ok: false } no) throw new IOException(no.Why);      // (the caller asks it before it asks the user for a name)
        _top = Group(items.Where(i => !(FileRoute.AlreadyIn(i.Path, dest) && NameOf(i).Equals(OnlinePath.Leaf(i.Path), StringComparison.OrdinalIgnoreCase))).ToList(), dest, true);      // what is already there stays as it is
    }

    // sizes: "Skip existing" - a file of the same name and size there is left out, one of another size (or of an unknown one) arrives under a numbered name: no clashes. The contents are not
    // compared, reading them would download them. The sizes of the chosen files by their path; null = off.
    // places: what the caller already knows of the items and the destination (one per operation); none = a new one.
    public static Transfer Plan(IEnumerable<OnlineItem> items, string dest, bool move, ICloud? cloud = null, Func<OnlineItem, string>? names = null, ItemPlaces? places = null, IReadOnlyDictionary<string, long>? sizes = null) => new(items.ToList(), dest, move, cloud ?? OnlineServices.Cloud, names, places ?? new(), sizes);
    private readonly Dictionary<string, long>? _sizes;

    // "Copy as ZIP" from any place: what is not a plain item of a folder on the disk (OneDrive, Google Drive, an archive) is first copied into `stage`, a
    // temporary folder the caller owns, then everything becomes one archive at `zip` (never overwriting). Nothing is made when anything did not arrive:
    // it throws (the first problem) or, when the user stopped it, OperationCanceledException.
    public static void Pack(IReadOnlyList<OnlineItem> items, string stage, string zip, ICloud? cloud = null, IWorkProgress? progress = null, ItemPlaces? places = null)
    {
        places ??= new();
        bool OnDisk(OnlineItem i) => places.KindOf(i) == LocationKind.Folder;      // (the place the item is in: an archive file on the disk is a file of a folder)
        var files = items.Where(OnDisk).Select(i => i.Path).ToList();
        if (items.Where(i => !OnDisk(i)).ToList() is { Count: > 0 } other)
        {
            var r = Plan(other, stage, false, cloud, null, places).Run(true, null, progress);
            if (r.Cancelled) throw new OperationCanceledException();
            if (r.Failed.Count > 0) throw new IOException($"{r.Failed[0].Name}: {r.Failed[0].Problem}");
            files.AddRange(r.Targets);
        }
        ZipOps.CreateAt(zip, files, progress);
    }

    public bool Empty => _top.Count == 0;

    // Files that exist there already, relative to the destination.
    public List<string> Clashes => _top.SelectMany(n => n.Steps).Where(n => n.Clash && n.State == State.Waiting).Select(n => Join(n.Dir, n.Name)[(_dest.TrimEnd('\\').Length + 1)..]).ToList();

    // "a.txt" -> "a (2).txt": the first name that is free; first = the name itself may be used when it is free.
    public static string FreeName(string name, bool isDir, Func<string, bool> taken, bool first = false)
    {
        if (first && !taken(name)) return name;
        int dot = isDir ? -1 : name.LastIndexOf('.');
        string stem = dot > 0 ? name[..dot] : name, ext = dot > 0 ? name[dot..] : "";
        for (int i = 2; ; i++) if ($"{stem} ({i}){ext}" is var n && !taken(n)) return n;
    }

    // A file on its way to `target`: next to it, under a name nobody has ("<name>.part" could be somebody's).
    public static string Part(string target) => Path.Combine(Path.GetDirectoryName(target)!, $"twin-{Guid.NewGuid().ToString("N")[..12]}.part");

    // Every item gets its turn; afterwards the first problem is thrown (so that a move keeps the original). Without a connection, or when the user wants to stop, it ends at once.
    public static void Each<T>(IEnumerable<T> items, Func<T, string> name, Action<T> act)
    {
        string? first = null; int problems = 0;
        foreach (var item in items)
            try { act(item); }
            catch (Exception ex) when (ex is not (OnlineException { Offline: true } or OperationCanceledException)) { first ??= name(item) + ": " + ex.Message; problems++; }
        if (first != null) throw new IOException(first + (problems > 1 ? $" (and {problems - 1} more)" : ""));
    }

    // ---- planning ----------------------------------------------------------------------------------------------------
    private static string Join(string dir, string name) => dir.TrimEnd('\\') + "\\" + name;

    // The kind of place an item is in (an archive itself is a file in a folder): ItemPlaces, asked once per item.
    private ArchiveAddress? Inside(OnlineItem item) => _places.Inside(item.Path);
    private LocationKind KindOf(OnlineItem item) => _places.KindOf(item);

    private List<Entry> List(string dir) => OnlinePath.Is(dir) ? _cloud.List(dir) : PaneLocation.Of(dir).List(true, null).Items;

    // Windows cuts dots and spaces at the end of a name: "a." would replace "a" without a question.
    private string NameThere(string name) => _to.Kind == LocationKind.Folder && name.TrimEnd('.', ' ') is { Length: > 0 } n ? n : name;

    private List<Node> Group(List<OnlineItem> items, string dir, bool top = false)
    {
        var there = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        if (items.Count > 0) foreach (var e in List(dir)) there.TryAdd(e.Name, e);
        string Wanted(OnlineItem i) => NameThere(top ? NameOf(i) : OnlinePath.Leaf(i.Path));
        var wanted = items.Select(Wanted).ToHashSet(StringComparer.OrdinalIgnoreCase); var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nodes = new List<Node>();
        foreach (var item in items)
        {
            var name = Wanted(item);
            if (_sizes != null && !item.IsDir)
            {
                long size = _sizes.GetValueOrDefault(item.Path, -1);
                var fate = SkipExisting.Of(name, n => there.ContainsKey(n) || used.Contains(n), n => size >= 0 && !used.Contains(n) && there.TryGetValue(n, out var e) && !e.IsDir && e.Size == size);
                if (!fate.Skip) used.Add(fate.Name);      // (one that is skipped leaves the name to the file that is there)
                nodes.Add(new Node { Item = item, Dir = dir, Name = fate.Name, Renamed = fate.Renamed, State = fate.Skip ? State.Skipped : State.Waiting });
                continue;
            }
            if (used.Contains(name)) name = FreeName(name, item.IsDir, n => there.ContainsKey(n) || wanted.Contains(n) || used.Contains(n));      // two items of one name: both arrive
            used.Add(name);
            var node = new Node { Item = item, Dir = dir, Name = name }; nodes.Add(node);
            if (item.IsDir && (dir.TrimEnd('\\') + "\\").StartsWith(item.Path.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) { node.Fail("a folder cannot go into itself"); continue; }
            if (_to.Kind == LocationKind.Online && item.IsDir && !OnlinePath.Is(item.Path) && new DirectoryInfo(item.Path).LinkTarget != null) { node.Fail("links to folders are not uploaded"); continue; }
            if (!there.TryGetValue(name, out var old)) continue;
            if (old.IsDir != item.IsDir) node.Fail(old.IsDir ? "a folder of this name exists there" : "a file of this name exists there");
            else if (!item.IsDir) node.Clash = true;
            else
            {
                node.Name = old.Name;
                node.Children = Group(List(item.Path).Select(e => { var p = Join(item.Path, e.Name); if (_sizes != null) _sizes[p] = e.Size; return new OnlineItem(p, e.IsDir, e.Time); }).ToList(), Join(dir, old.Name));
            }
        }
        return nodes;
    }

    // ---- carrying out ------------------------------------------------------------------------------------------------
    // overwrite = the answer for all Clashes. Throws only when nothing was changed (an archive takes everything or nothing; also when stopped).
    public Result Run(bool overwrite, Action<string>? say = null, IWorkProgress? progress = null, Originals.ILocal? local = null)
    {
        var steps = _top.SelectMany(n => n.Steps).Where(n => n.State == State.Waiting).ToList();
        if (!overwrite) { foreach (var n in steps.Where(n => n.Clash)) n.State = State.Skipped; steps.RemoveAll(n => n.Clash); }
        if (_to.Archive is { } into) Pack(into, steps, progress);
        else
        {
            foreach (var zip in steps.Where(n => KindOf(n.Item) == LocationKind.Zip).GroupBy(n => Inside(n.Item)!.Value.Zip, StringComparer.OrdinalIgnoreCase)) Unpack(zip.Key, zip.ToList(), progress);
            Online(steps.Where(n => n.State == State.Waiting).ToList(), say, progress);
        }
        var r = new Result { Cancelled = progress?.Cancelled == true, Skipped = _top.Sum(n => n.Steps.Count(s => s.State == State.Skipped)), Renamed = _top.Sum(n => n.Steps.Count(s => s.Renamed && s.State == State.Arrived)) };
        foreach (var n in _top)
        {
            if (n.Complete || n.Steps.Any(s => s.State == State.Arrived)) { r.Done++; r.Targets.Add(Join(n.Dir, n.Name)); }
            foreach (var s in n.Steps.Where(s => s.State != State.Arrived)) { r.Left.Add(s.Item); if (s.State == State.Failed) r.Failed.Add((OnlinePath.Leaf(s.Item.Path), s.Problem)); }
        }
        if (_move) { RemoveOriginals(r, local, progress); r.Cancelled = progress?.Cancelled == true; }
        return r;
    }

    private static void Pack(ArchiveAddress into, List<Node> steps, IWorkProgress? progress)
    {
        if (steps.Count == 0) return;
        ZipOps.Add(into.Zip, steps.Select(n => (n.Item.Path, into.EntryBelow(Join(n.Dir, n.Name)), n.Clash)).ToList(), progress);
        foreach (var n in steps) n.State = State.Arrived;
    }

    private void Unpack(string zip, List<Node> steps, IWorkProgress? progress)
    {
        var answers = ZipOps.Extract(zip, steps.Select(n => (Inside(n.Item)!.Value.Inner, n.Item.IsDir, n.Dir, n.Name)).ToList(), progress);
        for (int i = 0; i < steps.Count; i++) if (answers[i] is { } problem) steps[i].Fail(problem); else steps[i].State = State.Arrived;
    }

    private void Online(List<Node> steps, Action<string>? say, IWorkProgress? progress)
    {
        string? stop = null; int i = 0;
        var at = progress == null ? null : new ItemSteps(progress, steps.Count); using var watched = OnlineTransport.Watch(at);
        foreach (var n in steps)
        {
            if (stop == null && progress?.Cancelled == true) stop = "Cancelled";
            if (stop != null) { n.Fail(stop); continue; }
            at?.Next(!n.Item.IsDir);
            say?.Invoke($"{(_move ? "Moving" : "Copying")} {n.Name}  ({++i}/{steps.Count})");
            try
            {
                if (!OnlinePath.Is(n.Item.Path)) _cloud.Upload(n.Item.Path, n.Dir, n.Name);
                else if (_to.Kind == LocationKind.Online) _cloud.Copy(n.Item, n.Dir, n.Name, _move);
                else _cloud.Download(n.Item, n.Dir, n.Name);
                n.State = State.Arrived;
            }
            catch (Exception ex) { n.Fail(ex.Message); if (ex is OnlineException { Offline: true } or OperationCanceledException) stop = ex.Message; }      // no connection: the others would only fail one by one
        }
    }

    // What a move takes away is Originals' business (one answer for every kind of place); here only which items arrived and what is already done.
    private void RemoveOriginals(Result r, Originals.ILocal? local, IWorkProgress? progress)
    {
        var items = _top.SelectMany(n => n.Arrived).Select(n => new Originals.Item(n.Item.Path, n.Item.IsDir, n.Name,
            MovedAlready: OnlinePath.Is(n.Item.Path) && _to.Kind == LocationKind.Online && n.Children == null,      // a step within OneDrive moved the item itself
            Entry: Inside(n.Item) is { } at ? (at.Zip, at.Inner) : null)).ToList();
        var o = Originals.Remove(items, _cloud, local, progress);
        r.Gone.AddRange(o.Gone); r.Kept.AddRange(o.Kept); r.Failed.AddRange(o.Failed); r.Originals.AddRange(o.Pending);
    }
}
