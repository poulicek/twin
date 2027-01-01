namespace Twin.Tests;

[TestClass]
public class ImportPresetTests
{
    [TestMethod] public void The_folder_used_last_comes_first_and_the_list_stays_short()
    {
        var used = new List<string>();
        for (int i = 0; i < 12; i++) ImportPreset.Record(used, $@"D:\{i}");
        Assert.HasCount(ImportPreset.Most, used); Assert.AreEqual(@"D:\11", used[0]);
        ImportPreset.Record(used, @"d:\9\"); Assert.AreEqual(@"d:\9", used[0]); Assert.HasCount(ImportPreset.Most, used);
        ImportPreset.Forget(used, @"D:\9"); Assert.AreEqual(@"D:\11", used[0]);
    }

    [TestMethod] public void The_folders_are_offered_with_Pictures_at_the_end()
    {
        string[] used = [@"D:\Photos", @"D:\Work"]; const string pictures = @"C:\Pictures";
        CollectionAssert.AreEqual(new[] { pictures }, ImportPreset.Rows([], pictures, ""));
        CollectionAssert.AreEqual(new[] { @"D:\Work", pictures }, ImportPreset.Rows(used, pictures, @"D:\Photos"));
        CollectionAssert.AreEqual(new[] { @"D:\Work" }, ImportPreset.Rows(used, pictures, "wor"));
        CollectionAssert.AreEqual(used, ImportPreset.Rows(used, @"d:\photos\", ""));
        Assert.IsEmpty(ImportPreset.Rows([], null, ""));
    }

    [TestMethod]
    [DataRow("", "Choose a folder")] [DataRow("Photos", "Not a folder on a disk")] [DataRow(@"onedrive:\x", "Not a folder on a disk")] [DataRow(@"E:\new", "On the card itself")]
    [DataRow(@"E:\", "On the card itself")] [DataRow(@"D:\gone", "Folder not found")] [DataRow(@"D:\here", null)] [DataRow("\"D:\\here\\\"", null)] [DataRow(@"\\nas\here", null)]
    public void What_is_wrong_with_a_folder_is_said(string to, string? problem) => Assert.AreEqual(problem, ImportPreset.Problem(to, @"E:\", p => p.EndsWith("here")));

    [TestMethod]
    [DataRow(@"C:\a", @"C:\b", true)] [DataRow(@"E:\DCIM", @"C:\b", true)] [DataRow(@"C:\a", @"E:\", false)] [DataRow(@"D:\Photos\2024", @"C:\b", false)]
    [DataRow(@"C:\a", @"d:\photos", true)] [DataRow(@"D:\Photos2", @"E:\DCIM", false)] [DataRow(@"D:\Photos", @"D:\Photos", false)] [DataRow("", "", true)]
    public void What_was_imported_is_shown_in_the_panel_of_that_folder_or_the_other_one(string active, string other, bool inOther) => Assert.AreEqual(inOther, ImportPreset.InOther(active, other, @"E:\", @"D:\Photos"));

    [TestMethod] public void After_a_copy_by_Windows_the_files_that_are_there_in_full_count()
    {
        var dir = TestFiles.NewDir();
        try
        {
            string a = Path.Combine(dir, "a.jpg"), b = Path.Combine(dir, "b.jpg"); File.WriteAllText(a, "123"); File.WriteAllText(b, "1");
            CollectionAssert.AreEqual(new[] { a }, ImportPreset.There([(a, 3), (b, 3), (Path.Combine(dir, "c.jpg"), 3)]));
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod] public void An_import_keeps_its_answers_apart_from_those_of_a_filter()
    {
        var s = new Settings(); Assert.IsTrue(s.ImportOffer); Assert.IsTrue(s.ImportSkip); Assert.AreEqual(TransferFilter.MediaName, ImportPreset.Name(s));
        ImportPreset.Keep(s, @"D:\Photos\", @"[DC:yyyy]\[Name].[E]", false);
        Assert.AreEqual(@"D:\Photos", s.ImportTo.Single()); Assert.AreEqual(@"[DC:yyyy]\[Name].[E]", ImportPreset.Name(s)); Assert.IsFalse(s.ImportSkip); Assert.IsTrue(s.SkipInFilter);
    }
}
