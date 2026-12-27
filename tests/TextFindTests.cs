using Twin;

namespace Twin.Tests;

[TestClass]
public class TextFindTests
{
    private static string Hits(string text, string what, bool matchCase = false, bool markdown = false) =>
        string.Join(",", TextFind.All(text, what, matchCase, markdown ? MarkdownStyle.Of(text) : null));

    private static string Replaced(string text, string what, string with, bool markdown = false)
    {
        var lines = markdown ? MarkdownStyle.Of(text) : null;
        return TextFind.Replace(text, TextFind.All(text, what, false, lines), what.Length, with, lines) is { } c ? text.Remove(c.Start, c.Length).Insert(c.Start, c.Text) : text;
    }

    [TestMethod]
    [DataRow("One one ONE", "one", false, "0,4,8")]
    [DataRow("One one ONE", "one", true, "4")]
    [DataRow("aaaa", "aa", false, "0,2")]
    [DataRow("a.b axb", "a.b", false, "0")]      // letters, not a pattern
    [DataRow("Žluť žluť", "žluť", false, "0,5")]
    [DataRow("abc", "", false, "")]
    [DataRow("abc", "x", false, "")]
    public void Finds(string text, string what, bool matchCase, string at) => Assert.AreEqual(at, Hits(text, what, matchCase));

    [TestMethod]
    [DataRow(0, false, 0)]
    [DataRow(2, false, 1)]
    [DataRow(4, false, 1)]
    [DataRow(9, false, 0)]      // from the start again
    [DataRow(4, true, 0)]
    [DataRow(0, true, 2)]       // from the end again
    [DataRow(9, true, 2)]
    public void The_next_hit_goes_round(int from, bool back, int hit) => Assert.AreEqual(hit, TextFind.Next(new() { 0, 4, 8 }, from, back));

    [TestMethod]
    [DataRow("fo1 x fo22\nfo", @"fo\d+", "0:3,6:4")]
    [DataRow("a1|b", @"a\d|b", "0:2,3:1")]
    [DataRow("x (a|b)", "a|b", "3:3")]      // its letters count too, as in the search
    public void A_content_searchs_pattern_is_found_per_line(string text, string what, string at) =>
        Assert.AreEqual(at, string.Join(",", TextFind.Matches(text, what, Search.LinePattern(what)!).Select(h => $"{h.At}:{h.Length}")));

    [TestMethod] public void No_hits_have_no_next() => Assert.AreEqual(-1, TextFind.Next(new(), 3, false));

    [TestMethod] public void What_Markdown_never_shows_is_not_found()
    {
        Assert.AreEqual("4", Hits("- a - b", "-", markdown: true));
        Assert.AreEqual("0,4", Hits("- a - b", "-"));
        Assert.AreEqual("", Hits("| a\t| b\t|\n|---|---|\n| 1\t| 2\t|", "-", markdown: true));
        Assert.AreEqual("", Hits("| a\t| b\t|\n|---|---|\n| 1\t| 2\t|", "|", markdown: true));
        Assert.AreEqual("", Hits("| a\t| b\t|\n|---|---|\n| 1\t| 2\t|", "a\t", markdown: true));
        Assert.AreEqual("6,14", Hits("some **bold** *", "*", markdown: true).Split(',') is var h ? $"{h[1]},{h[^1]}" : "");      // (marks are seen on the hit's line)
    }

    [TestMethod] public void Replaces_all_as_one_change()
    {
        Assert.AreEqual("xx b xx\nxx", Replaced("a b a\nA", "a", "xx"));
        Assert.AreEqual(" b \n", Replaced("a b a\na", "a", ""));
        Assert.AreEqual("b", Replaced("b", "a", "x"));
        Assert.AreEqual("aa aa", Replaced("a a", "a", "aa"));      // what is put in is not looked at again
        var c = TextFind.Replace("a b a", new() { 0, 4 }, 1, "xx")!.Value;
        Assert.AreEqual((0, 5, "xx b xx", 7, 0), (c.Start, c.Length, c.Text, c.SelStart, c.SelLength));
    }

    [TestMethod] public void Words_put_into_a_table_stay_in_their_cell()
    {
        Assert.AreEqual("a|b\n\n| a\\|b\t| c\t|\n|---|---|", Replaced("x\n\n| x\t| c\t|\n|---|---|", "x", "a|b", markdown: true));
        Assert.AreEqual("| a\\|b\t|\n|---|", Replaced("| x\t|\n|---|", "x", "a\\|b", markdown: true));
    }
}
