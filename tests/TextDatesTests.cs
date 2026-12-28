using System.Globalization;
using Twin;

namespace Twin.Tests;

// The dates of a text.
[TestClass]
public class TextDatesTests
{
    private static string Found(string text) => string.Join(";", TextDates.In(MarkdownStyle.Of(text)).Select(d => text.Substring(d.Start, d.Length) + "=" + d.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));

    [TestMethod]
    [DataRow("5.3.2026", "5.3.2026=2026-03-05")]
    [DataRow("od 05. 03. 2026 do", "05. 03. 2026=2026-03-05")]
    [DataRow("2026-12-28.", "2026-12-28=2026-12-28")]
    [DataRow("(31/1/2027), ", "31/1/2027=2027-01-31")]
    [DataRow("**1.1.2026** _2.1.2026_", "1.1.2026=2026-01-01;2.1.2026=2026-01-02")]
    [DataRow("- 5.3.2026\n\n| 6.3.2026 |\n|---|\n| 7.3.2026 |", "5.3.2026=2026-03-05;6.3.2026=2026-03-06;7.3.2026=2026-03-07")]
    [DataRow("# Meeting 29.2.2028", "29.2.2028=2028-02-29")]
    [DataRow("5. 3. 2026 at the start", "5. 3. 2026=2026-03-05")]
    public void Dates_are_found(string text, string found) => Assert.AreEqual(found, Found(text));

    [TestMethod]
    [DataRow("29.2.2026")]
    [DataRow("31/4/2026")]
    [DataRow("2026-13-01")]
    [DataRow("5.3.26")]
    [DataRow("5.3. 2026")]
    [DataRow("3.2.1")]
    [DataRow("3. 2. 1.")]
    [DataRow("see chapter 3.2.")]
    [DataRow("verze 1.5.")]
    [DataRow("## 3.2. Title")]
    [DataRow("31.4.")]
    [DataRow("5.3")]
    [DataRow("may 5")]
    [DataRow("Dec 32")]
    [DataRow("Dec 2026")]
    [DataRow("28 Decades")]
    [DataRow("Mayday 5")]
    [DataRow("report Dec 28.md")]
    [DataRow("1. leden")]
    [DataRow("`5.3.2026`")]
    [DataRow("```\n5.3.2026\n```")]
    [DataRow("<!-- 5.3.2026 -->")]
    [DataRow("a <!-- 5.3.2026 --> b")]
    [DataRow("[5.3.2026](notes.md)")]
    [DataRow("[notes](2026-12-01)")]
    [DataRow("https://example.com/?from=2026-12-01")]
    [DataRow("report-2026-12-01")]
    [DataRow("2026-12-01.md")]
    [DataRow("2026-12-01_final")]
    [DataRow("C:\\x\\2026-12-01")]
    [DataRow("v5.3.2026")]
    [DataRow("1.5.3.2026")]
    [DataRow("5.3.2026.1")]
    [DataRow("15.3.20260")]
    public void What_is_no_date_is_not(string text) => Assert.AreEqual("", Found(text));

    [TestMethod]
    [DataRow("5.3.2026", "7.11.2027")]
    [DataRow("05.03.2026", "07.11.2027")]
    [DataRow("5. 3. 2026", "7. 11. 2027")]
    [DataRow("2026-03-05", "2027-11-07")]
    [DataRow("5/3/2026", "7/11/2027")]
    public void A_date_is_written_as_the_one_it_replaces(string old, string now) =>
        Assert.AreEqual(now, TextDates.Write(new DateTime(2027, 11, 7), TextDates.In(MarkdownStyle.Of(old))[0].Form));

    private static readonly int Year = DateTime.Today.Year;

    [TestMethod]
    [DataRow("dne 28. prosinec 2026 a", "28. prosinec 2026", 2026)]
    [DataRow("28. prosince 2026", "28. prosince 2026", 2026)]
    [DataRow("28. prosince.", "28. prosince", 0)]
    [DataRow("Dec 28", "Dec 28", 0)]
    [DataRow("on 28 December 2026,", "28 December 2026", 2026)]
    [DataRow("December 28, 2026", "December 28, 2026", 2026)]
    [DataRow("Dec. 28 2026", "Dec. 28 2026", 2026)]
    [DataRow("28. 12.", "28. 12.", 0)]
    [DataRow("do 28.12. bude", "28.12.", 0)]
    [DataRow("- 28. prosince", "28. prosince", 0)]
    [DataRow("## 28. 12. meeting", "28. 12.", 0)]
    public void Dates_with_names_and_without_a_year(string text, string written, int year)
    {
        var date = TextDates.In(MarkdownStyle.Of(text)).Single();
        Assert.AreEqual(written, text.Substring(date.Start, date.Length));
        Assert.AreEqual(new DateTime(year == 0 ? Year : year, 12, 28), date.Day);
    }

