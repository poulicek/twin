using Twin;

namespace Twin.Tests;

// The keys of the F3 text while it is only read.
[TestClass]
public class ReadKeysTests
{
    private const Keys C = Keys.Control, S = Keys.Shift, A = Keys.Alt;

    [TestMethod] public void F2_edits_and_the_arrows_scroll()
    {
        Assert.AreEqual(ReadKey.Edit, ReadKeys.Of(Keys.F2, false));
        Assert.AreEqual(ReadKey.LineDown, ReadKeys.Of(Keys.Down, false));
        Assert.AreEqual(ReadKey.PageDown, ReadKeys.Of(Keys.Space, false));
        Assert.AreEqual(ReadKey.Top, ReadKeys.Of(Keys.Home, false));
    }

    // A slip of the hand must not delete, cut or paste files, nor open one.
    [TestMethod] [DataRow(Keys.Delete)] [DataRow(S | Keys.Delete)] [DataRow(C | Keys.X)] [DataRow(C | Keys.V)] [DataRow(S | Keys.Insert)] [DataRow(Keys.Back)] [DataRow(Keys.Enter)]
    [DataRow(Keys.A)] [DataRow(S | Keys.D)] [DataRow(Keys.Multiply)] [DataRow(C | Keys.Z)]
    public void What_would_change_a_text_does_nothing(Keys key) => Assert.AreEqual(ReadKey.Nothing, ReadKeys.Of(key, false));

    [TestMethod] [DataRow(Keys.Left)] [DataRow(Keys.Right)] [DataRow(Keys.Tab)] [DataRow(Keys.Escape)] [DataRow(Keys.F3)] [DataRow(Keys.F5)] [DataRow(Keys.F8)] [DataRow(S | Keys.F6)]
    [DataRow(C | S | Keys.E)] [DataRow(A | Keys.F1)] [DataRow(C | Keys.P)]
    public void The_rest_is_for_the_list_and_the_window(Keys key) => Assert.AreEqual(ReadKey.Host, ReadKeys.Of(key, false));

    [TestMethod] public void While_the_find_bar_is_open_F3_goes_on_and_Esc_closes_it()
    {
        Assert.AreEqual(ReadKey.Next, ReadKeys.Of(Keys.F3, true));
        Assert.AreEqual(ReadKey.Previous, ReadKeys.Of(S | Keys.F3, true));
        Assert.AreEqual(ReadKey.CloseFind, ReadKeys.Of(Keys.Escape, true));
    }

    [TestMethod] public void Text_is_selected_and_copied()
    {
        Assert.AreEqual(ReadKey.Box, ReadKeys.Of(S | Keys.Right, false));
        Assert.AreEqual(ReadKey.Box, ReadKeys.Of(C | S | Keys.Right, false));
        Assert.AreEqual(ReadKey.Copy, ReadKeys.Of(C | Keys.C, false));
        Assert.AreEqual(ReadKey.SelectAll, ReadKeys.Of(C | Keys.A, false));
    }
}
