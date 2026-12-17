namespace Twin;

// F7: what the typed name makes. A folder (or whatever was suggested or picked), unless the name ends with exactly a known file type.
internal static class NewName
{
    private static string Ending(string text) => text.LastIndexOf('.') is var d and > 0 ? text[(d + 1)..] : "";
    private static bool Is(NewChoice c, string ext) => !c.IsFolder && c.Ext.Length > 0 && c.Ext.Equals(ext, StringComparison.OrdinalIgnoreCase);

    // picked = what the user chose with Up / Down, or the first suggestion. The name comes with its extension.
    public static (NewChoice Choice, string Name) Decide(string text, NewChoice picked, IReadOnlyList<NewChoice> all)
    {
        text = text.Trim(); var ext = Ending(text);
        if (Is(picked, ext)) return (picked, text);
        if (all.FirstOrDefault(c => Is(c, ext)) is { } exact) return (exact, text);
        if (picked.IsFolder || text.Length == 0) return (picked, text);
        return (picked, ext.Length == 0 || picked.Pack != null ? text.TrimEnd('.') + "." + picked.Ext : text);      // "v1.Release" packed is "v1.Release.zip"; a file may have any other ending
    }

    // The same with the variables of renaming filled in: [D] and [T] are now, [N] is the suggested name, [E] the ending of the picked type
    // and [C] the first number that gives a name not taken yet.
    public static (NewChoice Choice, string Name) Resolve(string text, NewChoice picked, IReadOnlyList<NewChoice> all, string suggested, string folder, Func<string, bool> taken)
    {
        if (!RenameMask.HasVars(text)) return Decide(text, picked, all);
        var e = new Entry { IsDir = picked.IsFolder, Name = suggested, Stem = suggested, Ext = picked.Ext, Time = DateTime.Now };
        (NewChoice Choice, string Name) At(int i) => Decide(RenameMask.Expand(text, e, folder, i), picked, all);
        var first = At(0);
        if (At(1).Name == first.Name) return first;      // no counter
        for (int i = 0; i < 100000; i++) if (At(i) is var r && !taken(r.Name)) return r;
        return first;
    }

    // Shift+F4: the name is typed with its ending, there is no type to pick.
    public static string Plain(string text, string suggested, string folder) =>
        Resolve(text, new NewChoice { IsFolder = true }, Array.Empty<NewChoice>(), suggested, folder, n => Path.Exists(Path.Combine(folder, n))).Name;

    // What is wrong with a resolved name, or null. "a\b" makes folders on the way, but only where the user typed the "\", not a date with "/".
    public static string? Problem(string text, string name)
    {
        static int Steps(string s) => s.Count(c => c is '\\' or '/');
        if (name.Length == 0) return "Empty name";
        return name.IndexOfAny(new[] { ':', '*', '?', '"', '<', '>', '|' }) >= 0 || Steps(name) > Steps(System.Text.RegularExpressions.Regex.Replace(text, @"\[[^\]]*\]", "")) ? "Invalid characters in name" : null;
    }

    // The suggestions for what is typed: the types its ending can become, after what it is now.
    public static List<NewChoice> Suggest(string text, NewChoice now, List<NewChoice> all)
    {
        var ext = Ending(text.Trim());
        if (ext.Length == 0 || Is(now, ext)) return all;
        var m = all.Where(c => c != now && !c.IsFolder && c.Ext.StartsWith(ext, StringComparison.OrdinalIgnoreCase)).ToList();
        return m.Count == 0 ? all : m.Prepend(now).ToList();
    }

    // The typed name for another type: the ending of the old one, or a begun one, makes room ("notes.t" -> "notes.txt").
    public static string As(NewChoice to, string text, NewChoice from)
    {
        var ext = Ending(text); string stem = text;
        if (Is(from, ext) || ext.Length > 0 && !to.IsFolder && to.Ext.StartsWith(ext, StringComparison.OrdinalIgnoreCase)) stem = text[..^(ext.Length + 1)];
        return to.IsFolder ? stem : stem.TrimEnd('.') + "." + to.Ext;
    }
}
