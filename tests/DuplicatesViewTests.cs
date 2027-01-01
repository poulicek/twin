namespace Twin.Tests;

// The search for duplicates in a panel: tiles of their own, the extra copies marked, what has no copy any more drops out.
[TestClass]
[DoNotParallelize]
public class DuplicatesViewTests
{
    private static void WithPanel(Action<PaneView, string> test) => UiThread.Run(() =>
    {
        var dir = TestFiles.NewDir();
        try
        {
            void Put(string name, int size, int seed, int day)
            {
                var p = Path.Combine(dir, name); Directory.CreateDirectory(Path.GetDirectoryName(p)!);
                var b = new byte[size]; new Random(seed).NextBytes(b); File.WriteAllBytes(p, b);
                File.SetCreationTime(p, new(2024, 1, day)); File.SetLastWriteTime(p, new(2024, 1, day));
            }
            Put("a.jpg", 5000, 1, 2); Put(@"sub\a.jpg", 5000, 1, 1); Put(@"sub\b.jpg", 5000, 1, 3); Put("x.zip", 900, 2, 1); Put("y.zip", 900, 2, 2); Put("alone.jpg", 700, 3, 1);
            using var f = new Form { Width = 900, Height = 600 };
            var l = new PaneView { Bounds = new(0, 0, 880, 550) };
            f.Controls.Add(l); f.Show();
            l.Navigate(dir); UiThread.Until(() => l.Items.Any(e => e.Name == "a.jpg"), "listed");
            l.BeginSearch(Duplicates.Query); Found(l, 5);
            UiThread.Until(() => l.Items.Any(e => e.Sel), "the extra copies are marked by themselves");
            test(l, dir);
        }
        finally { Directory.Delete(dir, true); }
    });

    private static void Found(PaneView l, int n) => UiThread.Until(() => l.InDuplicates && l.Items.Count == n && !Running(l), n + " found");
    private static bool Running(PaneView l) => (bool)typeof(Search).GetProperty("Running")!.GetValue(typeof(PaneView).GetField("_results", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(l))!;
    private static string Show(IEnumerable<Entry> l) => string.Join(" ", l.Select(PaneList.Key));

    [TestMethod] public void Every_kind_is_a_tile_and_the_tiles_go_with_the_search() => WithPanel((l, _) =>
    {
        Assert.IsTrue(l.Tiles); Assert.AreEqual(@"sub\a.jpg a.jpg sub\b.jpg x.zip y.zip", Show(l.Items));
        l.EndSearch(true); UiThread.Until(() => l.Items.Any(e => e.Name == "sub"), "the folder again");
        Assert.IsFalse(l.Tiles);
    });

    [TestMethod] public void The_list_chosen_by_the_user_stays_when_the_search_runs_again() => WithPanel((l, _) =>
    {
        l.ToggleTiles(); Assert.IsFalse(l.Tiles); Assert.HasCount(5, l.Items);
        l.ClearSelection(); l.Items[0].Sel = true;
        l.Reload(); Found(l, 5); Assert.IsFalse(l.Tiles);
        UiThread.Settle(); Assert.AreEqual(@"sub\a.jpg", Show(l.Targets()), "and so do the marks of the user");
    });

    [TestMethod] public void The_marked_copies_are_deleted_and_what_is_left_alone_drops_out() => WithPanel((l, dir) =>
    {
        Assert.AreEqual(@"a.jpg sub\b.jpg y.zip", Show(l.Targets()));
        l.SelectAllItems(true); var none = l.Deletable(l.Targets()); UiThread.Wait(none); Assert.HasCount(0, none.Result);
        l.ClearSelection(); l.MarkExtraCopies(); UiThread.Until(() => l.Items.Any(e => e.Sel), "marked again");
        File.Delete(Path.Combine(dir, "y.zip")); l.Refresh2();
        UiThread.Until(() => l.Items.Count == 3, "x.zip has no copy any more");
        Assert.AreEqual(@"sub\a.jpg a.jpg sub\b.jpg", Show(l.Items));
        File.Delete(Path.Combine(dir, "a.jpg")); File.Delete(Path.Combine(dir, @"sub\b.jpg")); l.Refresh2();
        UiThread.Until(() => l.Items.Count == 0, "nothing is left"); Assert.IsTrue(File.Exists(Path.Combine(dir, @"sub\a.jpg")));
    });

    // The oldest has gone or was changed behind Twin's back: the next one stays.
    [TestMethod] public void The_copy_that_stays_is_looked_up_on_the_disk() => WithPanel((l, dir) =>
    {
        File.Delete(Path.Combine(dir, @"sub\a.jpg")); File.AppendAllText(Path.Combine(dir, "y.zip"), "changed");
        l.ClearSelection(); l.MarkExtraCopies(); UiThread.Until(() => l.Items.Any(e => e.Sel), "marked");
        Assert.AreEqual(@"sub\b.jpg", Show(l.Targets().Where(e => e.Sel)));
    });
}
