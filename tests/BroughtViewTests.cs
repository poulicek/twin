namespace Twin.Tests;

// What a transfer with a filter brought, shown in a panel: the files of all folders together, without taking the keyboard.
[TestClass]
[DoNotParallelize]
public class BroughtViewTests
{
    private static void WithPanel(Action<PaneView, TextBox, string> test) => UiThread.Run(() =>
    {
        var dir = TestFiles.NewDir();
        try
        {
            void Put(string name, int day) { var p = Path.Combine(dir, name); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, name); File.SetLastWriteTime(p, new(2024, 1, day)); }
            Put(@"2024\01\z.jpg", 1); Put(@"2024\02\a.mp4", 2); Put(@"2024\02\old.jpg", 3); Put("root.jpg", 4); Put("x.txt", 5); Put(@"from\n.txt", 6);
            using var f = new Form { Width = 900, Height = 600 };
            var l = new PaneView { Bounds = new(0, 0, 880, 500) }; var box = new TextBox { Top = 510 };
            f.Controls.Add(l); f.Controls.Add(box); f.Show();
            l.Navigate(Path.Combine(dir, "from")); UiThread.Until(() => l.Items.Any(e => e.Name == "n.txt"), "listed");
            box.Focus(); test(l, box, dir);
        }
        finally { Directory.Delete(dir, true); }
    });

    private static void Shown(PaneView l, string what) => UiThread.Until(() => l.InBrought && Show(l) == what, what);
    private static string Show(PaneView l) => string.Join(" ", l.Items.Select(PaneList.Key));
    private static string[] In(string dir, params string[] names) => names.Select(n => Path.Combine(dir, n)).ToArray();
    private const string All = @"2024\01\z.jpg 2024\02\a.mp4 root.jpg";

    [TestMethod] public void The_files_of_all_folders_are_tiles_in_the_order_they_were_taken() => WithPanel((l, box, dir) =>
    {
        bool had = box.Focused;
        l.ShowBrought(dir, new("Copied", In(dir, "root.jpg", @"2024\02\a.mp4", @"2024\01\z.jpg"))); Shown(l, All);
        Assert.IsTrue(l.Tiles); Assert.AreEqual(had, box.Focused, "the keys stay where they were");
        l.GoHistory(true, 0); UiThread.Until(() => !l.InResults && l.Items.Any(e => e.Name == "n.txt"), "back"); Assert.IsFalse(l.Tiles);
        l.GoHistory(false, 0); Shown(l, All); Assert.IsTrue(l.Tiles);
        File.Delete(Path.Combine(dir, "root.jpg")); l.Reload(); Shown(l, @"2024\01\z.jpg 2024\02\a.mp4");
        l.EndSearch(true); UiThread.Until(() => l.Items.Any(e => e.Name == "from"), "the folder itself"); Assert.IsFalse(l.Tiles);
    });

    [TestMethod] public void With_another_file_among_them_it_is_a_list_by_name_and_a_folder_that_is_gone_is_left_out() => WithPanel((l, _, dir) =>
    {
        l.ShowBrought(dir, new("Moved", In(dir, "x.txt", "root.jpg", @"2024\02\a.mp4", @"gone\b.txt"))); Shown(l, @"2024\02\a.mp4 root.jpg x.txt"); Assert.IsFalse(l.Tiles);
    });

    [TestMethod] public void The_next_transfer_takes_the_place_of_the_one_before() => WithPanel((l, _, dir) =>
    {
        l.ShowBrought(dir, new("Copied", In(dir, "x.txt"))); Shown(l, "x.txt");
        l.ShowBrought(dir, new("Copied", In(dir, "root.jpg"))); Shown(l, "root.jpg"); Assert.IsTrue(l.Tiles);
    });
}
