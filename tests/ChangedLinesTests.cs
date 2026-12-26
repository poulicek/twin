using Twin;

namespace Twin.Tests;

[TestClass]
public class ChangedLinesTests
{
    // Each stretch as "first+count", lines separated by spaces.
    private static string Of(string before, string now) => string.Join(" ", ChangedLines.Of(before.Split(' '), now.Split(' ')).Select(c => $"{c.First}+{c.Count}"));

    [TestMethod]
    [DataRow("a b c", "a b c", "", DisplayName = "nothing")]
    [DataRow("a b c", "a x c", "1+1", DisplayName = "one changed")]
    [DataRow("a b c", "a x b c", "1+1", DisplayName = "one put in: those under it are not changed")]
    [DataRow("a b c", "a c", "1+0", DisplayName = "one taken out")]
    [DataRow("a b c", "a b", "2+0", DisplayName = "the last taken out")]
    [DataRow("a b c", "b c", "0+0", DisplayName = "the first taken out")]
    [DataRow("a b c d e f", "x b c y z e f", "0+1 3+2", DisplayName = "in two places")]
    [DataRow("a b c d e f", "a c d x e f", "1+0 3+1", DisplayName = "taken out above, put in below")]
    [DataRow("a b", "x y z", "0+3", DisplayName = "all")]
    [DataRow("a a a", "a a a a", "3+1", DisplayName = "alike lines")]
    public void Changed_lines(string before, string now, string expected) => Assert.AreEqual(expected, Of(before, now));

    // Whatever the two texts are: without what is told as changed the rest of the new one is in the old one, in its order, and as much as there can be.
    [TestMethod]
    public void The_rest_is_the_longest_that_was_there()
    {
        var chance = new Random(7);
        for (int round = 0; round < 500; round++)
        {
            string[] Some() => Enumerable.Range(0, chance.Next(1, 14)).Select(_ => ((char)('a' + chance.Next(4))).ToString()).ToArray();
            string[] a = Some(), b = Some();
            var changes = ChangedLines.Of(a, b);
            var rest = b.Where((_, i) => !changes.Any(c => i >= c.First && i < c.First + c.Count)).ToArray();
            int at = 0;
            foreach (var line in a) if (at < rest.Length && rest[at] == line) at++;
            var what = $"{string.Concat(a)} -> {string.Concat(b)}";
            Assert.AreEqual(rest.Length, at, what);
            var longest = new int[a.Length + 1, b.Length + 1];
            for (int i = 1; i <= a.Length; i++) for (int j = 1; j <= b.Length; j++) longest[i, j] = a[i - 1] == b[j - 1] ? longest[i - 1, j - 1] + 1 : Math.Max(longest[i - 1, j], longest[i, j - 1]);
            Assert.AreEqual(longest[a.Length, b.Length], rest.Length, what);
            Assert.AreEqual(a.SequenceEqual(b), changes.Count == 0, what);
            Assert.AreEqual(string.Join('\n', a), ChangedLines.Undo(a, b, changes), what);
        }
    }

    [TestMethod]
    public void Many_changes_are_told_line_by_line()
    {
        var before = Enumerable.Range(0, 20_000).Select(i => i.ToString()).ToArray();
        var now = before.Select((l, i) => i % 2 == 0 ? l + "x" : l).ToArray();
        Assert.AreEqual(10_000, ChangedLines.Of(before, now).Count);
        var more = now.Append("new").ToArray();
        var changes = ChangedLines.Of(before, more);
        Assert.AreEqual(10_001, changes.Count);
        Assert.AreEqual(string.Join('\n', before), ChangedLines.Undo(before, more, changes));
    }

    [TestMethod]
    [DataRow("a b c d", "a x y d", 2, "a x c d", DisplayName = "one line of two")]
    [DataRow("a b c d", "a x y z d", 2, null, DisplayName = "which it was cannot be told")]
    public void One_line_of_a_change_is_taken_back(string before, string now, int line, string? expected)
    {
        string[] a = before.Split(' '), b = now.Split(' ');
        var one = ChangedLines.Single(ChangedLines.Of(a, b).Single(), line);
        Assert.AreEqual(expected, one is { } c ? ChangedLines.Undo(a, b, [c]).Replace('\n', ' ') : null);
    }
}
