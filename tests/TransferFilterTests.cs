namespace Twin.Tests;

// F5 / F6 with a filter in place of chosen items, without a window.
[TestClass]
public class TransferFilterTests
{
    private static Entry F(string name, DateTime made) { var e = new Entry { Created = made, Time = made.AddYears(1) }; e.Rename(name); return e; }

    [TestMethod] public void Media_files_stand_for_their_endings_and_are_offered_first_without_the_duplicates()
    {
        var rows = TransferFilter.Rows(["duplicates: *.jpg", "*.cs"]);
        CollectionAssert.AreEqual(new[] { "Media files", "*.cs" }, rows.Select(TransferFilter.Shown).ToArray());
        Assert.AreEqual(Media.Query, TransferFilter.Query("media files ")); Assert.AreEqual("*.cs", TransferFilter.Query(" *.cs"));
        Assert.AreEqual(@"[DC:yyyy]\[DC:yyyy-MM]\[Name].[E]", TransferFilter.NameFor("Media files")); Assert.AreEqual("[Name].[E]", TransferFilter.NameFor("*.cs"));
        Assert.IsNotNull(TransferFilter.Problem(" ")); Assert.IsNotNull(TransferFilter.Problem("duplicates:")); Assert.IsNotNull(TransferFilter.Problem(";")); Assert.IsNull(TransferFilter.Problem("a"));
    }

    [TestMethod] public void The_number_of_files_is_said()
    {
        Assert.AreEqual("No files|1 file|2 files, 1 new", string.Join("|", TransferFilter.Note(0, null), TransferFilter.Note(1, null), TransferFilter.Note(2, 1)));
        Assert.AreEqual("Looking…", TransferFilter.Note(null, null));
    }

    private static TransferSession Session(bool skip = true) => new(new([], @"D:\Photos", "to:", "", [], [], Skip: skip, Files: true));

    [TestMethod] public void The_suggested_name_follows_the_filter_until_another_one_is_typed()
    {
        var s = Session(); Assert.AreEqual("[Name].[E]", s.Text);
        s.Start(TransferFilter.MediaName); Assert.AreEqual(TransferFilter.MediaName, s.Text);
        s.Typed(@"x\[Name].[E]", 0, 0); s.Start("[Name].[E]"); Assert.AreEqual(@"x\[Name].[E]", s.Text);
    }

    [TestMethod] public void Two_files_of_one_name_are_refused_only_without_Skip_existing()
    {
        var two = new[] { F("a.jpg", new(2024, 5, 1)), F("a.jpg", new(2024, 5, 2)) };
        var s = Session(); s.Start(TransferFilter.MediaName); s.SetItems(two);
        var r = s.Commit(); CollectionAssert.AreEqual(new[] { @"2024\2024-05\a.jpg", @"2024\2024-05\a.jpg" }, new[] { r.Result!.Path(0), r.Result.Path(1) }); Assert.HasCount(0, r.Remember);
        s.Skip = false; Assert.IsNull(s.Commit().Result); StringAssert.Contains(s.View.Hint, "twice");
    }

    [TestMethod] public void An_ordinary_transfer_starts_without_Skip_existing_and_an_archive_has_none()
    {
        var s = new TransferSession(new([F("a.jpg", default)], @"D:\x", "", "", [], []));
        Assert.IsFalse(s.Skip); s.Skip = true; Assert.IsTrue(s.Skip); s.SetZip(true); Assert.IsFalse(s.Skip); Assert.IsFalse(s.CanSkip); s.SetZip(false); Assert.IsTrue(s.Skip);
    }

    [TestMethod] public void The_day_a_file_was_made_is_a_variable()
    {
        var e = F("a.jpg", new(2024, 2, 3, 4, 5, 6)); string X(string m) => RenameMask.Expand(m, e, "", 0);
        Assert.AreEqual("2024-02-03 2024 2025", X("[DC] [DC:yyyy] [D:yyyy]")); Assert.IsTrue(RenameMask.Vars.Any(v => v.Token == "[DC]")); Assert.IsFalse(RenameMask.NewVars.Any(v => v.Token == "[DC]"));
        e.Created = default; Assert.AreEqual("2025", X("[DC:yyyy]"), "not known: the day it was changed"); Assert.IsTrue(NamePatterns.HasVars("[DC:yyyy]"));
    }

    [TestMethod] public void All_files_below_are_found_and_no_folder()
    {
        var dir = TestFiles.NewDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, @"DCIM\x.jpg")); File.WriteAllText(Path.Combine(dir, @"DCIM\x.jpg\a.JPG"), ""); File.WriteAllText(Path.Combine(dir, "b.txt"), "");
            CollectionAssert.AreEqual(new[] { Path.Combine(dir, @"DCIM\x.jpg\a.JPG") }, Search.Files(new(dir, Media.Query), true, default).Select(f => f.Path).ToArray());
            Assert.Throws<IOException>(() => Search.Files(new(Path.Combine(dir, "none"), "*.jpg"), true, default));
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod] public void An_online_drive_is_read_folder_by_folder()
    {
        var files = Search.Files(new(@"onedrive:\P", "a"), true, default, d => d.EndsWith("Sub") ? [F("a.jpg", default)] : [new Entry { Name = "Sub", Stem = "Sub", IsDir = true }]);
        Assert.AreEqual(@"onedrive:\P\Sub\a.jpg", files.Single().Path);
    }

    [TestMethod] public void The_limit_of_a_search_does_not_cut_them_off()
    {
        var many = Enumerable.Range(0, Search.MaxHits + 10).Select(i => F(i + ".png", default)).ToList();
        Assert.HasCount(Search.MaxHits + 10, Search.Files(new(@"onedrive:\P", Media.Query), true, default, _ => many));
    }

    [TestMethod] public void Folders_inside_each_other_are_refused()
    {
        Assert.IsTrue(FileRoute.Nested(@"E:\", @"e:\DCIM")); Assert.IsTrue(FileRoute.Nested(@"C:\a\b", @"C:\a")); Assert.IsTrue(FileRoute.Nested(@"C:\a", @"C:\a\")); Assert.IsFalse(FileRoute.Nested(@"C:\a", @"C:\ab"));
    }
}
