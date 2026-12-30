namespace Twin.Tests;

[TestClass]
public class CreatedDateTests
{
    private static readonly DateTime Was = new(2026, 12, 21, 13, 5, 7);

    [TestMethod] public void Another_day_keeps_the_time() => Assert.AreEqual(new DateTime(2024, 2, 29, 13, 5, 7), CreatedDate.On(new(2024, 2, 29), Was));

    [TestMethod] public void The_header_says_it_as_long_as_there_is_room()
    {
        static int Wide(string s) => s.Length;
        Assert.AreEqual(CreatedDate.Long(Was), CreatedDate.Fit(Was, 19, Wide)?.Text);
        Assert.AreEqual((CreatedDate.Day(Was), 11), CreatedDate.Fit(Was, 18, Wide));
        Assert.IsNull(CreatedDate.Fit(Was, 10, Wide));
    }

    [TestMethod] public void Google_drive_and_archives_take_no_other_date()
    {
        Assert.IsTrue(CreatedDate.CanSet(@"C:\notes\a.md")); Assert.IsTrue(CreatedDate.CanSet(@"onedrive:\a.md"));
        Assert.IsFalse(CreatedDate.CanSet(@"gdrive:\a.md"));
        var dir = TestFiles.NewDir();
        try { Assert.IsFalse(CreatedDate.CanSet(TestFiles.Zip(Path.Combine(dir, "a.zip"), "a.md") + @"\a.md")); }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod] public void The_date_set_stays_when_the_text_is_saved_and_the_file_counts_as_changed()
    {
        var f = Path.GetTempFileName();
        try
        {
            File.WriteAllText(f, "one"); var changed = new DateTime(2026, 1, 2, 3, 4, 5);
            CreatedDate.Set(f, new(2020, 5, 6, 7, 8, 9), changed);
            Assert.AreEqual(changed, File.GetLastWriteTime(f));
            TextStores.For(f).Write("two"u8.ToArray());
            Assert.AreEqual("two", File.ReadAllText(f)); Assert.AreEqual(new DateTime(2020, 5, 6, 7, 8, 9), File.GetCreationTime(f));
        }
        finally { File.Delete(f); }
    }
}
