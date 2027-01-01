namespace Twin.Tests;

// Folder to folder with "Skip existing", on real files.
[TestClass]
public class SkipCopyTests
{
    private string _dir = "";
    private string From => Path.Combine(_dir, "from");
    private string To => Path.Combine(_dir, "to");
    [TestInitialize] public void Before() { _dir = TestFiles.NewDir(); Directory.CreateDirectory(From); Directory.CreateDirectory(To); }
    [TestCleanup] public void After() { foreach (var f in Directory.GetFiles(_dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(_dir, true); }

    private void Put(params string[] files) { foreach (var f in files) { var p = Path.Combine(_dir, f.Split('=')[0]); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, f.Split('=')[1]); } }
    private SkipCopy.Item I(string from, string to) => new(Path.Combine(From, from), Directory.Exists(Path.Combine(From, from)), Path.Combine(To, to));
    private static string Counts(SkipCopy.Result r) => $"{r.Done} {r.Skipped} {r.Renamed} {r.Failed.Count} {r.Left}";

    [TestMethod] public void Two_folders_of_a_card_with_the_same_names_lose_no_picture()
    {
        Put(@"from\100\a.jpg=one", @"from\101\a.jpg=two", @"from\102\a.jpg=one");
        var items = new[] { I(@"100\a.jpg", @"2024\a.jpg"), I(@"101\a.jpg", @"2024\a.jpg"), I(@"102\a.jpg", @"2024\a.jpg") };
        var r = SkipCopy.Run(items, false); Assert.AreEqual("2 1 1 0 0", Counts(r));
        CollectionAssert.AreEqual(new[] { Path.Combine(To, @"2024\a.jpg"), Path.Combine(To, @"2024\a (2).jpg") }, r.Arrived);
        Assert.AreEqual(@"2024\a (2).jpg=two 2024\a.jpg=one", TestFiles.Show(To));
        Assert.AreEqual("0 3 0 0 0", Counts(SkipCopy.Run(items, false)), "the second time there is nothing to do");
        Assert.AreEqual(@"2024\a (2).jpg=two 2024\a.jpg=one", TestFiles.Show(To));
    }

    [TestMethod] public void A_move_takes_only_what_arrived()
    {
        Put(@"from\a=1", @"from\b=2", @"from\c=3", @"to\a=1", @"to\b=other");
        File.SetAttributes(Path.Combine(From, "c"), FileAttributes.ReadOnly);
        Assert.AreEqual("2 1 1 0 0", Counts(SkipCopy.Run([I("a", "a"), I("b", "b"), I("c", "c")], true)));
        Assert.AreEqual("a=1", TestFiles.Show(From)); Assert.AreEqual("a=1 b (2)=2 b=other c=3", TestFiles.Show(To));
    }

    [TestMethod] public void A_folder_goes_into_the_one_that_is_there_and_moving_leaves_what_was_skipped()
    {
        Put(@"from\d\a=1", @"from\d\in\b=2", @"to\d\a=1"); Directory.CreateDirectory(Path.Combine(From, @"d\empty"));
        Assert.AreEqual("1 1 0 0 0", Counts(SkipCopy.Run([I("d", "d")], true)));
        Assert.AreEqual(@"d\a=1", TestFiles.Show(From)); Assert.AreEqual(@"d\a=1 d\in\b=2", TestFiles.Show(To));
        Assert.IsTrue(Directory.Exists(Path.Combine(To, @"d\empty"))); Assert.IsFalse(Directory.Exists(Path.Combine(From, @"d\in")));
    }

    [TestMethod] public void A_folder_does_not_go_into_itself_and_a_file_onto_itself_is_there_already()
    {
        Put(@"from\d\a=1", @"from\f=1");
        var r = SkipCopy.Run([new(Path.Combine(From, "d"), true, Path.Combine(From, @"d\x")), new(Path.Combine(From, "f"), false, Path.Combine(From, "f"))], true);
        Assert.AreEqual("0 1 0 1 0", Counts(r)); Assert.AreEqual(@"d\a=1 f=1", TestFiles.Show(From));
    }

    [TestMethod] public void One_that_is_gone_is_said_and_the_others_go_on()
    {
        Put(@"from\b=2"); var r = SkipCopy.Run([I("a", "a"), I("b", "b")], false);
        Assert.AreEqual("1 0 0 1 0", Counts(r)); Assert.AreEqual("a", r.Failed[0].Name);
    }

    [TestMethod] public void The_time_of_the_file_goes_along_and_no_temporary_file_is_left()
    {
        Put(@"from\a=1"); var day = new DateTime(2020, 1, 2, 3, 4, 6); File.SetLastWriteTime(Path.Combine(From, "a"), day);
        SkipCopy.Run([I("a", "a")], false);
        Assert.AreEqual(day, File.GetLastWriteTime(Path.Combine(To, "a"))); Assert.HasCount(1, Directory.GetFiles(To));
    }

    private sealed class StopAt(int reports) : IWorkProgress { private int _n; public void Report(long done, long total) => _n++; public bool Cancelled => _n >= reports; }

    [TestMethod] public void Stopped_it_leaves_no_half_file()
    {
        File.WriteAllBytes(Path.Combine(From, "a"), new byte[8_000_000]); Put(@"from\b=2");
        var r = SkipCopy.Run([I("a", "a"), I("b", "b")], false, new StopAt(2));
        Assert.IsTrue(r.Cancelled); Assert.AreEqual(2, r.Left); Assert.HasCount(0, Directory.GetFiles(To)); Assert.HasCount(2, Directory.GetFiles(From));
    }
}
