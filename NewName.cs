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

    // The same with the variables of renaming filled in: [D] and [T] are now, [Name] is the suggested name, [E] the ending of the picked type
    // and [C] the first number that gives a name not taken yet. `now` is the clock, read once by the caller (it defaults to the real one).
    public static (NewChoice Choice, string Name) Resolve(string text, NewChoice picked, IReadOnlyList<NewChoice> all, string suggested, string folder, Func<string, bool> taken, DateTime? now = null)
    {
        if (!RenameMask.HasVars(text)) return Decide(text, picked, all);
        var e = new Entry { IsDir = picked.IsFolder, Name = suggested, Stem = suggested, Ext = picked.Ext, Time = now ?? DateTime.Now };
        (NewChoice Choice, string Name) At(int i) => Decide(RenameMask.Expand(text, e, folder, i, now), picked, all);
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

// A name typed with variables for a new item, remembered (settings.json): F7 offers the most used ones first, folders and files apart.
internal sealed class NamePattern
{
    public string Text { get; set; } = "";
    public int Uses { get; set; }
    public DateTime Last { get; set; }
}

internal static class NamePatterns
{
    public const int Shown = 3, Kept = 20;
    private const string Name = "[Name]";

    public static void Forget(List<NamePattern> l, string text) => l.RemoveAll(x => x.Text.Equals(text, StringComparison.OrdinalIgnoreCase));

    public static List<string> Top(IEnumerable<NamePattern> l) => l.OrderByDescending(p => p.Uses).ThenByDescending(p => p.Last).Take(Shown).Select(p => p.Text).ToList();

    public static void Record(List<NamePattern> l, string text, DateTime now)
    {
        var p = l.FirstOrDefault(x => x.Text.Equals(text, StringComparison.OrdinalIgnoreCase));
        if (p == null) l.Add(p = new NamePattern());
        p.Text = text; p.Uses++; p.Last = now;
        foreach (var old in l.OrderByDescending(x => x.Uses).ThenByDescending(x => x.Last).Skip(Kept).ToList()) l.Remove(old);
    }

    // Whether the text has a real variable ("[live]" is only text).
    public static bool HasVars(string text) =>
        System.Text.RegularExpressions.Regex.Matches(text, @"\[([^\]\[]*)\]").Any(m => m.Groups[1].Value.Split(':')[0].ToUpperInvariant() is "NAME" or "N" or "E" or "F" or "C" or "D" or "DC" or "T" or "NOW");

    // What the typed name was as a pattern (spaces count, also at the ends): the picked one while what stands around its [Name] is still there (an own name was typed
    // over it), else the text itself when it has variables; null = nothing to remember.
    public static string? Of(string typed, string? picked)
    {
        if (picked != null)
        {
            int i = picked.IndexOf(Name, StringComparison.OrdinalIgnoreCase);
            if (i < 0 ? typed.Equals(picked, StringComparison.OrdinalIgnoreCase)
                      : typed.Length >= picked.Length - Name.Length && typed.StartsWith(picked[..i], StringComparison.OrdinalIgnoreCase) && typed.EndsWith(picked[(i + Name.Length)..], StringComparison.OrdinalIgnoreCase)) return picked;
        }
        return HasVars(typed) ? typed : null;
    }

    // What renaming (EditSession) and F5 / F6 (TransferSession) share of the typing: the variables an open "[" offers, walking a list round, putting a variable in,
    // the remembered names as rows and what is worth remembering of what was typed.

    // The caret sits in an open "[...": where it begins (-1 = none) and the variables of `all` that start with what is typed of it.
    public static (int Token, List<RenameMask.Var> Vars) OpenVars(string text, int caret, IEnumerable<RenameMask.Var> all)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        int lb = caret > 0 ? text.LastIndexOf('[', caret - 1) : -1;
        if (lb < 0 || text.AsSpan(lb, caret - lb).Contains(']')) return (-1, new());
        string typed = text.Substring(lb, caret - lb);
        return (lb, all.Where(v => v.Token.StartsWith(typed, StringComparison.OrdinalIgnoreCase)).ToList());
    }

    // The next (Down) or previous (Up) of `n` entries, round; from nothing selected Down gives the first and Up the last.
    public static int Cycle(int sel, int n, bool down) => down ? (sel + 1) % n : (sel <= 0 ? n - 1 : sel - 1);

    // The text with the variable put where the open "[..." began; the caret goes after it.
    public static (string Text, int Caret) InsertVar(string text, int caret, int token, string tok)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        return (text[..token] + tok + text[caret..], token + tok.Length);
    }

    // One row of remembered names: what is shown and the remembered texts it stands for (the same one for folders and files is one row).
    public sealed record Row(string Show, List<(string Text, bool Folder)> From);

    // Folders first, then files. forRename: as they read for renaming (the item keeps its extension); else the folders as they are.
    public static List<Row> Rows(IEnumerable<string> folders, IEnumerable<string> files, bool forRename)
    {
        var l = new List<Row>();
        void Add(string show, string text, bool folder)
        {
            if (l.FirstOrDefault(x => x.Show.Equals(show, StringComparison.OrdinalIgnoreCase)) is { } same) same.From.Add((text, folder));
            else l.Add(new(show, new() { (text, folder) }));
        }
        foreach (var t in folders) Add(forRename ? ForRename(t) : t, t, true);
        if (forRename) foreach (var t in files) Add(ForRename(t), t, false);
        return l;
    }

    // What was typed for a name that keeps its item's extension, as a pattern to remember (null = nothing): without the extension, never "[Name]" alone.
    public static string? Worth(string typed, string? picked) =>
        Of(typed, picked) is { } p && Strip(p) is { Length: > 0 } s && !IsName(s) ? s : null;

    // "[Name]" alone (with or without the ending) changes nothing: not worth remembering as a suggestion. Give it the stripped pattern.
    public static bool IsName(string pattern) => Strip(pattern).Trim() is var s && (s.Equals(Name, StringComparison.OrdinalIgnoreCase) || s.Equals("[N]", StringComparison.OrdinalIgnoreCase));

    // The ending of a pattern (".txt", ".[E]") is the type of what it names, not part of the pattern for renaming: the item keeps its own.
    private static readonly System.Text.RegularExpressions.Regex EndingRx = new(@"\.(?:\[E(?::[^\]]*)?\]|(?=[A-Za-z0-9]*[A-Za-z])[A-Za-z0-9]{1,5})$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    public static string Strip(string pattern) => EndingRx.Replace(pattern, "");
    public static string ForRename(string pattern) => pattern.Contains("[E", StringComparison.OrdinalIgnoreCase) ? pattern : Strip(pattern) + ".[E]";

    // What is selected once a pattern is picked: its [Name], to be typed over; without one the caret goes before the extension.
    public static (int Start, int Length) Selection(string text, bool folder)
    {
        int i = text.IndexOf(Name, StringComparison.OrdinalIgnoreCase);
        if (i >= 0) return (i, Name.Length);
        int dot = folder ? -1 : text.LastIndexOf('.');
        return (dot > 0 && !text[dot..].Contains(']') ? dot : text.Length, 0);
    }

    // A file pattern keeps the ending of its type ("[Name] [D]" made a text file: "[Name] [D].txt"), so picking it picks the type too.
    public static string ForFile(string pattern, NewChoice type, IReadOnlyList<NewChoice> all)
    {
        var p = System.Text.RegularExpressions.Regex.Replace(pattern, @"\.\[E(:[^\]]*)?\]$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return NewName.Decide(p, type, all).Name == p.Trim() ? p : p.TrimEnd('.') + "." + type.Ext;      // (Decide trims)
    }
}
