namespace Twin.Tests;

// The address bar's crumbs and their wipe, as numbers.
[TestClass]
public class CrumbLayoutTests
{
    private static CrumbRow Fit(int limit, params int[] w) => CrumbLayout.Fit(w, 100, limit, 16, 24, 24);

    [TestMethod] public void All_crumbs_are_shown_when_they_fit()
    {
        var r = Fit(1000, 50, 60, 70);
        Assert.AreEqual(0, r.Start); Assert.AreEqual(-1, r.CutX);
        CollectionAssert.AreEqual(new[] { 100, 166, 242 }, r.X); Assert.AreEqual(312, r.End);
    }

    [TestMethod] public void The_first_crumbs_hide_behind_the_cut_button_and_the_last_is_always_shown()
    {
        var r = Fit(300, 50, 60, 70);      // 212 wide in all, 200 available
        Assert.AreEqual(1, r.Start); Assert.AreEqual(100, r.CutX); Assert.AreEqual(124, r.X[1]);
        r = Fit(150, 50, 60, 400);
        Assert.AreEqual(2, r.Start); Assert.AreEqual(124, r.X[2]); Assert.AreEqual(26, r.W[2]);      // (cut short at the limit)
        r = Fit(110, 400);
        Assert.AreEqual(0, r.Start); Assert.AreEqual(24, r.W[0]);      // (never narrower than the least)
    }

    [TestMethod] public void A_narrow_bar_shows_the_last_crumb_alone()
    {
        var r = CrumbLayout.Fit(new[] { 50, 60, 70 }, 100, 150, 16, 24, 24, lastOnly: true);
        Assert.AreEqual(2, r.Start); Assert.AreEqual(-1, r.CutX); Assert.AreEqual(100, r.X[2]); Assert.AreEqual(50, r.W[2]);
    }

    [TestMethod] public void A_new_part_is_uncovered_from_the_left_and_an_old_one_covered_from_the_right()
    {
        var r = Fit(1000, 50, 60, 70);      // crumbs at 100, 166, 242; end 312
        Assert.AreEqual((150, 162, 0), CrumbLayout.Wipe(r, 3, 1, 1, 0, 2, 16, 18, 900));      // (from the separator before crumb 1)
        Assert.AreEqual((150, 162, 180), CrumbLayout.Wipe(r, 3, 1, 1, 1, 2, 16, 18, 900));
        Assert.AreEqual((150, 162, 180), CrumbLayout.Wipe(r, 3, 1, 2, 0, 2, 16, 18, 900));
        Assert.AreEqual(0, CrumbLayout.Wipe(r, 3, 1, 2, 1, 2, 16, 18, 900).Shown);
        Assert.AreEqual(150, CrumbLayout.Wipe(r, 3, 1, 1, 1, 2, 16, 18, 300).Shown);      // (never past the copy button)
    }

    [TestMethod] public void Nothing_in_common_wipes_from_the_start_and_a_path_that_only_lost_crumbs_moves_nothing()
    {
        var r = Fit(1000, 50, 60);
        Assert.AreEqual((2, 224, 0), CrumbLayout.Wipe(r, 2, 0, 1, 0, 2, 16, 18, 900));
        Assert.AreEqual((226, 0, 9), CrumbLayout.Wipe(r, 2, 2, 1, 0.5, 2, 16, 18, 900));      // (all crumbs are common: only the soft edge, nothing to uncover)
        Assert.AreEqual((0, 0, 0), CrumbLayout.Wipe(r, 2, 1, 0, 0.5, 2, 16, 18, 900));
    }
}
