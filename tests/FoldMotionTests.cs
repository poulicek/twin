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

    // The room below a branch goes to the folded item: its row is higher (8 here), its words stay where they are.
    [TestMethod]
    public void The_words_of_a_folded_item_stay_while_its_row_grows_or_shrinks()
    {
        FoldMotion.Row[] open = [new(0, 20), new(20, 48)], folded = [new(0, 28), new(28, 28)];
        Assert.AreEqual("n0>0+20 o20>20+28", Frame(open, folded, 0));
        Assert.AreEqual("n0>0+27 o44>20+4", Frame(open, folded, 0.5), "up under the words, never down to meet the room");
        Assert.AreEqual("n0>0+20 o20>20+8", Frame(folded, open, 0), "the room that goes is still the old picture's");
    }

    // The folded item gets room below it (its "+"): the rows under it must not move down to where that room ends.
    [TestMethod]
    public void Rows_folded_away_move_one_way_only()
    {
        FoldMotion.Row[] open = [new(0, 20), new(20, 40), new(40, 60), new(60, 80)], folded = [new(0, 52), new(52, 52), new(52, 52), new(52, 72)];
        for (double t = 0; t <= 1; t += 0.25)
            foreach (var p in FoldMotion.Frame(open, folded, t, 200).Where(p => !p.FromAfter && p.Source < 60)) Assert.IsTrue(p.Y <= p.Source, $"{t}: {p}");
    }

    [TestMethod]
    public void A_line_pushed_out_of_sight_is_drawn_from_the_old_picture()
    {
        Assert.AreEqual("n0>0+20 n22>20+18 o20>38+20", Frame(Folded, Open, 0.5, view: 40));
        Assert.AreEqual("n0>0+20 n20>20+20", Frame(Folded, Open, 1, view: 40));
    }
}
