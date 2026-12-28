using System.Globalization;
using System.Text.RegularExpressions;

namespace Twin;

// How a date is written: what stands between its parts (".", ". " as typed, "/", or "-" for year-month-day) and whether day and month have two figures.
internal readonly record struct DateForm(string Separator, bool Padded);

internal readonly record struct TextDate(int Start, int Length, DateTime Day, DateForm Form);      // Start: in the whole text

// The dates of a text (d.M.yyyy, d. M. yyyy, yyyy-MM-dd, d/M/yyyy): only days there are, none in code, comments, links, file names or version numbers.
// A date is written again the way it was. Pure; TextEditor underlines them and changes them with a calendar (TextEditor.Dates). Tests: tests/TextDatesTests.cs.
internal static class TextDates
{
    private static readonly Regex Written = new(@"(?<d>\d{1,2})\.(?<s>[ \u00A0]?)(?<m>\d{1,2})\.\k<s>(?<y>\d{4})|(?<y>\d{4})(?<i>-)(?<m>\d{2})-(?<d>\d{2})|(?<d>\d{1,2})(?<f>/)(?<m>\d{1,2})/(?<y>\d{4})");
    private static readonly Regex Remark = new(@"<!--.*?(?:-->|$)");

    public static List<TextDate> In(MdLine line)
    {
        var found = new List<TextDate>();
        var text = line.Text;
        if (MarkdownStyle.IsCode(line.Block) || line.InTable && line.Depth == 2) return found;
        foreach (Match m in Written.Matches(text))
        {
            int year = int.Parse(m.Groups["y"].Value), month = int.Parse(m.Groups["m"].Value), day = int.Parse(m.Groups["d"].Value), end = m.Index + m.Length;
            // (the calendar begins in 1753)
            if (year is < 1753 or > 9998 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) continue;
            if (Joined(line, m.Index - 1) || end < text.Length && (Joined(line, end) && text[end] != '.' || text[end] == '.' && end + 1 < text.Length && char.IsLetterOrDigit(text[end + 1]))) continue;
            bool Overlaps(int start, int length) => start < end && m.Index < start + length;
            if (line.Hrefs.Any(h => Overlaps(h.Start, h.Length)) || line.Runs.Any(r => r.Look == MdLook.Code && Overlaps(r.Start, r.Length))) continue;
            if (Remark.Matches(text).Any(c => Overlaps(c.Index, c.Length))) continue;
            var separator = m.Groups["i"].Success ? "-" : m.Groups["f"].Success ? "/" : "." + m.Groups["s"].Value;
            bool padded = separator == "-" || m.Groups["d"].Value[0] == '0' || m.Groups["m"].Value[0] == '0';
            found.Add(new(line.Start + m.Index, m.Length, new DateTime(year, month, day), new(separator, padded)));
        }
        return found;
    }

    public static List<TextDate> In(IReadOnlyList<MdLine> lines) => lines.SelectMany(In).ToList();

    // The character at `at` makes what is beside it a part of a longer word: a name, a path, a version. A mark of Markdown does not.
    private static bool Joined(MdLine line, int at)
    {
        if (at < 0 || at >= line.Text.Length) return false;
        char c = line.Text[at];
        if (!char.IsLetterOrDigit(c) && "_.-/\\@".IndexOf(c) < 0) return false;
        return !line.Runs.Any(r => (r.Look & MdLook.Mark) != 0 && at >= r.Start && at < r.Start + r.Length);
    }

    public static string Write(DateTime day, DateForm form)
    {
        var inv = CultureInfo.InvariantCulture;
        if (form.Separator == "-") return day.ToString("yyyy-MM-dd", inv);
        string two = form.Padded ? "00" : "0";
        return day.Day.ToString(two, inv) + form.Separator + day.Month.ToString(two, inv) + form.Separator + day.Year.ToString("0000", inv);
    }

    // A new date of a text: written as most of its dates are (of equally many, as the last one). Without any, the short date of `culture`, where that is
    // read back as the same day here; else year-month-day.
    public static string New(IReadOnlyList<MdLine> lines, DateTime day, CultureInfo culture)
    {
        var dates = In(lines);
        if (dates.Count > 0) return Write(day, dates.GroupBy(d => d.Form).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Last().Start).First().Key);
        var shortDate = day.ToString("d", culture);
        return In(MarkdownStyle.Of(shortDate)) is [var read] && read.Length == shortDate.Length && read.Day == day.Date ? shortDate : Write(day, new("-", true));
    }
}
