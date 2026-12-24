using Twin;

namespace Twin.Tests;

[TestClass]
public class EmojiTextTests
{
    private static string Found(string text) => string.Join("|", EmojiText.In(text, 0, text.Length).Select(e => text.Substring(e.Start, e.Length)));

    // What is left of the last line after Backspace at its start: nothing, at the very end of the text.
    [TestMethod] [DataRow("a\n")] [DataRow("😀\n")] [DataRow("\n")] [DataRow("")]
    public void The_end_of_a_text_holds_none(string text) => Assert.AreEqual(0, EmojiText.In(text, text.Length, text.Length).Count);

    [TestMethod]
    [DataRow("plain žluťoučký – “text” 123", "")]
    [DataRow("Hi 😀🎉!", "😀|🎉")]
    [DataRow("✅ done ⭐", "✅|⭐")]
    [DataRow("\u2764\uFE0F and \u2764", "\u2764\uFE0F")]      // a sign that is text unless asked for as a picture
    [DataRow("\u231A\uFE0E", "")]                             // a picture asked for as text
    [DataRow("👍🏽 ☝🏽", "👍🏽|☝🏽")]                            // with a skin colour
    [DataRow("a👨‍👩‍👧b", "👨‍👩‍👧")]                                // joined: one
    [DataRow("1\uFE0F\u20E3 2 3\uFE0F", "")]                      // a key has no room for a picture
    [DataRow("🇨🇿 © ☺ →", "")]                                // no pictures in Windows; text by default
    [DataRow("e\u0301 \uD83D x", "")]                         // half a character
    public void Finds(string text, string emoji) => Assert.AreEqual(emoji, Found(text));

    [TestMethod] public void One_cut_by_the_stretch_is_whole()
    {
        var text = "x\nab👨‍👩‍👧cd😀";
        Assert.AreEqual((4, 8), EmojiText.In(text, 7, 8).Single());
        Assert.AreEqual((4, 8), EmojiText.In(text, 0, 5).Single());
        Assert.AreEqual(0, EmojiText.In(text, 0, 4).Count);
        Assert.AreEqual(0, EmojiText.In(text, 12, 14).Count);
    }

    [TestMethod] public void Windows_draws_them_in_colour()
    {
        var glyph = ColorEmoji.Get("😀", 24, 40, Color.Black)!;
        var pixels = from x in Enumerable.Range(0, glyph.Picture.Width) from y in Enumerable.Range(0, glyph.Picture.Height) select glyph.Picture.GetPixel(x, y);
        Assert.IsTrue(pixels.Count(p => p.A > 200 && p.R > 180 && p.B < 120) > 50, "yellow");
        Assert.AreEqual(0, glyph.Picture.GetPixel(0, 0).A);
        Assert.IsTrue(glyph.Picture.Width is >= 26 and <= 30, "as wide as asked for");
        Assert.AreSame(glyph, ColorEmoji.Get("😀", 24, 40, Color.Black));
    }
}
