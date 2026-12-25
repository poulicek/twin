namespace Twin.Tests;

// When a drive is offered to be unlocked: DriveUnlock, and Navigation saying which place the user could not open.
[TestClass]
public class DriveUnlockTests
{
    [TestMethod] public void A_place_on_a_drive_names_its_drive()
    {
        Assert.AreEqual(@"D:\", DriveUnlock.RootOf(@"D:\")); Assert.AreEqual(@"d:\", DriveUnlock.RootOf(@"d:\photos\2024"));
        Assert.IsNull(DriveUnlock.RootOf("")); Assert.IsNull(DriveUnlock.RootOf(@"\\server\share\x")); Assert.IsNull(DriveUnlock.RootOf(@"onedrive:\x"));
    }

    [TestMethod] public void The_system_drive_is_not_locked() => Assert.IsFalse(DriveUnlock.Locked(Path.GetPathRoot(Environment.SystemDirectory)!));

    [TestMethod] public void Only_what_the_user_asked_for_is_refused()
    {
        var refused = new List<string>();
        var nav = new Navigation(p => p == @"C:\a" ? Task.FromResult((new List<Entry>(), 1L)) : Task.FromException<(List<Entry>, long)>(new IOException("locked")), _ => Task.FromResult<string?>(null));
        nav.Refused += refused.Add;
        nav.Start(@"E:\saved", @"C:\a");      // (the saved folder of a panel: nobody is asking now)
        Assert.IsEmpty(refused);
        nav.Go(@"D:\"); nav.Refresh();
        CollectionAssert.AreEqual(new[] { @"D:\" }, refused);
    }
}
