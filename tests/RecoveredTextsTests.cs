namespace Twin.Tests;

[TestClass]
public class RecoveredTextsTests
{
    private static readonly DateTime Now = new(2026, 6, 30, 12, 0, 0);

    [TestMethod] public void Only_old_copies_made_by_Twin_are_asked_about_and_deleted()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Assert.AreEqual(0, RecoveredTexts.Old(dir, Now, default).Count, "no folder");
        Directory.CreateDirectory(dir);
        try
        {
            string Make(string name, int days, int? changed = null)
            {
                var path = Path.Combine(dir, name);
                File.WriteAllText(path, "x");
                File.SetCreationTime(path, Now.AddDays(-days)); File.SetLastWriteTime(path, Now.AddDays(-(changed ?? days)));
                return path;
            }
            string old = Make("20260520-120000 a.md", 41), older = Make("20260501-120000 b.txt", 60);
            string[] stay = [Make("20260610-120000 c.md", 20), Make("20260502-120000 d.md", 59, changed: 3), Make("mine.md", 90)];
            CollectionAssert.AreEqual(new[] { older, old }, RecoveredTexts.Old(dir, Now, default));
            Assert.AreEqual(0, RecoveredTexts.Old(dir, Now, Now.AddDays(-29)).Count, "asked lately");
            Assert.AreEqual(2, RecoveredTexts.Old(dir, Now, Now.AddDays(-31)).Count);
            Assert.AreEqual(2, RecoveredTexts.Old(dir, Now, Now.AddDays(5)).Count, "a clock that was wrong");
            using (File.Open(old, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.AreEqual(1, RecoveredTexts.Delete([older, old]));
            Assert.IsFalse(File.Exists(older)); Assert.IsTrue(File.Exists(old)); Assert.IsTrue(stay.All(File.Exists));
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod] public void The_question_names_the_first_copies()
    {
        StringAssert.StartsWith(RecoveredTexts.Question([@"C:\r\1 a.md"]), "A copy of a text that could not be saved is older than 30 days:\n\n   1 a.md\n\nDelete it");
        var many = RecoveredTexts.Question([.. Enumerable.Range(1, 7).Select(i => $@"C:\r\{i}.md")]);
        StringAssert.Contains(many, "7 copies of texts that could not be saved are"); StringAssert.Contains(many, "5.md\n   … and 2 more"); Assert.IsFalse(many.Contains("6.md"));
    }
}
