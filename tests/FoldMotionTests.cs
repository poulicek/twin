namespace Twin.Tests;

[TestClass]
public class FoldMotionTests
{
    // Three lines of 20; the middle one is folded away (the third comes up), and the other way round.
    private static readonly FoldMotion.Row[] Open = [new(0, 20), new(20, 40), new(40, 60)], Folded = [new(0, 20), new(20, 20), new(20, 40)];

    private static string Frame(FoldMotion.Row[] before, FoldMotion.Row[] after, double t, int view = 100) =>
        string.Join(" ", FoldMotion.Frame(before, after, t, view).Select(p => $"{(p.FromAfter ? "n" : "o")}{p.Source}>{p.Y}+{p.Height}"));

    [TestMethod]
    public void A_folded_line_slides_up_under_the_one_above()
    {
        Assert.AreEqual("n0>0+20 o20>20+20 n20>40+20", Frame(Open, Folded, 0));
        Assert.AreEqual(0.875, FoldMotion.Ease(0.5), 0.001);
        Assert.AreEqual("n0>0+20 o38>20+2 n20>22+20", Frame(Open, Folded, 0.5), "its lower part, the next line below it");
        Assert.AreEqual("n0>0+20 n20>20+20", Frame(Open, Folded, 1));
    }

    [TestMethod]
    public void An_unfolded_line_comes_out_from_above()
    {
        Assert.AreEqual("n0>0+20 n40>20+20", Frame(Folded, Open, 0));
        Assert.AreEqual("n0>0+20 n22>20+18 n40>38+20", Frame(Folded, Open, 0.5));
        Assert.AreEqual("n0>0+20 n20>20+20 n40>40+20", Frame(Folded, Open, 1));
    }

    [TestMethod]
    public void A_line_pushed_out_of_sight_is_drawn_from_the_old_picture()
    {
        Assert.AreEqual("n0>0+20 n22>20+18 o20>38+20", Frame(Folded, Open, 0.5, view: 40));
        Assert.AreEqual("n0>0+20 n20>20+20", Frame(Folded, Open, 1, view: 40));
    }
}
