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
