namespace Twin.Tests;

// Digits and punctuation that go to a folder (hot paths, favourites, the other panel's folder, home, terminal): Commands.JumpOf.
[TestClass]
public class JumpKeysTests
{
    private const Keys C = Keys.Control, S = Keys.Shift, A = Keys.Alt;

    // a layout where OemPeriod types '.', Oem1 ';' and Oem2 '/'
    private static (Jump, int) Of(Keys k, bool quick = false) =>
        Commands.JumpOf(k, c => (k & Keys.KeyCode) switch { Keys.OemPeriod => c == '.', Keys.Oem1 => c == ';', Keys.Oem2 => c == '/', _ => false }, quick);

    [TestMethod] public void Digits_go_to_hot_paths_and_favourites()
    {
        Assert.AreEqual((Jump.HotGo, 3), Of(C | Keys.D3));
        Assert.AreEqual((Jump.HotGo, 3), Of(S | Keys.D3));
        Assert.AreEqual((Jump.HotOther, 3), Of(C | A | Keys.D3));
        Assert.AreEqual((Jump.HotSet, 3), Of(C | A | S | Keys.D3));
        Assert.AreEqual((Jump.Favorite, 3), Of(C | S | Keys.D3));
        Assert.AreEqual(Jump.None, Of(Keys.D3).Item1);
    }

    [TestMethod] public void Shift_and_a_digit_is_text_while_a_name_is_typed_and_with_Alt()
    {
        Assert.AreEqual(Jump.None, Of(S | Keys.D3, quick: true).Item1);
        Assert.AreEqual(Jump.None, Of(S | A | Keys.D3).Item1);
        Assert.AreEqual(Jump.HotGo, Of(C | Keys.D3, quick: true).Item1);
    }

    [TestMethod] public void Punctuation_is_matched_by_the_character_it_types()
    {
        Assert.AreEqual(Jump.OtherFolder, Of(C | Keys.OemPeriod).Item1);
        Assert.AreEqual(Jump.Home, Of(C | Keys.Oem1).Item1);
        Assert.AreEqual(Jump.Terminal, Of(C | Keys.Oem2).Item1);
        Assert.AreEqual(Jump.None, Of(C | S | Keys.OemPeriod).Item1);
        Assert.AreEqual(Jump.Terminal, Of(Keys.Divide).Item1);
        Assert.AreEqual(Jump.None, Of(Keys.Divide, quick: true).Item1);      // (Num / is typed into the name)
        Assert.AreEqual(Jump.Terminal, Of(C | Keys.Divide, quick: true).Item1);
    }

    [TestMethod] public void With_one_panel_only_what_involves_the_other_panel_does_nothing()
    {
        Assert.IsTrue(Commands.NeedsOther(Jump.HotOther)); Assert.IsTrue(Commands.NeedsOther(Jump.OtherFolder));
        foreach (var j in new[] { Jump.HotGo, Jump.HotSet, Jump.Favorite, Jump.Home, Jump.Terminal }) Assert.IsFalse(Commands.NeedsOther(j), j.ToString());
    }

    [TestMethod] public void Help_shows_the_keys_that_run()
    {
        Assert.AreEqual("Ctrl+.", Commands.JumpKey(Jump.OtherFolder)); Assert.AreEqual("Ctrl+;", Commands.JumpKey(Jump.Home));
        foreach (var j in Enum.GetValues<Jump>().Where(j => j != Jump.None)) Assert.AreNotEqual("", Commands.JumpKey(j), j.ToString());
    }
}
