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
