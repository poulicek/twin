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

    // An import: E:\ is the folder "from" here.
    private TransferDialog Import(List<string> used, bool unasked = false, Action<bool>? offer = null) => new(new("Import", "to the folder:", new(), "", "")
    {
        Skip = true, Files = new(Path.Combine(_dir, "from"), @"E:\", true, () => [], _ => { }, _ => { }),
        To = new(() => used, null, TransferFilter.MediaName, t => used.Remove(t), true, offer ?? (_ => { }), unasked),
    }) { Opacity = 0, StartPosition = FormStartPosition.Manual };

    [TestMethod] public void An_import_goes_to_the_folder_used_last_with_one_press() => UiThread.Run(() =>
    {
        bool? offer = null; var to = Path.Combine(_dir, "to");
        using var d = Import([to], unasked: true, on => offer = on); d.Show(); UiThread.Settle();
        Assert.AreEqual(to, d._dest.Text); 
        UiThread.Until(() => d._filter.Note == "2 files, 2 new", "counted: " + d._filter.Note);
        d._offer.PerformClick(); Assert.IsFalse(offer);
        d._ok.PerformClick(); UiThread.Settle();
        Assert.IsNotNull(d._result); Assert.AreEqual(to, d._result.Root); Assert.AreEqual(TransferFilter.MediaName, d._result.Name); Assert.HasCount(2, d._result.Found!);
    });

    [TestMethod] public void An_offer_leaves_the_keyboard_where_it_is() => UiThread.Run(() =>
    {
        using var twin = new Form { Opacity = 0, StartPosition = FormStartPosition.Manual }; var box = new TextBox(); twin.Controls.Add(box); twin.Show(); twin.Activate(); box.Focus(); UiThread.Settle();
        var had = Form.ActiveForm; bool focused = box.Focused;
        using var d = Import([Path.Combine(_dir, "to")], unasked: true); d.Show(twin); UiThread.Settle();
        UiThread.Until(() => d._filter.Note == "2 files, 2 new", "counted");
        Assert.AreSame(had, Form.ActiveForm); Assert.AreEqual(focused, box.Focused); Assert.IsTrue(focused, "the test had the keyboard");
        d.Activate(); UiThread.Until(() => d._ok.Focused, "then OK has it: " + d.ActiveControl);
    });

    [TestMethod] public void An_import_asks_for_a_folder_and_never_makes_one() => UiThread.Run(() =>
    {
        using var d = Import([]); d.Show(); UiThread.Settle();
        UiThread.Until(() => d._dest.Note == "Choose a folder", "said: " + d._dest.Note);
        d._ok.PerformClick(); UiThread.Settle(); Assert.IsNull(d._result);
        var gone = Path.Combine(_dir, "gone"); d._dest.Text = gone; d._ok.PerformClick();
        UiThread.Until(() => d._dest.Note == "Folder not found", "said: " + d._dest.Note);
        Assert.IsNull(d._result); Assert.IsTrue(d.Visible); Assert.IsFalse(Directory.Exists(gone));
        d._dest.Text = Path.Combine(_dir, "from"); UiThread.Until(() => d._dest.Note == "On the card itself", "said: " + d._dest.Note);
        d._dest.Text = Path.Combine(_dir, "to"); d._ok.PerformClick();      // at once: it waits until the folder is looked at
        UiThread.Until(() => d._result != null, "closes by itself"); Assert.AreEqual(Path.Combine(_dir, "to"), d._result!.Root);
    });

    [TestMethod] public void No_files_nothing_to_do() => UiThread.Run(() =>
    {
        using var d = Open(); d.Show(); UiThread.Settle();
        d._filter.Text = "*.none"; UiThread.Until(() => d._filter.Note == "No files", "counted");
        d._ok.PerformClick(); Assert.IsNull(d._result); Assert.IsTrue(d.Visible);
    });
}
