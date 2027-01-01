using System.Globalization;
using System.Text;

namespace Twin;

// Variables for renaming: "[Name]" name ("[N]" also works), "[E]" extension, "[C:3]" counter ... Unknown [text] stays as typed (file names may contain brackets).
internal static class RenameMask
{
    public sealed record Var(string Token, string Desc);

    public static readonly Var[] Vars =
    {
        new("[Name]", "Name without extension"),
        new("[E]", "Extension"),
        new("[C]", "Counter 1, 2, 3 \u2026"),
        new("[C:3]", "Counter padded to 3 digits"),
        new("[C:2:10]", "Counter, 2 digits, starting at 10"),
        new("[D]", "Date modified (yyyy-MM-dd)"),
        new("[DC]", "Date created (yyyy-MM-dd)"),
        new("[DT]", "Date taken, else the oldest (yyyy-MM-dd)"),
        new("[T]", "Time modified (HH-mm-ss)"),
        new("[D:yyyyMMdd]", "Date modified, own format"),
        new("[F]", "Name of the parent folder"),
        new("[Name:U]", "Name in UPPERCASE"),
        new("[Name:L]", "Name in lowercase"),
        new("[Name:T]", "Name In Title Case"),
        new("[E:U]", "Extension in UPPERCASE"),
        new("[E:L]", "Extension in lowercase"),
        new("[E:T]", "Extension In Title Case"),
        new("[NOW]", "Current date and time"),
    };

    // The same for an item that is about to be made (NewName.Resolve): it has no date or name of its own yet.
    public static readonly Var[] NewVars = Vars.Where(v => v.Token is not ("[DC]" or "[DT]")).Select(v => v with { Desc = v.Token switch
    {
        "[Name]" => "Suggested name",
        "[E]" => "Extension of the type",
        "[C]" => "First free number 1, 2, 3 \u2026",
        "[C:3]" => "First free number, 3 digits",
        "[C:2:10]" => "First free number, 2 digits, from 10",
        "[D]" => "Current date (yyyy-MM-dd)",
        "[T]" => "Current time (HH-mm-ss)",
        "[D:yyyyMMdd]" => "Current date, own format",
        "[F]" => "Name of this folder",
        "[Name:U]" => "Suggested name in UPPERCASE",
        "[Name:L]" => "Suggested name in lowercase",
        "[Name:T]" => "Suggested Name In Title Case",
        _ => v.Desc,
    } }).ToArray();

    public static bool HasVars(string mask) => mask.Contains('[') && mask.Contains(']');

    private static string Case(string s, string mod)
    {
        switch (mod.ToUpperInvariant())
        {
            case "U": return s.ToUpperInvariant();
            case "L": return s.ToLowerInvariant();
            case "T": return CultureInfo.CurrentCulture.TextInfo.ToTitleCase(s.ToLowerInvariant());
            default: return s;
        }
    }

    public static string Expand(string mask, Entry e, string folder, int index, DateTime? now = null)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < mask.Length; i++)
        {
            char ch = mask[i];
            int close = ch == '[' ? mask.IndexOf(']', i + 1) : -1;
            if (close < 0) { sb.Append(ch); continue; }
            var tok = mask.Substring(i + 1, close - i - 1);
            var parts = tok.Split(':');
            string name = parts[0].ToUpperInvariant(), arg = parts.Length > 1 ? parts[1] : "";
            string? val = null;
            string stem = e.IsDir ? e.Name : e.Stem, ext = e.IsDir ? "" : e.Ext;
            switch (name)
            {
                case "NAME" or "N": val = Case(stem, arg); break;
                case "E": val = Case(ext, arg); break;
                case "F": val = Case(System.IO.Path.GetFileName(folder.TrimEnd('\\')), arg); break;
                case "C":
                    {
                        int width = parts.Length > 1 && int.TryParse(parts[1], out var w) ? Math.Clamp(w, 1, 12) : 1;
                        int start = parts.Length > 2 && int.TryParse(parts[2], out var s) ? s : 1;
                        val = (start + index).ToString().PadLeft(width, '0');
                        break;
                    }
                case "D": val = Fmt(e.Time, arg, "yyyy-MM-dd"); break;
                case "DC": val = Fmt(e.Created == default ? e.Time : e.Created, arg, "yyyy-MM-dd"); break;      // (not known in an archive)
                case "DT": val = Fmt(TakenDate.Order(e), arg, "yyyy-MM-dd"); break;      // (read before: TakenDate.Ready)
                case "T": val = Fmt(e.Time, arg, "HH-mm-ss"); break;
                case "NOW": val = Fmt(now ?? DateTime.Now, arg, "yyyy-MM-dd HH-mm-ss"); break;
            }
            if (val == null) { sb.Append(ch); continue; }          // not a variable: keep the bracket as text
            if (name == "E" && val.Length == 0 && sb.Length > 0 && sb[^1] == '.') sb.Length--;      // "[Name].[E]" on an item without extension
            sb.Append(val);
            i = close;
        }
        return sb.ToString();
    }

    private static string Fmt(DateTime t, string fmt, string def)
    {
        try { return t.ToString(fmt.Length > 0 ? fmt : def, CultureInfo.InvariantCulture); } catch { return t.ToString(def, CultureInfo.InvariantCulture); }
    }
}
