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

    [TestMethod] public void The_list_goes_away_by_a_click_beside_it_and_comes_back_in_the_field() => UiThread.Run(() =>
    {
        void Click(Control c, int msg = 0x201) { SendMessage(c.Handle, msg, 1, 0x20002); SendMessage(c.Handle, 0x202, 0, 0x20002); UiThread.Settle(); }
        void Press(Control c, Keys k) { var m = new Message { HWnd = c.Handle, Msg = 0x100, WParam = (nint)k }; if (!c.PreProcessMessage(ref m)) SendMessage(c.Handle, 0x100, (nint)k, 1); UiThread.Settle(); }
        using var d = Open(); d.Show(); d.Activate(); UiThread.Settle();
        Assert.IsTrue(d._filter.Input.Focused); Assert.IsTrue(d.Listed, "offered at once");
        Click(d); Assert.IsFalse(d.Listed, "beside it"); Assert.IsTrue(d._filter.Input.Focused, "the field keeps the keyboard");
        Click(d._filter.Input); Assert.IsTrue(d.Listed, "a click in the field");
        Click(d); Press(d._filter.Input, Keys.Down); Assert.IsTrue(d.Listed, "Down");
        Press(d._filter.Input, Keys.F4); Assert.IsFalse(d.Listed); Press(d._filter.Input, Keys.F4); Assert.IsTrue(d.Listed);
        Click(d); d._box.Input.Focus(); UiThread.Settle(); Assert.IsTrue(d.Listed, "another field has its own");
        Click(d); d._box.Text = "a"; UiThread.Settle(); Assert.IsFalse(d.Listed, "typing leaves it away");
        d._box.Text = "["; d._box.Input.SelectionStart = 1; Press(d._box.Input, Keys.Right); SendMessage(d._box.Input.Handle, 0x101, (nint)Keys.Right, 1); UiThread.Settle(); Assert.IsTrue(d.Listed, "the variables");
        d._skip.Focus(); UiThread.Settle(); Assert.IsFalse(d.Listed, "on a button");
    });
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint SendMessage(nint h, int msg, nint w, nint l);

    [TestMethod] public void No_files_nothing_to_do() => UiThread.Run(() =>
    {
        using var d = Open(); d.Show(); UiThread.Settle();
        d._filter.Text = "*.none"; UiThread.Until(() => d._filter.Note == "No files", "counted");
        d._ok.PerformClick(); Assert.IsNull(d._result); Assert.IsTrue(d.Visible);
    });
}
