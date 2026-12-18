using Microsoft.Win32;

namespace Twin;

// The file types of Explorer's "New" menu: every extension that registers a ShellNew entry (NullFile = empty file,
// FileName = copy of a template, Data = literal bytes). Built once in the background, cached.
internal sealed class NewType
{
    public string Ext = "", Desc = "";
    public byte[]? Data;
    public string? Template;
    public Bitmap? Icon;

    public void Create(string path)
    {
        if (Template != null) File.Copy(Template, path, false);
        else if (Data != null) File.WriteAllBytes(path, Data);
        else File.Create(path).Dispose();
    }
}

internal static class ShellNew
{
    private static List<NewType>? _items;
    private static readonly object Gate = new();

    public static void Prefetch() => Task.Run(() => { try { Items(); } catch { } });

    public static List<NewType> Items()
    {
        lock (Gate) return _items ??= Build();
    }

    private static RegistryKey? Find(RegistryKey cr, RegistryKey ext)
    {
        if (ext.OpenSubKey("ShellNew") is { } direct) return direct;
        if (ext.GetValue("") is string progid && progid.Length > 0 && cr.OpenSubKey(progid + "\\ShellNew") is { } viaProg) return viaProg;
        foreach (var s in ext.GetSubKeyNames())
            if (ext.OpenSubKey(s + "\\ShellNew") is { } sub) return sub;
        return null;
    }

    private static string? ResolveTemplate(string name)
    {
        var dirs = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "ShellNew"),
            Environment.GetFolderPath(Environment.SpecialFolder.Templates),
        };
        var expanded = Environment.ExpandEnvironmentVariables(name);
        if (Path.IsPathRooted(expanded)) return File.Exists(expanded) ? expanded : null;
        foreach (var d in dirs) { var p = Path.Combine(d, expanded); if (File.Exists(p)) return p; }
        return null;
    }

    private static List<NewType> Build()
    {
        var list = new List<NewType>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".lnk", ".library-ms", ".bfc", ".contact", ".group" };
        using var cr = Registry.ClassesRoot;
        foreach (var name in cr.GetSubKeyNames())
        {
            if (name.Length < 2 || name[0] != '.' || skip.Contains(name)) continue;
            try
            {
                using var k = cr.OpenSubKey(name);
                if (k == null) continue;
                using var sn = Find(cr, k);
                if (sn == null) continue;
                var vals = sn.GetValueNames();
                var t = new NewType { Ext = name.TrimStart('.') };
                if (vals.Contains("FileName", StringComparer.OrdinalIgnoreCase))
                {
                    t.Template = ResolveTemplate(sn.GetValue("FileName") as string ?? "");
                    if (t.Template == null && !vals.Contains("NullFile", StringComparer.OrdinalIgnoreCase)) continue;
                }
                else if (vals.Contains("Data", StringComparer.OrdinalIgnoreCase))
                    t.Data = sn.GetValue("Data") is byte[] b ? b : System.Text.Encoding.UTF8.GetBytes(sn.GetValue("Data") as string ?? "");
                else if (!vals.Contains("NullFile", StringComparer.OrdinalIgnoreCase)) continue;
                var (type, icon) = ShellIcons.ForExt(t.Ext);
                if (string.IsNullOrWhiteSpace(type) || type.EndsWith(" file", StringComparison.OrdinalIgnoreCase) && type.StartsWith(t.Ext, StringComparison.OrdinalIgnoreCase)) type = t.Ext.ToUpperInvariant() + " file";
                t.Desc = type; t.Icon = icon;
                if (seen.Add(t.Desc)) list.Add(t);
            }
            catch { }
        }
        // Windows 11 no longer registers some of its own types (Text Document ...) under ShellNew: add them when missing
        void Builtin(string ext, byte[]? data)
        {
            if (list.Any(x => x.Ext.Equals(ext, StringComparison.OrdinalIgnoreCase))) return;
            var (type, icon) = ShellIcons.ForExt(ext);
            if (!string.IsNullOrWhiteSpace(type) && seen.Add(type)) list.Add(new NewType { Ext = ext, Desc = type, Data = data, Icon = icon });
        }
        Builtin("txt", null);
        Builtin("rtf", System.Text.Encoding.ASCII.GetBytes(@"{\rtf1\ansi\deff0{\fonttbl{\f0 Calibri;}}\pard\f0\fs22 \par}"));
        Builtin("md", null);
        list.Sort((a, b) => string.Compare(a.Desc, b.Desc, StringComparison.CurrentCultureIgnoreCase));
        return list;
    }
}

// One entry of the suggestion list shown while a new item is being named: the folder, a file type, or a ZIP of the marked items.
internal sealed class NewChoice
{
    public string Label = "", Ext = "";
    public Bitmap? Icon;
    public bool IsFolder, IsDefault;
    public string? DefaultStem;        // name suggested instead of "New <label>"
    public Action<string>? Pack;       // the ZIP of the marked items: made in the background
    public Action<string>? Make;       // creates the file at the given path (file types)
    public string? Pattern;            // a remembered name with variables (NamePatterns), shown above the types
}
