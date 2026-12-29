using Twin;

namespace Twin.Tests;

// What opened a menu looks active until it is gone.
[TestClass]
public class MenuOpenerTests
{
    [TestMethod] public void Lit_until_the_menu_is_gone_and_not_while_the_picked_entry_runs()
    {
        var log = new List<string>();
        MenuOpener.Lit(on => log.Add(on ? "lit" : "off"), () => { log.Add("menu"); MenuOpener.MenuGone(); log.Add("entry"); });
        CollectionAssert.AreEqual(new[] { "lit", "menu", "off", "entry" }, log);
        MenuOpener.MenuGone();      // a menu that nothing lit opened
        Assert.AreEqual(4, log.Count);
    }

    [TestMethod] public void Off_again_where_no_menu_came_or_it_failed()
    {
        bool lit = false;
        MenuOpener.Lit(on => lit = on, () => Assert.IsTrue(lit));
        Assert.IsFalse(lit);
        Assert.ThrowsExactly<InvalidOperationException>(() => MenuOpener.Lit(on => lit = on, () => throw new InvalidOperationException()));
        Assert.IsFalse(lit);
    }
}
