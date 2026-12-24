using Twin;

namespace Twin.Tests;

// Which menu a right click asks for, and what the Explorer menu is for.
public sealed partial class QuickMenuTests
{
    [TestMethod] public void A_right_click_asks_for_one_of_the_menus()
    {
        Assert.AreEqual(MenuKind.Quick, QuickMenu.Which(ContextKind.Quick, false, false, false, true));
        Assert.AreEqual(MenuKind.Shell, QuickMenu.Which(ContextKind.Full, false, false, false, true));
        Assert.AreEqual(MenuKind.Quick, QuickMenu.Which(ContextKind.Directory, online: true, false, false, false));
        Assert.AreEqual(MenuKind.Drive, QuickMenu.Which(ContextKind.Drive, false, false, false, onDrive: true));
        foreach (var (online, zip, results, onDrive) in new[] { (true, false, false, true), (false, true, false, true), (false, false, true, true), (false, false, false, false) })
            Assert.AreEqual(MenuKind.None, QuickMenu.Which(ContextKind.Drive, online, zip, results, onDrive));
    }

    [TestMethod] public void Sign_out_and_Git_rows_are_asked_for_where_they_can_be()
    {
        Assert.IsTrue(QuickMenu.AsksSignOut(false, online: true)); Assert.IsFalse(QuickMenu.AsksSignOut(drive: true, true)); Assert.IsFalse(QuickMenu.AsksSignOut(false, false));
        Assert.IsTrue(QuickMenu.AsksGit(false, false, false));
        Assert.IsFalse(QuickMenu.AsksGit(true, false, false) || QuickMenu.AsksGit(false, true, false) || QuickMenu.AsksGit(false, false, true));
    }

    [TestMethod] public void The_Explorer_menu_is_for_items_of_one_folder_or_the_folder_shown()
    {
        CollectionAssert.AreEqual(new[] { @"C:\x" }, QuickMenu.Shell(@"C:\x", []).Paths!.ToArray());
        Assert.AreEqual((null, null), QuickMenu.Shell("", []));
        CollectionAssert.AreEqual(new[] { @"C:\x\a", @"c:\X\b\" }, QuickMenu.Shell(@"C:\x", [@"C:\x\a", @"c:\X\b\"]).Paths!.ToArray());
        var (paths, problem) = QuickMenu.Shell("", [@"C:\x\a", @"C:\y\b"]);
        Assert.IsNull(paths); StringAssert.Contains(problem, "one folder");
    }
}
