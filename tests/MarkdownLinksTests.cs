namespace Twin.Tests;

[TestClass]
public class MarkdownLinksTests
{
    // "0-1" the next item of the same level, "0>1" the first item under it (lines count from 0)
    private static string Of(string text) => string.Join(" ", MarkdownLinks.Of(MarkdownStyle.Of(text)).Select(l => $"{l.From}{(l.Child ? '>' : '-')}{l.To}"));

    [TestMethod]
    [DataRow("- a\n- b\n- c", "0-1 1-2")]
    [DataRow("1. a\n2. b", "0-1")]
    [DataRow("- a\n  - b\n  - c\n- d", "0>1 1-2 0-3")]
    [DataRow("1. a\n   - b\n     1. c\n   - d", "0>1 1>2 1-3")]
    [DataRow("- a\n\n- b", "0-2")]
    [DataRow("- a\n1. b", "0-1")]
    [DataRow("- a\n\n1. b\n2. c", "2-3")]
    [DataRow("- a\n\n1. b\n   - c", "2>3")]
    [DataRow("- a\n  further\n\n- b", "0-3")]
    [DataRow("- a\n  | x |\n  |---|\n- b", "0-3")]
    [DataRow("- a\ntext\n- b", "")]
    [DataRow("- a\n# head\n- b", "")]
    [DataRow("- a\n\n```\ncode\n```\n- b", "")]
    public void Neighbouring_items_are_connected(string text, string links) => Assert.AreEqual(links, Of(text));

    // The straight lines end where the corner begins: its first row and last column are inked (but for the smoothing of the curve), or a gap is seen.
    [TestMethod]
    [DataRow(6, 1), DataRow(9, 1), DataRow(9, 2), DataRow(12, 2), DataRow(18, 3), DataRow(3, 1)]
    public void A_corner_meets_the_straight_lines(int round, int thick)
    {
        using var corner = TextEditor.CornerPicture(new(round, round + thick), System.Drawing.Color.White, System.Drawing.Color.Black);
        for (int i = 0; i < thick; i++)
        {
            Assert.IsTrue(corner.GetPixel(i, 0).G > 200, $"top, {i}: {corner.GetPixel(i, 0).G}");
            Assert.IsTrue(corner.GetPixel(round - 1, round + i).G > 200, $"right, {i}: {corner.GetPixel(round - 1, round + i).G}");
        }
    }
}
