namespace Twin.Tests;

// The settings file with several windows, and the places saved in it.
[TestClass]
public class SettingsTests
{
    private string _dir = "", _file = "";
    [TestInitialize] public void Before() { _dir = Directory.CreateTempSubdirectory("twin-set").FullName; _file = Path.Combine(_dir, "settings.json"); }
    [TestCleanup] public void After() => Directory.Delete(_dir, true);
    private Settings Load() => Settings.Load(_file);

    [TestMethod] public void Two_windows_keep_each_others_places()
    {
        var a = Load(); var b = Load(); var pa = new SavedPlaces(a); var pb = new SavedPlaces(b);
        Assert.AreEqual(1, pa.Add(@"C:\one", null)); Assert.AreEqual(2, pb.Add(@"C:\two", "Two")); pa.SetHome(@"C:\h"); pb.SetHot(3, @"C:\hot");
        a.Change(s => s.W = 900); b.Change(s => s.W = 800);      // closing
        var c = Load();
        CollectionAssert.AreEqual(new[] { @"C:\one", @"C:\two" }, c.Favorites); Assert.AreEqual(@"C:\h", c.HomePath); Assert.AreEqual(@"C:\hot", c.HotPaths["3"]); Assert.AreEqual(800, c.W); Assert.AreEqual("Two", c.FavoriteNames[@"C:\two"]);
        a.Refresh(); Assert.AreEqual(@"C:\two", pa.FavoriteAt(2));
        pa.Remove(@"C:\one"); b.Refresh(); Assert.IsFalse(pb.IsFavorite(@"C:\one"));
        a.Change(s => s.SkipInFilter = false); b.Refresh(); Assert.IsFalse(b.SkipInFilter);
    }

    [TestMethod] public void The_file_is_written_as_the_plain_serializer_writes_it()
    {
        Load().Change(s => { s.Favorites.Add(@"C:\\Příliš <a>"); s.HotPaths["3"] = @"C:\hot"; s.OnlineMounts.Add(new() { Name = "A" }); s.FilePatterns.Add(new() { Text = "[Y]", Uses = 2, Last = new DateTime(2020, 1, 2, 3, 4, 5) }); });
        Assert.AreEqual(System.Text.Json.JsonSerializer.Serialize(Load(), new System.Text.Json.JsonSerializerOptions { WriteIndented = true }), File.ReadAllText(_file));
    }

    [TestMethod] public void A_damaged_file_is_put_aside()
    {
        File.WriteAllText(_file, "{ \"Favorites\": [ \"C:\\\\x\""); var s = Load();
        Assert.IsNotNull(s.Problem); s.Change(x => x.W = 5);
        StringAssert.Contains(File.ReadAllText(Path.Combine(_dir, "settings.damaged.json")), "C:\\\\x"); Assert.AreEqual(5, Load().W);
    }

