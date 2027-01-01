namespace Twin.Tests;

// The F5 / F6 dialog with a filter in place of chosen items: the window itself.
[TestClass, DoNotParallelize]
public class TransferDialogTests
{
    private string _dir = "";
    [TestInitialize] public void Before()
    {
        _dir = TestFiles.NewDir();
        foreach (var f in new[] { @"from\1\a.jpg", @"from\2\a.jpg", @"from\b.txt" }) { var p = Path.Combine(_dir, f); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, f); File.SetCreationTime(p, new DateTime(2024, 2, 3)); }
        Directory.CreateDirectory(Path.Combine(_dir, "to"));
    }
    [TestCleanup] public void After() => Directory.Delete(_dir, true);

    private TransferDialog Open(List<string>? used = null) => new(new("Copy", "to the other panel:", new(), Path.Combine(_dir, "to"), Path.Combine(_dir, "to"))
    {
        Skip = true, Files = new(Path.Combine(_dir, "from"), "from", true, () => ["*.txt"], t => used?.Add(t), _ => { }),
    }) { Opacity = 0, StartPosition = FormStartPosition.Manual };

    [TestMethod] public void The_files_are_counted_and_OK_gives_them_with_their_new_places() => UiThread.Run(() =>
    {
        using var d = Open(); d.Show(); UiThread.Settle();
        d._filter.Text = "Media files";
        UiThread.Until(() => d._filter.Note == "2 files, 2 new", "counted: " + d._filter.Note);
        Assert.AreEqual(TransferFilter.MediaName, d._box.Text);
        d._ok.PerformClick(); UiThread.Settle();
        Assert.IsNotNull(d._result); Assert.IsTrue(d._result.Skip); Assert.HasCount(2, d._result.Found!); Assert.AreEqual(@"2024\2024-02\a.jpg", d._result.Where.Path(1));
    });

    [TestMethod] public void OK_before_they_are_found_waits_for_them_and_the_filter_is_remembered() => UiThread.Run(() =>
    {
        var used = new List<string>(); using var d = Open(used); d.Show(); UiThread.Settle();
        d._ok.PerformClick(); Assert.IsNull(d._result, "no filter yet");
        d._filter.Text = "*.txt"; d._ok.PerformClick(); Assert.IsNull(d._result);
        UiThread.Until(() => d._result != null, "closes by itself");
        Assert.AreEqual("b.txt", d._result!.Found!.Single().File.Name); CollectionAssert.AreEqual(new[] { "*.txt" }, used);
    });

    [TestMethod] public void No_files_nothing_to_do() => UiThread.Run(() =>
    {
        using var d = Open(); d.Show(); UiThread.Settle();
        d._filter.Text = "*.none"; UiThread.Until(() => d._filter.Note == "No files", "counted");
        d._ok.PerformClick(); Assert.IsNull(d._result); Assert.IsTrue(d.Visible);
    });
}
