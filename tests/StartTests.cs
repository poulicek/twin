using System.Reflection;

namespace Twin.Tests;

// The start of the window with a panel whose first place is slow.
[TestClass, DoNotParallelize]
public class StartTests
{
    [TestMethod] public void Only_a_slow_start_says_that_a_folder_of_this_PC_is_loading()
    {
        Assert.IsNull(PaneView.LoadingNote(@"C:\a\b", lateStart: false));
        Assert.AreEqual("Loading b…", PaneView.LoadingNote(@"C:\a\b", lateStart: true));
        Assert.AreEqual("Loading from OneDrive…", PaneView.LoadingNote(@"onedrive:\a", lateStart: false));
    }

    [TestMethod] public void A_panel_shown_before_its_list_says_so_until_the_list_is_there() => UiThread.Run(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "st" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
        try
        {
            using var f = new Unseen { Width = 600, Height = 500 }; var p = new PaneView { Dock = DockStyle.Fill }; f.Controls.Add(p); f.Show();
            string Note() => (string)typeof(PaneView).GetField("_busyText", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(p)!;
            p.Start(dir, dir);
            Assert.AreEqual("", Note());
            p.ShownEarly();      // (the list comes through the messages of this thread, so it cannot be there yet)
            Assert.AreEqual("Loading " + Path.GetFileName(dir) + "…", Note());
            Assert.AreEqual(dir, ((PaneLocation)typeof(PaneView).GetField("_loc", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(p)!).Path, "the address row names it");
            UiThread.Until(() => p.Items.Any(e => e.Name == "a.txt"), "listed");
            Assert.AreEqual("", Note());
            p.ShownEarly();
            Assert.AreEqual("", Note(), "a panel with its list says nothing");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    });
}
