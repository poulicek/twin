using System.Drawing;
using Twin;

namespace Twin.Tests;

[TestClass]
public class ThumbRowTests
{
    [TestMethod]
    [DataRow(4000, 2000, 240, 120)] [DataRow(1000, 2000, 80, 160)] [DataRow(32, 32, 32, 32)] [DataRow(0, 0, 213, 160)] [DataRow(90000, 10, 240, 1)]
    public void Fits_and_never_grows(int w, int h, int fitW, int fitH) => Assert.AreEqual(new Size(fitW, fitH), ThumbRow.Fit(w, h, new(240, 160)));

    [TestMethod] public void Stand_side_by_side_until_the_width_ends()
    {
        var (at, whole) = ThumbRow.Flow([new(100, 50), new(80, 90), new(60, 20)], 200, 10);
        CollectionAssert.AreEqual(new[] { new Rectangle(0, 0, 100, 50), new(110, 0, 80, 90), new(0, 100, 60, 20) }, at);
        Assert.AreEqual(new Size(190, 120), whole);
        Assert.AreEqual(new Size(300, 5), ThumbRow.Flow([new(300, 5)], 200, 10).Whole);
    }
}
