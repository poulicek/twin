namespace Twin.Tests;

[TestClass, DoNotParallelize]      // (names are drawn on the UI thread only: what NameText remembers is not shared between threads)
public class NameTextTests
{
    private static string Show(string s) => string.Join("|", NameText.Runs(s).Select(r => (r.Digits ? "#" : "") + r.Text));

    [TestMethod] public void A_name_is_cut_into_runs_of_digits_and_the_rest()
    {
        Assert.AreEqual("#202603| Usti", Show("202603 Usti"));
        Assert.AreEqual("a|#1|b|#22|.txt", Show("a1b22.txt"));
        Assert.AreEqual("#2026", Show("2026"));
        Assert.AreEqual("", Show(""));
    }

    [TestMethod] public void Runs_put_the_name_together_again()
    {
        foreach (var s in new[] { "202611 Frydek Mistek", "x", "1", "a 1 b 2 c", "ěšč 4" })
            Assert.AreEqual(s, string.Concat(NameText.Runs(s).Select(r => r.Text)));
    }

    [TestMethod] public void Names_with_digits_of_the_same_count_are_equally_wide()
    {
        using var bmp = new Bitmap(10, 10); using var g = Graphics.FromImage(bmp); using var f = Ui.Font(13);
        Assert.AreEqual(NameText.Width(g, "202603 Usti", f), NameText.Width(g, "202611 Usti", f));
        Assert.AreEqual(NameText.Width(g, "000000", f), NameText.Width(g, "111111", f));
    }

    [TestMethod] public void A_width_that_is_remembered_belongs_to_its_font()
    {
        using var bmp = new Bitmap(10, 10); using var g = Graphics.FromImage(bmp); using var small = Ui.Font(13); using var large = Ui.Font(26);
        int s = NameText.Width(g, "IMG_20260102 a", small), l = NameText.Width(g, "IMG_20260102 a", large);
        Assert.IsTrue(l > s * 3 / 2);
        Assert.AreEqual(s, NameText.Width(g, "IMG_20260102 a", small)); Assert.AreEqual(l, NameText.Width(g, "IMG_20260102 a", large));
    }
}
