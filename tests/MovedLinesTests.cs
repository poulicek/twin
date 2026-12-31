namespace Twin.Tests;

[TestClass]
public class MovedLinesTests
{
    [TestMethod]
    [DataRow("a b c", "a b c", "0 1 2")]
    [DataRow("a b c", "a x c", "0 1 2")]             // as many as before: changed where it stands
    [DataRow("a b c", "a x b c", "0 2 3")]
    [DataRow("a b c", "c", "- - 0")]
    [DataRow("a b c d", "b x c", "- 0 2 -")]          // each by its words, not only up to the first one that is gone
    [DataRow("a b c", "c a b", "1 2 0")]             // another order
    [DataRow("1._a 2._b", "1._x 2._a 3._b", "1 2")]  // a number is no word of it
    [DataRow("-_a -_b c", "-_b __-_a c", "1 0 2")]   // nor an indent
    [DataRow("a - b", "b a", "1 - 0")]               // "-" stands for an empty line, which may go with an item
    public void A_line_is_found_again(string old, string now, string to)
    {
        static List<MdLine> Lines(string s) => MarkdownStyle.Of(string.Join('\n', s.Split(' ').Select(l => l == "-" ? "" : l.Replace('_', ' '))));
        Assert.AreEqual(to, string.Join(" ", MovedLines.Of(Lines(old), Lines(now)).Select(i => i < 0 ? "-" : i.ToString())));
    }

    [TestMethod]
    [DataRow("abc", "abc", 3, 0)]
    [DataRow("aa", "aaa", 2, 0)]      // none is counted at both ends
    [DataRow("abc", "axbc", 1, 2)]
    [DataRow("", "a", 0, 0)]
    [DataRow("a🔳b", "a👉b", 1, 1)]      // (they begin with the same half)
    [DataRow("a👉b", "a👉🔳b", 3, 1)]
    public void The_same_ends(string old, string now, int head, int tail) => Assert.AreEqual(new SameEnds(head, tail), SameEnds.Of(old, now));
}
