using System.Globalization;
using System.Text.RegularExpressions;

namespace Twin;

// The words of a date written with the month's name: which names, their case, what stands between day and month, what before the year.
internal enum MonthSet { Czech, CzechOf, English, EnglishShort }      // "prosinec", "prosince", "December", "Dec"
internal enum LetterCase { Lower, Title, Upper }
internal sealed record MonthWords(MonthSet Set, LetterCase Case, bool DayFirst, string Gap, string YearGap);

// How a date is written. Numbers: what stands between its parts (".", ". " as typed, "/", or "-" for year-month-day) and whether day and month have two
// figures. Year: whether it is written at all. Words: null for numbers.
internal sealed record DateForm(string Separator, bool Padded, bool Year = true, MonthWords? Words = null);

internal readonly record struct TextDate(int Start, int Length, DateTime Day, DateForm Form);      // Start: in the whole text

// The dates of a text: d.M.yyyy, d. M. yyyy, yyyy-MM-dd, d/M/yyyy, d.M. and d. M.; with the month's name in Czech (28. prosinec, 28. prosince) or English
// (Dec 28, 28 December, December 28, 2026), the year optional. One without a year is of the current year. Only days there are, none in code, comments,
// links, file names, version or chapter numbers. A date is written again the way it was. Pure; TextEditor underlines them and changes them with a
// calendar (TextEditor.Dates). Tests: tests/TextDatesTests.cs.
internal static class TextDates
{
    private static readonly string[] Czech = ["leden", "únor", "březen", "duben", "květen", "červen", "červenec", "srpen", "září", "říjen", "listopad", "prosinec"];
    private static readonly string[] CzechOf = ["ledna", "února", "března", "dubna", "května", "června", "července", "srpna", "září", "října", "listopadu", "prosince"];
    private static readonly string[] English = ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];
    private static readonly string[] Short = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    private static readonly string CzechNames = "(?i:" + string.Join("|", CzechOf.Concat(Czech).Distinct().OrderByDescending(n => n.Length)) + ")";
    private static readonly string EnglishNames = "(?i:" + string.Join("|", English.Concat(Short).Append("sept").Distinct().OrderByDescending(n => n.Length)) + @")(?!\p{L})";
    private const string Space = @"[ \u00A0]";

    private static readonly Regex Written = new(string.Join("|",
        @"(?<d>\d{1,2})\.(?<s>[ \u00A0]?)(?<m>\d{1,2})\.\k<s>(?<y>\d{4})",
        @"(?<y>\d{4})(?<i>-)(?<m>\d{2})-(?<d>\d{2})",
        @"(?<d>\d{1,2})(?<f>/)(?<m>\d{1,2})/(?<y>\d{4})",
        @"(?<d>\d{1,2})\.(?<s>[ \u00A0]?)(?<m>\d{1,2})(?<n>\.)",
        @"(?<d>\d{1,2})(?<g>\." + Space + @"?)(?<cz>" + CzechNames + @")(?!\p{L})(?:(?<yg>" + Space + @")(?<y>\d{4}))?",
        @"(?<md>" + EnglishNames + @")(?<g>\.?" + Space + @")(?<d>\d{1,2})(?!\d)(?:(?<yg>,?" + Space + @")(?<y>\d{4}))?",
        @"(?<d>\d{1,2})(?<g>" + Space + @")(?<dm>" + EnglishNames + @")(?:(?<yg>\.?,?" + Space + @")(?<y>\d{4}))?"));

    // A line that begins so is a date, not an item of a numbered list: "28. 12.", "28. prosince", "28. prosinec 2026".
    internal static readonly string LineStart = @"(?!(?:3[01]|[12]\d|0?[1-9])\.[ \t\u00A0](?:(?:1[0-2]|0?[1-9])\.(?![ \t\u00A0]?\d{1,2}\.)(?=$|[ \t\u00A0,;:)!?])"
        + "|(?i:" + string.Join("|", CzechOf) + @")(?!\p{L})"
        + "|(?i:" + string.Join("|", Czech) + @")[ \t\u00A0]+\d{4}(?!\d)))";

    private static readonly Regex Remark = new(@"<!--.*?(?:-->|$)");
    private static readonly Regex Numbering = new(@"(?:\b(?:v|ver|version|verze|chapter|section|kapitola|kap)\b\.?|§)[ \t]*$", RegexOptions.IgnoreCase);
    private static readonly Regex MoreNumbers = new(@"\G[ \u00A0]?(?:\d{1,2}\.|\d{4}(?!\d))");
    private static readonly Regex HeadingStart = new(@"^\s{0,3}#{1,6}\s+$");

    public static List<TextDate> In(MdLine line)
    {
        var found = new List<TextDate>();
        var text = line.Text;
        if (MarkdownStyle.IsCode(line.Block) || line.InTable && line.Depth == 2) return found;
        // (a date does not begin in the mark of a list item)
        int words = line.Block is MdBlock.Number or MdBlock.Bullet ? MarkdownStyle.Item.Match(text).Length : 0;
        foreach (Match m in Written.Matches(text))
        {
            int end = m.Index + m.Length;
            if (m.Index < words || Read(line, m) is not var (day, form)) continue;
            if (Joined(line, m.Index - 1) || end < text.Length && (Joined(line, end) && text[end] != '.' || text[end] == '.' && end + 1 < text.Length && char.IsLetterOrDigit(text[end + 1]))) continue;
            // (without a year, the dot that ends it must end the number: "3.2.1" and "5.3. 2026" are none)
            if (m.Groups["n"].Success && (end < text.Length && char.IsLetterOrDigit(text[end]) || MoreNumbers.IsMatch(text, end))) continue;
            bool Overlaps(int start, int length) => start < end && m.Index < start + length;
            if (line.Hrefs.Any(h => Overlaps(h.Start, h.Length)) || line.Runs.Any(r => r.Look == MdLook.Code && Overlaps(r.Start, r.Length))) continue;
            if (Remark.Matches(text).Any(c => Overlaps(c.Index, c.Length))) continue;
            found.Add(new(line.Start + m.Index, m.Length, day, form));
        }
        return found;
    }

    // The day of a match and how it is written; null: no day there is, or not written as a date.
    private static (DateTime Day, DateForm Form)? Read(MdLine line, Match m)
    {
        bool hasYear = m.Groups["y"].Success;
        int year = hasYear ? int.Parse(m.Groups["y"].Value) : DateTime.Today.Year, day = int.Parse(m.Groups["d"].Value), month;
        var d = m.Groups["d"].Value;
        DateForm form;
        if (m.Groups["m"].Success)
        {
            var mm = m.Groups["m"].Value;
            month = int.Parse(mm);
            var separator = m.Groups["i"].Success ? "-" : m.Groups["f"].Success ? "/" : "." + m.Groups["s"].Value;
            form = new(separator, separator == "-" || d[0] == '0' || mm[0] == '0', hasYear);
            if (!hasYear)
            {
                var before = line.Text[..m.Index];
                // ("v 1.5." is a version, "## 3.2." a chapter)
                if (Numbering.IsMatch(before) || separator == "." && HeadingStart.IsMatch(before)) return null;
            }
        }
        else
        {
            var group = m.Groups["cz"].Success ? m.Groups["cz"] : m.Groups["md"].Success ? m.Groups["md"] : m.Groups["dm"];
            var name = group.Value;
            var lower = name.ToLowerInvariant();
            MonthSet set;
            if (m.Groups["cz"].Success)
            {
                set = Array.IndexOf(CzechOf, lower) >= 0 ? MonthSet.CzechOf : MonthSet.Czech;
                month = 1 + Array.IndexOf(set == MonthSet.CzechOf ? CzechOf : Czech, lower);
            }
            else
            {
                if (!char.IsUpper(name[0])) return null;      // ("may 5" is prose)
                month = 1 + Array.IndexOf(English, lower);
                set = month > 0 ? MonthSet.English : MonthSet.EnglishShort;
                if (month == 0) month = 1 + Array.IndexOf(Short, lower == "sept" ? "sep" : lower);
            }
            var casing = name.All(char.IsUpper) ? LetterCase.Upper : char.IsUpper(name[0]) ? LetterCase.Title : LetterCase.Lower;
            var gap = m.Groups["g"].Value;
            // (the dot of a short month before the year: "28 Dec. 2026")
            form = new("", d[0] == '0', hasYear, new(set, casing, !m.Groups["md"].Success, gap, m.Groups["yg"].Value));
        }
        // (the calendar begins in 1753; without a year any day of a leap year counts)
        if (year is < 1753 or > 9998 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(hasYear ? year : 2028, month)) return null;
        return (new DateTime(year, month, Math.Min(day, DateTime.DaysInMonth(year, month))), form);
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
        string two = form.Padded ? "00" : "0", number = day.Day.ToString(two, inv), year = day.Year.ToString("0000", inv);
        if (form.Words is not { } words)
            return number + form.Separator + day.Month.ToString(two, inv) + (form.Year ? form.Separator + year : form.Separator.TrimEnd(' ', '\u00A0'));
        var name = (words.Set switch { MonthSet.Czech => Czech, MonthSet.CzechOf => CzechOf, MonthSet.English => English, _ => Short })[day.Month - 1];
        // (English months begin with a capital however they are kept here)
        name = words.Case switch { LetterCase.Upper => name.ToUpperInvariant(), LetterCase.Title => char.ToUpperInvariant(name[0]) + name[1..], _ => name };
        // ("Dec." has its dot, "May" none)
        var gap = words.Set is MonthSet.English or MonthSet.EnglishShort && !words.DayFirst && day.Month == 5 ? words.Gap.TrimStart('.') : words.Gap;
        var written = words.DayFirst ? number + gap + name : name + gap + number;
        return form.Year ? written + words.YearGap + year : written;
    }

    // A date as it is put in between `at` and `at + length`: with a space where it would touch the word before it (not at the start of a line, of an item's
    // words or of a cell, nor after a space, an opening bracket or a quote), and before a word that follows, which would keep it from being a date.
    public static string Spaced(string text, int at, int length, string date)
    {
        var line = MarkdownStyle.Of(text).Last(l => l.Start <= at);
        int p = at - line.Start, end = at + length;
        // (behind the mark that opens bold and the like: what stands before the mark counts)
        while (p > 0 && line.Runs.Any(r => r.Look != MdLook.Mark && r.Look != MdLook.None && r.Start == p)
            && line.Runs.FirstOrDefault(r => r.Look == MdLook.Mark && r.Length > 0 && r.Start + r.Length == p) is { Length: > 0 } mark) p = mark.Start;
        var item = MarkdownStyle.Item.Match(line.Text);
        bool starts = p == 0 || item.Success && p <= item.Length || char.IsWhiteSpace(line.Text[p - 1]) || "([{<|\"'\u201E\u201C\u201A\u2018\u00AB\u00BB".Contains(line.Text[p - 1]);
        return (starts ? "" : " ") + date + (end < text.Length && char.IsLetterOrDigit(text[end]) ? " " : "");
    }

    // A form with its year written: where the day picked is of another year than the form can say.
    private static DateForm WithYear(DateForm form) => form.Year ? form : form with
    {
        Year = true,
        Words = form.Words is { } w ? w with { YearGap = !w.DayFirst && w.Set is MonthSet.English or MonthSet.EnglishShort ? ", " : " " } : null,
    };

    // A new date of a text: written as most of its dates are (of equally many, as the last one), those with a year before those without. Without any, the
    // short date of `culture`, where that is read back as the same day here; else year-month-day.
    public static string New(IReadOnlyList<MdLine> lines, DateTime day, CultureInfo culture)
    {
        var dates = In(lines);
        if (dates.Count > 0)
        {
            if (dates.Any(d => d.Form.Year)) dates.RemoveAll(d => !d.Form.Year);
            var form = dates.GroupBy(d => d.Form).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Last().Start).First().Key;
            return Write(day, day.Year == DateTime.Today.Year ? form : WithYear(form));
        }
        var shortDate = day.ToString("d", culture);
        return In(MarkdownStyle.Of(shortDate)) is [var read] && read.Length == shortDate.Length && read.Day == day.Date ? shortDate : Write(day, new("-", true));
    }
}
