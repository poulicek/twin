using System.Text.RegularExpressions;

namespace Twin;

// The path rules of the online drives: pure text, no network, no settings.
//   onedrive:\a\b        a folder of the own drive; "onedrive:\" is its root
//   onedrive:\*Name\a    a folder in the drive of another account the user has signed in to ("*" cannot occur in a OneDrive name either)
//   onedrive:\?Name\a    a folder opened from a sharing link ("?" cannot occur in a OneDrive name); "onedrive:\?Name" is a root of its own
//   gdrive:\a\b          a folder of the Google Drive (My Drive) of the first account; "gdrive:\" is its root
//   gdrive:\*Name\a      a folder in the Drive of another account (names are shown without "*", so no name of Drive can look like this). No mounts besides that.
internal static class OnlinePath
{
    public const string Scheme = "onedrive:";
    public const string Root = "onedrive:\\";
    public const string Title = "OneDrive";
    public const string GoogleScheme = "gdrive:";
    public const string GoogleRoot = "gdrive:\\";
    public const string GoogleTitle = "Google Drive";
    private const char SharedMark = '?', AccountMark = '*';

    public static bool IsGoogle(string path) => path.StartsWith(GoogleScheme, StringComparison.OrdinalIgnoreCase);
    public static bool Is(string path) => IsGoogle(path) || path.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase);

    // what the service of this path is called ("OneDrive" for anything that is not an online path)
    public static string TitleOf(string path) => IsGoogle(path) ? GoogleTitle : Title;
    private static string RootIn(string path) => IsGoogle(path) ? GoogleRoot : Root;

    public static string[] Segments(string path) => path[(IsGoogle(path) ? GoogleScheme.Length : Scheme.Length)..].Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);

    // segments -> canonical path (OneDrive)
    public static string Build(IEnumerable<string> segments) => Root + string.Join("\\", segments);

    // "onedrive:\a\b" -> (null, "a/b") (the own drive); "onedrive:\*Name\a" -> ("*Name", "a") (another account's); "onedrive:\?Shared\a" -> ("Shared", "a")
    // "gdrive:\*Name\a" -> ("*Name", "a"); Google Drive has no other mounts
    public static (string? Mount, string Rel) Split(string path)
    {
        var s = Segments(path);
        if (IsGoogle(path)) return s.Length > 0 && s[0].Length > 1 && s[0][0] == AccountMark ? (s[0], string.Join("/", s.Skip(1))) : (null, string.Join("/", s));
        return s.Length > 0 && s[0].Length > 1 && s[0][0] is SharedMark or AccountMark ? (s[0][0] == SharedMark ? s[0][1..] : s[0], string.Join("/", s.Skip(1))) : (null, string.Join("/", s));
    }

    // the root of an account's drive (null = the first account) or of a folder opened from a sharing link
    public static string RootOf(string? mount) => mount == null ? Root : IsAccount(mount) ? Root + mount : Root + SharedMark + mount;
    public static string AccountRoot(string? who) => who == null ? Root : Root + AccountMark + who;
    public static string GoogleAccountRoot(string? who) => who == null ? GoogleRoot : GoogleRoot + AccountMark + who;

    // The root a path belongs to (a folder from a sharing link is a root of its own).
    public static string RootFor(string path) => IsGoogle(path) ? GoogleAccountRoot(AccountName(Split(path).Mount)) : RootOf(Split(path).Mount);

    // A whole drive of one of the user's accounts, not a folder from a link.
    public static bool IsAccount(string? mount) => mount == null || mount[0] == AccountMark;
    public static string? AccountName(string? mount) => mount?.TrimStart(AccountMark);

    // Each root stands on its own: there is nothing above it, not even This PC.
    public static bool IsRoot(string path) => Is(path) && Split(path).Rel.Length == 0;

    public static string Join(string dir, string name) => dir.TrimEnd('\\') + "\\" + name;

    // "" above a root of the own drive
    public static string Parent(string path) => Segments(path) is { Length: > 0 } s ? RootIn(path) + string.Join("\\", s.SkipLast(1)) : "";

    // the last name, also of a local path ("" for the root of the own drive)
    public static string Leaf(string path) => IsGoogle(path) ? (Segments(path).LastOrDefault() ?? "").TrimStart(AccountMark)
        : Is(path) ? (Segments(path).LastOrDefault() ?? "").TrimStart(SharedMark, AccountMark) : Path.GetFileName(path.TrimEnd('\\'));

    // typed text ("onedrive:", "od:/Docs/x", "gdrive:", "gd:/x", ".." allowed) -> canonical path, or null when it is not an online path
    public static string? Parse(string text)
    {
        var s = text.Trim().Trim('"');
        bool google = s.StartsWith(GoogleScheme, StringComparison.OrdinalIgnoreCase) || s.StartsWith("gd:", StringComparison.OrdinalIgnoreCase);
        int skip = s.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase) ? Scheme.Length : s.StartsWith("od:", StringComparison.OrdinalIgnoreCase) ? 3
            : s.StartsWith(GoogleScheme, StringComparison.OrdinalIgnoreCase) ? GoogleScheme.Length : google ? 3 : -1;
        if (skip < 0) return null;
        var stack = new List<string>();
        foreach (var seg in s[skip..].Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (seg == ".") continue;
            if (seg == "..") { if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); continue; }
            stack.Add(seg);
        }
        return (google ? GoogleRoot : Root) + string.Join("\\", stack);
    }

    // the id in a link to a Drive folder (also a file: the client tells it is none)
    //   https://drive.google.com/drive/folders/<id>?usp=sharing   .../drive/u/0/folders/<id>   .../file/d/<id>/view   .../open?id=<id>
    public static string? GoogleLinkId(string text)
    {
        if (!Uri.TryCreate(text.Trim().Trim('"'), UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || !u.Host.Equals("drive.google.com", StringComparison.OrdinalIgnoreCase)) return null;
        var m = Regex.Match(u.AbsolutePath, @"/(?:folders|d)/([\w-]{10,})");
        if (m.Success) return m.Groups[1].Value;
        m = Regex.Match(u.Query, @"[?&]id=([\w-]{10,})");
        return m.Success ? m.Groups[1].Value : null;
    }

    public static bool IsGoogleLink(string text) => GoogleLinkId(text) != null;

    // sharing links of the personal OneDrive (the only ones the consumer sign-in can open) and of Google Drive
    public static bool IsLink(string text) => IsGoogleLink(text) || IsOneDriveLink(text);

    private static bool IsOneDriveLink(string text) =>
        Uri.TryCreate(text.Trim().Trim('"'), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && (u.Host.Equals("1drv.ms", StringComparison.OrdinalIgnoreCase) || u.Host.Equals("onedrive.live.com", StringComparison.OrdinalIgnoreCase));
}
