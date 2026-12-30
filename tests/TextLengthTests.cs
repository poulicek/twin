using Twin;

namespace Twin.Tests;

[TestClass]
public class TextLengthTests
{
    [TestMethod]
    [DataRow("a", "1 line  ·  1 character")]
    [DataRow("ab\n\nč\n\n", "3 lines  ·  3 characters")]
    [DataRow("😀 x", "1 line  ·  3 characters")]
    public void Lines_and_characters(string text, string said) => Assert.AreEqual(said, TextLength.Say(text));
}
