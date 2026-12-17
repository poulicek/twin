namespace Twin;

// Renaming items on disk, each within its own folder (search results can come from several): checked first, then all or nothing.
// When one cannot be renamed (open in a program), those already done get their old names back.
internal static class Renaming
{
    public readonly record struct Item(string Path, bool IsDir, string New)
    {
        public string Name => System.IO.Path.GetFileName(Path);
        public string Folder => System.IO.Path.GetDirectoryName(Path)!;
        public string Target => System.IO.Path.Combine(Folder, New);
    }

    // The first problem with the new names, or null.
    // exists: is this full path taken (default: on disk; OneDrive passes what its listing shows)
    public static string? Problem(IReadOnlyList<Item> items, Func<string, bool>? exists = null)
    {
        exists ??= System.IO.Path.Exists;
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var now = items.Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var i in items)
        {
            if (i.New.Length == 0) return $"Empty name for \"{i.Name}\"";
            if (i.New.IndexOfAny(invalid) >= 0) return $"Invalid characters in \"{i.New}\"";
            if (!targets.Add(i.Target)) return $"\"{i.New}\" would be used twice";
            if (!now.Contains(i.Target) && exists(i.Target)) return $"\"{i.New}\" already exists";
        }
        return null;
    }

    // move: carries out one rename (default: on disk; OneDrive renames the item on the server)
    public static void Run(IReadOnlyList<Item> items, Action<string, string, bool>? move = null)
    {
        move ??= (from, to, isDir) => { if (isDir) Directory.Move(from, to); else File.Move(from, to); };
        var done = new List<(string From, string To, bool IsDir)>();
        void Move(string from, string to, bool isDir) { move(from, to, isDir); done.Add((from, to, isDir)); }
        string last = "";
        try
        {
            // the deepest folders first: renaming a folder changes the paths of everything in it
            foreach (var folder in items.Where(i => i.New != i.Name).GroupBy(i => i.Folder, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Key.Length))
            {
                var names = folder.Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                bool swap = folder.Any(i => names.Contains(i.New) && !i.New.Equals(i.Name, StringComparison.OrdinalIgnoreCase));      // a new name is still taken by another of them: through temporary names
                var from = new List<(string Path, Item Item)>();
                foreach (var i in folder)
                {
                    last = i.Name;
                    if (!swap) { Move(i.Path, i.Target, i.IsDir); continue; }
                    var temp = System.IO.Path.Combine(i.Folder, Guid.NewGuid().ToString("N") + ".twin-rename");
                    Move(i.Path, temp, i.IsDir); from.Add((temp, i));
                }
                foreach (var (temp, i) in from) { last = i.Name; Move(temp, i.Target, i.IsDir); }
            }
        }
        catch (Exception ex)
        {
            var stuck = new List<string>();
            foreach (var (from, to, isDir) in Enumerable.Reverse(done))
                try { move(to, from, isDir); } catch { stuck.Add(System.IO.Path.GetFileName(to)); }
            throw new IOException($"{(stuck.Count == 0 ? "Nothing was renamed" : "Could not undo " + string.Join(", ", stuck))} - {last}: {ex.Message}");
        }
    }
}