    [TestMethod]
    [DataRow("28. prosinec 2026", "7. listopad 2027")]
    [DataRow("28. Prosince", "7. Listopadu")]
    [DataRow("28.prosince", "7.listopadu")]
    [DataRow("Dec 28", "Nov 7")]
    [DataRow("DEC 28", "NOV 7")]
    [DataRow("28 December 2026", "7 November 2027")]
    [DataRow("December 28, 2026", "November 7, 2027")]
    [DataRow("Dec. 28", "Nov. 7")]
    [DataRow("28 Dec. 2026", "7 Nov. 2027")]
    [DataRow("28. 12.", "7. 11.")]
    [DataRow("08.02.", "07.11.")]
    public void A_date_with_names_or_without_a_year_is_written_as_it_was(string old, string now) =>
        Assert.AreEqual(now, TextDates.Write(new DateTime(2027, 11, 7), TextDates.In(MarkdownStyle.Of(old))[0].Form));

    [TestMethod] public void A_new_date_of_another_year_says_its_year()
    {
        string New(string text, int year) => TextDates.New(MarkdownStyle.Of(text), new DateTime(year, 11, 7), CultureInfo.GetCultureInfo("cs-CZ"));
        Assert.AreEqual("Nov 7", New("Dec 28", Year));
        Assert.AreEqual($"Nov 7, {Year + 1}", New("Dec 28", Year + 1));
        Assert.AreEqual($"7. 11. {Year + 1}", New("28. 12.", Year + 1));
        Assert.AreEqual("7. listopadu 2027", New("1. 1. 2. prosince 2026, 3.1. a 4.1.".Replace("1. 1. ", "dne "), 2027), "those with a year count first");
    }

    [TestMethod]
    [DataRow("28. 12.", MdBlock.Text)]
    [DataRow("28. 12. party", MdBlock.Text)]
    [DataRow("28. prosince", MdBlock.Text)]
    [DataRow("28. prosinec 2026", MdBlock.Text)]
    [DataRow("1. leden", MdBlock.Number)]
    [DataRow("28. 12.5 litres", MdBlock.Number)]
    [DataRow("1. 12. 3. meeting", MdBlock.Number)]
    [DataRow("40. 5. x", MdBlock.Number)]
    public void A_line_with_a_date_first_is_no_list(string text, object block) => Assert.AreEqual((MdBlock)block, MarkdownStyle.Of(text)[0].Block);

    [TestMethod]
    [DataRow("word|", " D")]
    [DataRow("word.|", " D")]
    [DataRow("word |", "D")]
    [DataRow("|", "D")]
    [DataRow("a\n|", "D")]
    [DataRow("- |", "D")]
    [DataRow("1. |x", "D ")]
    [DataRow("-|milk", "D ")]
    [DataRow("(|)", "D")]
    [DataRow("\u201E|", "D")]
    [DataRow("| a |\n|---|\n||b |", "D ")]
    [DataRow("**a**|", " D")]
    [DataRow("a **|b**", "D ")]
    [DataRow("a**|b**", " D ")]
    public void A_date_put_in_does_not_touch_the_words(string text, string put)
    {
        int at = text.LastIndexOf('|', text.Length - (text.EndsWith(" |", StringComparison.Ordinal) && text.StartsWith('|') ? 2 : 1));
        Assert.AreEqual(put, TextDates.Spaced(text.Remove(at, 1), at, 0, "D"));
    }

    [TestMethod] public void A_new_date_is_written_as_the_others_of_the_text_are()
    {
        var day = new DateTime(2027, 1, 2);
        string New(string text, string culture = "cs-CZ") => TextDates.New(MarkdownStyle.Of(text), day, CultureInfo.GetCultureInfo(culture));
        Assert.AreEqual("2027-01-02", New("a 2026-03-05 b 2026-03-06 c 5.3.2026"));
        Assert.AreEqual("2.1.2027", New("a 2026-03-05 b 5.3.2026"), "of equally many, the last");
        Assert.AreEqual(day.ToString("d", CultureInfo.GetCultureInfo("cs-CZ")), New("none"));
        Assert.AreEqual("2027-01-02", New("none", "en-US"), "month before day would be read the other way round");
    }

    [TestMethod] public void A_date_at_the_start_of_a_line_is_no_numbered_item()
    {
        Assert.AreEqual(MdBlock.Text, MarkdownStyle.Of("5. 3. 2026")[0].Block);
        Assert.AreEqual(MdBlock.Number, MarkdownStyle.Of("5. 3 apples")[0].Block);
        Assert.AreEqual(MdBlock.Number, MarkdownStyle.Of("1. 5. 3. 2026")[0].Block);
    }
}