    [TestMethod] public void A_file_that_cannot_be_read_is_not_overwritten_and_the_change_is_made_up_for()
    {
        Load().Change(x => x.Favorites.Add("a")); Settings s;
        using (new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.None)) { s = Load(); Assert.IsNotNull(s.Problem); s.Change(x => x.Favorites.Add("b")); }
        s.Change(x => x.W = 7);
        var now = Load(); CollectionAssert.AreEqual(new[] { "a", "b" }, now.Favorites); Assert.AreEqual(7, now.W);
    }

    [TestMethod] public void A_picture_run_changes_nothing() { var s = Load(); s.KeepFile = true; s.Change(x => x.W = 1); Assert.AreEqual(1, s.W); Assert.IsFalse(File.Exists(_file)); }

    [TestMethod] public void Opened_links_are_kept_only_with_a_place_in_them()
    {
        var s = Load(); s.OnlineMounts.Add(new() { Name = "A" }); s.OnlineMounts.Add(new() { Name = "B" });
        new SavedPlaces(s).Add(@"onedrive:\?A\x", null); new SavedPlaces(s).SetHome(@"onedrive:\?B");
        Assert.HasCount(2, Load().OnlineMounts); new SavedPlaces(s).SetHome(null);
        Assert.AreEqual("A", Load().OnlineMounts.Single().Name); Assert.HasCount(2, s.OnlineMounts);
    }

    [TestMethod] public void Every_kind_of_place_can_be_home()
    {
        var p = new SavedPlaces(Load());
        foreach (var path in new[] { @"onedrive:\Docs", @"C:\a.zip\in", @"X:\gone" }) { p.SetHome(path); Assert.AreEqual(path, p.Home); Assert.IsTrue(p.IsHome(path + "\\")); p.SetHot(2, path); Assert.AreEqual(path, p.Hot(2)); }
        p.SetHome(null); Assert.AreEqual(Places.Home, p.Home);
    }

    [TestMethod] public void A_favorite_keeps_its_view()
    {
        var a = Load(); var p = new SavedPlaces(a); p.Add(@"C:\pics", null, PanelView.Tiles); p.Add(@"C:\docs", null);
        var other = Load(); var q = new SavedPlaces(other);
        Assert.IsTrue(q.ViewOf(@"C:\pics\") == PanelView.Tiles); Assert.AreEqual(PanelView.List, q.ViewOf(@"C:\docs"));
        p.SetView(@"C:\docs", PanelView.Notes); p.SetView(@"C:\pics", PanelView.List); other.Refresh();
        Assert.AreEqual(PanelView.Notes, q.ViewOf(@"C:\docs")); Assert.AreEqual(PanelView.List, q.ViewOf(@"C:\pics"));
        p.SetView(@"C:\elsewhere", PanelView.Tiles); Assert.AreEqual(PanelView.List, p.ViewOf(@"C:\elsewhere"));      // only favorites have a view
        p.Remove(@"C:\docs"); p.Add(@"C:\docs", null); Assert.IsFalse(Load().FavoriteNotes.Contains(@"C:\docs"));
    }

    // a drive letter nothing is mounted on: what is there may come back
    private static string Unplugged() => Enumerable.Range('D', 23).Select(c => (char)c + @":\").First(r => !Environment.GetLogicalDrives().Contains(r));

    [TestMethod] public void A_renamed_favorite_is_listed_under_its_name()
    {
        var p = new SavedPlaces(Load()); p.Add(_dir, null); p.Rename(_dir + "\\", "Work");
        Assert.AreEqual("Work", new SavedPlaces(Load()).Favorites().Single().Name);
    }

    [TestMethod] public void A_file_can_be_a_favorite()
    {
        var file = Path.Combine(_dir, "a.txt"); File.WriteAllText(file, "x");
        var temp = new TempCopies(Path.Combine(_dir, "temp"));
        Assert.AreEqual((0, 0, "A temporary copy cannot be a favorite"), new SavedPlaces(Load()).AddAll([(Path.Combine(_dir, "temp", "clip", "a.txt"), false)], _ => false, temp), "what Copy in an archive puts on the clipboard");
        Assert.AreEqual((1, 1, (string?)null), new SavedPlaces(Load()).AddAll([(file, false)], _ => false, temp));
        var p = new SavedPlaces(Load()); var f = p.Favorites().Single();
        SavedPlaces.Offered Offer(params string[] paths) => p.Offer(paths.Select(x => (x, x != file)).ToList(), x => x == @"C:\preset", temp);
        Assert.IsTrue(Offer(file).Remove); Assert.IsFalse(Offer(@"C:\preset").Any);
        CollectionAssert.AreEqual(new[] { (_dir, true) }, Offer(file, _dir, _dir + "\\", @"C:\preset").New, "what is one already, a preset and the same folder again are left out");
        Assert.IsTrue(f.IsFile); Assert.IsTrue(f.There); Assert.AreEqual("a.txt", f.Name);
        p.Remove(file); Assert.IsFalse(Load().FavoriteFiles.Contains(file));
    }

    [TestMethod] public void A_favorite_on_a_drive_that_is_away_keeps_its_number()
    {
        var p = new SavedPlaces(Load()); var away = Unplugged() + "work"; p.Add(away, null); p.Add(@"onedrive:\*nobody@example.com\x", null); p.Add(_dir, null);
        var f = p.Favorites(); Assert.HasCount(3, f); Assert.IsFalse(f[0].There); Assert.IsFalse(f[1].There); Assert.IsTrue(f[2].There); Assert.AreEqual(3, f[2].Number); Assert.AreEqual(_dir, p.FavoriteAt(3));
    }

    [TestMethod] public void A_favorite_whose_folder_is_gone_is_removed()
    {
        var p = new SavedPlaces(Load()); var gone = Path.Combine(_dir, "gone"); p.Add(gone, "Old", PanelView.Tiles); p.Add(Path.Combine(_dir, "no.zip", "in"), null); p.Add(_dir, null);
        var inZip = Path.Combine(TestFiles.Zip(Path.Combine(_dir, "a.zip"), "docs/x.txt"), "docs"); p.Add(inZip, null);      // a folder inside an archive is not on the disk, and still there
        var f = p.Favorites(); CollectionAssert.AreEqual(new[] { _dir, inZip }, f.Select(x => x.Path).ToArray()); Assert.AreEqual(1, f[0].Number); Assert.IsTrue(f[1].There);
        var saved = Load(); CollectionAssert.AreEqual(new[] { _dir, inZip }, saved.Favorites); Assert.IsFalse(saved.FavoriteNames.ContainsKey(gone)); Assert.IsFalse(saved.FavoriteTiles.Contains(gone));
    }

    [TestMethod] public void A_drive_that_does_not_answer_is_not_waited_for()
    {
        var t = System.Diagnostics.Stopwatch.StartNew(); var r = SavedPlaces.There(new[] { "a", "b" }, x => { if (x == "b") return false; Thread.Sleep(3000); return false; });
        Assert.IsLessThan(1500, t.ElapsedMilliseconds); CollectionAssert.AreEqual(new[] { true, false }, r);
    }
}
