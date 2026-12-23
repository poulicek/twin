using Twin;

namespace Twin.Tests;

[TestClass]
public class SpellWordsTests
{
    private static string Plain(string text) => string.Join(" ", SpellWords.In(text, 0, text.Length, null).Select(w => w.Text));
    private static string Md(string text) => string.Join(" ", SpellWords.In(text, 0, text.Length, MarkdownStyle.Of(text)).Select(w => w.Text));

    [TestMethod]
    [DataRow("Hello, (světe)!", "Hello světe")]
    [DataRow("don't l’homme e-mail", "don't l’homme e-mail")]
    [DataRow("see https://example.com/abc or www.abc.cz now", "see or now")]
    [DataRow("mail me@example.com file.txt C:\\Temp\\abc src/lib/abc /usr/abc --verbose", "mail")]
    [DataRow("the ZIP of GitHub PDFs a snake_case x86 mp3 #tag $var key=value", "the of")]
    [DataRow("black/white", "black white")]
    [DataRow("„Ahoj“ – řekl", "Ahoj řekl")]
    public void Only_words_are_checked(string text, string words) => Assert.AreEqual(words, Plain(text));

    [TestMethod]
    [DataRow("# Title\n\n- some **bold** and `code` here", "Title some bold and here")]
    [DataRow("[a link](http://abc.cz/some words) after", "link after")]
    [DataRow("`Twin`s next", "next")]
    [DataRow("before\n```\ncode here\n```\nafter\n\n---\n<!-- a comment -->\nend", "before after end")]
    [DataRow("| one | two |\n|---|---|\n| three | four |", "one two three four")]
    [DataRow("a line<br class=\"abc\">break&nbsp;here", "line break here")]
    public void Of_Markdown_neither_marks_nor_code(string text, string words) => Assert.AreEqual(words, Md(text));

    [TestMethod] public void Words_keep_their_places_and_come_whole()
    {
        var w = SpellWords.In("one twoo atd. four", 5, 6, null).Single();
        Assert.AreEqual((4, 8, "twoo", false), (w.Start, w.End, w.Text, w.Dot));
        Assert.IsTrue(SpellWords.In("one twoo atd. four", 10, 11, null).Single().Dot);
        var md = SpellWords.In("first\nsome **bold** word", 13, 14, MarkdownStyle.Of("first\nsome **bold** word"));
        Assert.AreEqual(13, md.Single(x => x.Text == "bold").Start);
    }

    [TestMethod] public void The_nearest_words_tell_the_language()
    {
        var words = SpellWords.In("aa bb cc dd wrod ee ff", 0, 22, null);
        Assert.AreEqual("bb cc dd ee ff", string.Join(" ", SpellWords.Near(words, words[4]).Select(w => w.Text)));
    }

    [TestMethod] public void Lines_move_with_their_words()
    {
        var m = new SpellMarks("abcc and deff");
        var (clean, line) = m.Set(0, 13, new[] { (0, 4), (9, 13) });
        Assert.AreEqual(0, clean.Count); Assert.AreEqual(2, line.Count);
        m.Follow("abcc aXYnd deff");
        CollectionAssert.AreEqual(new[] { (0, 4), (11, 15) }, m.Marked);
        (clean, line) = m.Set(0, 15, new[] { (0, 4), (11, 15) });
        Assert.AreEqual(0, line.Count);      // nothing to paint again
    }

    [TestMethod] public void What_is_typed_beside_a_line_is_cleaned()
    {
        var m = new SpellMarks("abcc and");
        m.Set(0, 8, new[] { (0, 4) });
        m.Follow("abcc  and");      // the space took the line over
        Assert.AreEqual(0, m.Marked.Count);
        var (clean, line) = m.Set(0, 9, new[] { (0, 4) });
        Assert.IsTrue(clean.Single() is (0, >= 5)); CollectionAssert.AreEqual(new[] { (0, 4) }, line);
        m.Follow("abc  and");
        (clean, line) = m.Set(0, 8, Array.Empty<(int, int)>());
        Assert.AreEqual((0, 3), clean.Single()); Assert.AreEqual(0, line.Count);
    }

    [TestMethod] public void Pasted_text_loses_a_line_it_brought_and_what_is_out_of_sight_stays()
    {
        var m = new SpellMarks("abcc and deff");
        m.Set(0, 13, new[] { (0, 4), (9, 13) });
        m.Follow("abcc anmored deff");
        var (clean, _) = m.Set(5, 12, Array.Empty<(int, int)>());
        Assert.AreEqual(1, clean.Count);
        CollectionAssert.AreEqual(new[] { (0, 4), (13, 17) }, m.Marked);
    }
}
