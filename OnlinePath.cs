namespace Twin;

// The path rules of OneDrive Online: pure text, no network, no settings.
//   onedrive:\a\b        a folder of the own drive; "onedrive:\" is its root
//   onedrive:\?Name\a    a folder opened from a sharing link ("?" cannot occur in a OneDrive name); "onedrive:\?Name" is a root of its own
internal static class OnlinePath
{
    public const string Scheme = "onedrive:";
    public const string Root = "onedrive:\\";
    public const string Title = "OneDrive Online";
    private const char SharedMark = '?';

    public static bool Is(string path) => path.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase);

    public static string[] Segments(string path) => path[Scheme.Length..].Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);

    // segments -> canonical path
    public static string Build(IEnumerable<string> segments) => Root + string.Join("\\", segments);

    // "onedrive:\a\b" -> (null, "a/b") (the own drive); "onedrive:\?Shared\a" -> ("Shared", "a")
    public static (string? Mount, string Rel) Split(string path)
    {
        var s = Segments(path);
        return s.Length > 0 && s[0].Length > 1 && s[0][0] == SharedMark ? (s[0][1..], string.Join("/", s.Skip(1))) : (null, string.Join("/", s));
    }

    // the root of the own drive (null) or of a folder opened from a sharing link
    public static string RootOf(string? mount) => mount == null ? Root : Root + SharedMark + mount;

    // Each root stands on its own: there is nothing above it, not even This PC.
    public static bool IsRoot(string path) => Is(path) && Split(path).Rel.Length == 0;

    public static string Join(string dir, string name) => dir.TrimEnd('\\') + "\\" + name;

    // "" above a root of the own drive
    public static string Parent(string path) => Segments(path) is { Length: > 0 } s ? Build(s.SkipLast(1)) : "";

    // the last name, also of a local path ("" for the root of the own drive)
    public static string Leaf(string path) => Is(path) ? (Segments(path).LastOrDefault() ?? "").TrimStart(SharedMark) : Path.GetFileName(path.TrimEnd('\\'));

    // typed text ("onedrive:", "od:/Docs/x", ".." allowed) -> canonical path, or null when it is not an online path
    public static string? Parse(string text)
    {
        var s = text.Trim().Trim('"');
        int skip = s.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase) ? Scheme.Length : s.StartsWith("od:", StringComparison.OrdinalIgnoreCase) ? 3 : -1;
        if (skip < 0) return null;
        var stack = new List<string>();
        foreach (var seg in s[skip..].Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (seg == ".") continue;
            if (seg == "..") { if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); continue; }
            stack.Add(seg);
        }
        return Build(stack);
    }

    // sharing links of the personal OneDrive (the only ones the consumer sign-in can open)
    public static bool IsLink(string text) =>
        Uri.TryCreate(text.Trim().Trim('"'), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && (u.Host.Equals("1drv.ms", StringComparison.OrdinalIgnoreCase) || u.Host.Equals("onedrive.live.com", StringComparison.OrdinalIgnoreCase));
}
