using System.Text.RegularExpressions;

namespace Twin;

// None: it leads nowhere (empty, or a place in the text itself). Other: an address of some program (its own scheme).
internal enum LinkKind { None, Web, File, Other }

// Where the address of a link in a Markdown text leads, and how the name of a file is written as one. Pure. Tests: tests/LinkTargetTests.cs.
internal static class LinkTarget
{
    // "www.…" is an address of the web, also without its scheme (asked where links are read: MarkdownStyle).
    public static string Absolute(string address) => address.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + address : address;

    // `note`: the file the link is in (local or online); a relative address counts from its folder. A File's target is a full path of the same kind.
    public static (LinkKind Kind, string Target) Of(string address, string note)
    {
        var a = address.Trim();
        if (a.Length == 0 || a[0] == '#') return (LinkKind.None, "");
        if (Scheme.Match(a) is { Success: true } s)
            switch (s.Groups[1].Value.ToLowerInvariant())
            {
                case "http" or "https" or "mailto" or "tel": return (LinkKind.Web, a);
                case "file": return Uri.TryCreate(a, UriKind.Absolute, out var u) && u.LocalPath.Length > 0 ? (LinkKind.File, u.LocalPath) : (LinkKind.None, "");
                case "onedrive" or "gdrive": return OnlinePath.Parse(Uri.UnescapeDataString(a)) is { } o ? (LinkKind.File, o) : (LinkKind.None, "");
                default: return (LinkKind.Other, a);
            }
        int cut = a.IndexOfAny(['#', '?']);
        var path = Uri.UnescapeDataString(cut < 0 ? a : a[..cut]).Replace('/', '\\');
        if (path.Length == 0) return (LinkKind.None, "");
        try
        {
            if (!OnlinePath.Is(note)) return (LinkKind.File, Path.GetFullPath(path, Path.GetDirectoryName(note)!));
            if (Path.IsPathFullyQualified(path)) return (LinkKind.File, path);
            return OnlinePath.Parse(OnlinePath.Join(path[0] == '\\' ? OnlinePath.RootFor(note) : OnlinePath.Parent(note), path)) is { } full ? (LinkKind.File, full) : (LinkKind.None, "");
        }
        catch (ArgumentException) { return (LinkKind.None, ""); }
    }

    // May the file be looked at (for its thumbnail) without anybody asking for it? A text from somebody else must not make this PC go to a server: another
    // share or an online drive only where the text itself is there.
    public static bool MayShow(string target, string note)
    {
        if (OnlinePath.Is(target) || OnlinePath.Is(note)) return OnlinePath.Is(target) && OnlinePath.Is(note) && OnlinePath.RootFor(target).Equals(OnlinePath.RootFor(note), StringComparison.OrdinalIgnoreCase);
        return !target.StartsWith(@"\\", StringComparison.Ordinal) || string.Equals(Path.GetPathRoot(target), Path.GetPathRoot(note), StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsMedia(string target)
    {
        var e = new Entry();
        e.Rename(OnlinePath.Leaf(target));
        return Media.Is(e);
    }

    // The link to a file beside the text. What would end the address or the words early, or a table's cell, is written otherwise.
    public static string Write(string name)
    {
        var words = name.Replace('[', '(').Replace(']', ')').Replace('`', '\'').Replace('|', '-');
        return $"[{words}]({string.Concat(name.Select(c => c <= ' ' || "()<>[]%#?|\\\"`".Contains(c) ? Uri.HexEscape(c) : c.ToString()))})";
    }

    private static readonly Regex Scheme = new(@"^([A-Za-z][A-Za-z0-9+.\-]+):");      // (two letters or more: "C:" is a drive)
}
