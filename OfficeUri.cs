using Microsoft.Win32;

namespace Twin;

// Opening an Office document of OneDrive straight from the network: Office's own address scheme ("ms-word:ofe|u|<address>") opens the file where it is, so Office saves
// to OneDrive itself (autosave, co-authoring). Without Office, or for any other file, Twin opens a temporary copy as before.
internal static class OfficeUri
{
    private static readonly Dictionary<string, string> Schemes = new(StringComparer.OrdinalIgnoreCase);

    static OfficeUri()
    {
        foreach (var e in new[] { "doc", "docx", "docm", "dot", "dotx", "dotm" }) Schemes[e] = "ms-word";
        foreach (var e in new[] { "xls", "xlsx", "xlsm", "xlsb", "xlt", "xltx", "xltm" }) Schemes[e] = "ms-excel";
        foreach (var e in new[] { "ppt", "pptx", "pptm", "pps", "ppsx", "ppsm", "pot", "potx", "potm" }) Schemes[e] = "ms-powerpoint";
    }

    // The scheme of the Office program for a file extension (without the dot), or null when it is not an Office document.
    public static string? SchemeOf(string ext) => Schemes.GetValueOrDefault(ext.TrimStart('.'));

    // The address that opens `webUrl` for editing in that program.
    public static string Uri(string scheme, string webUrl) => $"{scheme}:ofe|u|{webUrl}";

    // Is `webUrl` the plain address of the file (".../Documents/Folder/name.docx")? OneDrive often gives a viewer page for Office files instead
    // (".../_layouts/15/Doc.aspx?sourcedoc=..."), which Office does not take as a file to open.
    public static bool IsDirect(string webUrl, string name)
    {
        if (!System.Uri.TryCreate(webUrl, UriKind.Absolute, out var u) || u.Query.Length > 0 || u.AbsolutePath.Contains("/_layouts/", StringComparison.OrdinalIgnoreCase)) return false;
        return System.Uri.UnescapeDataString(u.AbsolutePath).EndsWith("/" + name, StringComparison.OrdinalIgnoreCase);
    }

    // The address of a file of a personal OneDrive: "https://d.docs.live.net/<drive id>/<path in the drive>". `parentPath` is Graph's parentReference.path
    // ("/drive/root:/Documents/Music" or "/drives/<id>/root:"); null when it is not one.
    public static string? Personal(string driveId, string parentPath, string name)
    {
        int r = parentPath.IndexOf("root:", StringComparison.OrdinalIgnoreCase);
        if (driveId.Length == 0 || r < 0 || name.Length == 0) return null;
        var segs = System.Uri.UnescapeDataString(parentPath[(r + 5)..]).Split('/', StringSplitOptions.RemoveEmptyEntries).Append(name);
        return "https://d.docs.live.net/" + driveId + "/" + string.Join("/", segs.Select(System.Uri.EscapeDataString));
    }

    // The plain address of a file from the address of the folder it is in.
    public static string InFolder(string folderWebUrl, string name) => folderWebUrl.TrimEnd('/') + "/" + System.Uri.EscapeDataString(name);

    // Is a program registered for the scheme (Office is installed)?
    public static bool Installed(string scheme)
    {
        try { using var k = Registry.ClassesRoot.OpenSubKey(scheme); return k?.GetValue("URL Protocol") != null; }
        catch { return false; }
    }
}
