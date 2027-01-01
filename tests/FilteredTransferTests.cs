namespace Twin.Tests;

// F5 / F6 on ".." from the key to what the panels show after it: the dialog is answered, the files are copied, what arrived is shown in the other panel.
[TestClass, DoNotParallelize]
public class FilteredTransferTests
{
    private static void Transfer(Action<Action<bool, string, bool>, PaneView, PaneView, string> test) => UiThread.Run(() =>
    {
        var dir = TestFiles.NewDir();
        try
        {
            foreach (var f in new[] { @"from\1\a.jpg", @"from\2\b.mp4", @"from\c.txt", @"to\old.jpg" }) { var p = Path.Combine(dir, f); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, f); File.SetCreationTime(p, new(2024, 2, 3)); }
            using var w = new Form { Width = 900, Height = 600 };
            PaneView l = new() { Bounds = new(0, 0, 440, 550) }, r = new() { Bounds = new(440, 0, 440, 550) };
            w.Controls.Add(l); w.Controls.Add(r); w.Show();
            l.Navigate(Path.Combine(dir, "from")); r.Navigate(Path.Combine(dir, "to"));
            UiThread.Until(() => l.Items.Any(e => e.Name == "c.txt") && r.Items.Any(e => e.Name == "old.jpg"), "listed");
            var work = new RunningWork(); var files = new FileCommands(w, () => l, p => p == l ? r : l, gone => { l.Refresh2(gone); r.Refresh2(gone); }, work) { Kept = new Settings() };
            test((move, filter, skip) =>
            {
                using var answer = new System.Windows.Forms.Timer { Interval = 20 }; bool typed = false;      // (the dialog is modal: it is answered from its own message loop)
                answer.Tick += (_, _) =>
                {
                    if (Application.OpenForms.OfType<TransferDialog>().FirstOrDefault() is not { } d) return;
                    if (!typed) { typed = true; if (!skip) d._skip.PerformClick(); d._filter.Text = filter; }
                    else if (d._filter.Note.Contains("new") || d._filter.Note.Contains("file")) d._ok.PerformClick();
                };
                answer.Start(); files.CopyMove(move); UiThread.Until(() => !work.Any, "done"); Assert.IsNull(work.Problem);
            }, l, r, dir);
        }
        finally { Directory.Delete(dir, true); }
    });

    private static string Names(PaneView p) => string.Join(" ", p.Items.Where(e => !e.IsUp).Select(e => e.Name).Order());
    private static void Shown(PaneView p, string names) => UiThread.Until(() => p.InBrought && Names(p) == names, names);

    [TestMethod] public void Copied_pictures_and_videos_are_tiles_in_the_other_panel_and_the_next_copy_goes_there_too() => Transfer((go, l, r, dir) =>
    {
        go(false, "Media files", true); Shown(r, "a.jpg b.mp4"); Assert.IsTrue(r.Tiles); Assert.IsFalse(l.InResults);
        Assert.AreEqual(Path.Combine(dir, "to"), r.Path);
        go(false, "*.txt", true); Shown(r, "c.txt"); Assert.IsFalse(r.Tiles);
        r.EndSearch(true); UiThread.Until(() => !r.InResults && Names(r).Contains("old.jpg"), "the folder itself");
    });

    [TestMethod] public void Moved_by_Windows_with_other_files_among_them_they_are_a_list() => Transfer((go, _, r, dir) =>
    {
        go(true, "*.txt;*.jpg", false); Shown(r, "a.jpg c.txt"); Assert.IsFalse(r.Tiles); Assert.IsFalse(File.Exists(Path.Combine(dir, @"from\c.txt")));
    });
}
