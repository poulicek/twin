namespace Twin.Tests;

// What a transfer with a filter brought: where it is shown and how, and how it is found again in each kind of place.
[TestClass]
public class BroughtTests
{
    private string _dir = "";
    [TestInitialize] public void Before() => _dir = TestFiles.NewDir();
    [TestCleanup] public void After() => Directory.Delete(_dir, true);

    [TestMethod]
    [DataRow(@"C:\a", @"C:\b", true)] [DataRow(@"E:\DCIM", @"C:\b", true)] [DataRow(@"C:\a", @"E:\", false)] [DataRow(@"D:\Photos\2024", @"C:\b", false)]
    [DataRow(@"C:\a", @"d:\photos", true)] [DataRow(@"D:\Photos2", @"E:\DCIM", false)] [DataRow(@"D:\Photos", @"D:\Photos", false)] [DataRow("", "", true)]
    public void It_is_shown_in_the_panel_of_that_folder_or_the_other_one(string active, string other, bool inOther) => Assert.AreEqual(inOther, Brought.InOther(active, other, @"E:\", @"D:\Photos"));

    [TestMethod] public void Only_pictures_and_videos_are_tiles()
    {
        Assert.IsTrue(new Brought("Copied", [@"D:\a.jpg", @"onedrive:\x\b.MP4"]).OnlyMedia);
        Assert.IsFalse(new Brought("Copied", [@"D:\a.jpg", @"D:\b.txt"]).OnlyMedia); Assert.IsFalse(new Brought("Copied", []).OnlyMedia);
    }

    [TestMethod] public void After_a_copy_by_Windows_the_files_that_are_there_in_full_count()
    {
        string a = Path.Combine(_dir, "a.jpg"), b = Path.Combine(_dir, "b.jpg"); File.WriteAllText(a, "123"); File.WriteAllText(b, "1");
        CollectionAssert.AreEqual(new[] { a }, Brought.There([(a, 3), (b, 3), (Path.Combine(_dir, "c.jpg"), 3)]));
    }

    private static string Found(string root, Search.OnlineList? list, params string[] files)
    {
        var s = Search.Start(new(root, "Copied") { Brought = new("Copied", files) }, false, null, list); var l = new List<Entry>(); var end = DateTime.UtcNow.AddSeconds(20);
        while (s.Running) { Assert.IsTrue(DateTime.UtcNow < end); s.Take(l); Thread.Sleep(2); }
        Assert.IsNull(s.Error); return string.Join(" ", l.Select(s.PathOf).Order(StringComparer.Ordinal));
    }

    [TestMethod] public void Online_only_the_folders_they_went_to_are_read()
    {
        Search.OnlineList drive = d => d switch
        {
            @"onedrive:\x" => [new() { Name = "a.jpg" }, new() { Name = "old.jpg" }, new() { Name = "2024", IsDir = true }],
            @"onedrive:\x\2024" => [new() { Name = "b.jpg" }, new() { Name = "c.jpg" }],
            _ => throw new AssertFailedException(d),
        };
        Assert.AreEqual(@"onedrive:\x\2024\b.jpg onedrive:\x\a.jpg", Found(@"onedrive:\x", drive, @"onedrive:\x\a.jpg", @"onedrive:\x\2024\b.jpg"));
    }

    [TestMethod] public void In_an_archive_they_are_found_too()
    {
        var zip = TestFiles.Zip(Path.Combine(_dir, "z.zip"), "in/a.txt=1", "in/d/b.txt=2", "in/old.txt=3", "a.txt=4");
        Assert.AreEqual($@"{zip}\in\a.txt {zip}\in\d\b.txt", Found(zip + @"\in", null, zip + @"\in\a.txt", zip + @"\in\d\b.txt"));
    }

    [TestMethod] public void In_the_root_of_a_drive_nothing_is_cut_off() =>
        Assert.AreEqual("|a.jpg 2024|b.jpg", string.Join(" ", new Brought("Copied", [@"D:\a.jpg", @"D:\2024\b.jpg"]).ByFolder(@"D:\").Select(g => g.Key + "|" + string.Join(",", g.Value))));
}
