using Microsoft.VisualStudio.TestTools.UnitTesting;
using Twin;

namespace Twin.Tests;

// Temporary copies: what is made, what is used again, and above all what CleanUp must not delete.
[TestClass]
public sealed class TempCopiesTests
{
    private string _dir = "";
    private TempCopies _temp = null!;
    private List<string> _clipboard = new();

    [TestInitialize]
    public void MakeFolder() { _dir = Path.Combine(Path.GetTempPath(), "Twin.Tests", Guid.NewGuid().ToString("N")); _temp = new TempCopies(_dir); }

    [TestCleanup]
    public void DeleteFolder()
    {
        if (!Directory.Exists(_dir)) return;
        foreach (var f in Directory.GetFiles(_dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(_dir, true);
    }

    private string Open(string text = "x", string source = "a.zip|1|a.txt", string name = "a.txt") => _temp.ToOpen(source, name, t => File.WriteAllText(t, text));

    private void CleanUp() => _temp.CleanUp(() => _clipboard);

    // as if everything below had been made some time ago; the time between creating and writing stays
    private void Age(double hours = 25)
    {
        foreach (var f in new DirectoryInfo(_dir).GetFileSystemInfos("*", SearchOption.AllDirectories))
        {
            var a = f.Attributes; if (f is FileInfo) f.Attributes = FileAttributes.Normal;
            DateTime c = f.CreationTimeUtc.AddHours(-hours), w = f.LastWriteTimeUtc.AddHours(-hours);
            f.CreationTimeUtc = c; f.LastWriteTimeUtc = w;
            if (f is FileInfo) f.Attributes = a;
        }
    }

    private string Old(string area, string folder, string name, double writtenAfter = 0)
    {
        var p = Path.Combine(_dir, area, folder, name); Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, "x"); File.SetLastWriteTimeUtc(p, File.GetCreationTimeUtc(p).AddSeconds(writtenAfter)); return p;
    }

    // ---- opening ----

    [TestMethod]
    public void ACopyToOpenIsReadOnly() { var f = Open("text"); Assert.AreEqual("text", File.ReadAllText(f)); Assert.AreEqual("a.txt", Path.GetFileName(f)); Assert.IsTrue(new FileInfo(f).IsReadOnly); }

    [TestMethod]
    public void OpeningAgainUsesTheSamePlace() { var a = Open("1"); var b = Open("2"); Assert.AreEqual(a, b); Assert.AreEqual("2", File.ReadAllText(b)); Assert.AreNotEqual(a, Open(source: "a.zip|2|a.txt")); }

    [TestMethod]
    public void ACopyThatIsOpenIsNotReplaced()
    {
        var a = Open("1"); using var program = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.Read);
        Assert.AreEqual(a, _temp.ToOpen("a.zip|1|a.txt", "a.txt", _ => Assert.Fail("not needed")));
    }

    [TestMethod]
    public void AChangedCopyIsNotReplaced()
    {
        var a = Open("1"); File.SetAttributes(a, FileAttributes.Normal); File.WriteAllText(a, "my work");
        var b = Open("2"); Assert.AreNotEqual(a, b); Assert.AreEqual("my work", File.ReadAllText(a)); Assert.AreEqual("2", File.ReadAllText(b));
    }

    [TestMethod]
    public void NamesStayInTheFolder()
    {
        Assert.StartsWith(_dir + "\\", Open(name: "..\\..\\evil.txt"));
        Assert.ThrowsExactly<IOException>(() => Open(name: ".."));
    }

    // ---- cleaning up ----

    [TestMethod]
    public void OldCopiesGo() { var f = Open(); Age(); CleanUp(); Assert.IsFalse(Directory.Exists(Path.GetDirectoryName(f))); }

    [TestMethod]
    public void NewCopiesStay() { var f = Open(); Age(23); CleanUp(); Assert.IsTrue(File.Exists(f)); }

    [TestMethod]
    public void OpeningAgainMakesItNew() { Open(); Age(); var f = Open(); CleanUp(); Assert.IsTrue(File.Exists(f)); }

    [TestMethod]
    public void AnOpenFileStays()
    {
        var f = Open(); Age();
        using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) CleanUp();
        Assert.IsTrue(File.Exists(f)); CleanUp(); Assert.IsFalse(File.Exists(f));
    }

    [TestMethod]
    public void AChangedFileStays() { var f = Open(); File.SetAttributes(f, FileAttributes.Normal); Age(); CleanUp(); Assert.IsTrue(File.Exists(f)); }

    [TestMethod]
    public void AFileSavedNextToTheCopyStays() { var mine = Path.Combine(Path.GetDirectoryName(Open())!, "mine.txt"); File.WriteAllText(mine, "my work"); Age(); CleanUp(); Assert.IsTrue(File.Exists(mine)); }

    [TestMethod]
    public void LockFilesOfProgramsDoNotKeepACopy() { var f = Open(); File.WriteAllText(Path.Combine(Path.GetDirectoryName(f)!, "~$a.txt"), ""); Age(); CleanUp(); Assert.IsFalse(File.Exists(f)); }

    [TestMethod]
    public void WhatIsOnTheClipboardStays()
    {
        string a = _temp.NewFolder("clip"), b = _temp.NewFolder("clip"); File.WriteAllText(a + "\\a.txt", ""); Directory.CreateDirectory(b + "\\sub"); File.WriteAllText(b + "\\sub\\b.txt", ""); Age();
        _clipboard = new() { b.ToUpperInvariant() + "\\SUB" }; CleanUp();
        Assert.IsFalse(Directory.Exists(a)); Assert.IsTrue(File.Exists(b + "\\sub\\b.txt"));
    }

    [TestMethod]
    public void AnUnreadableClipboardKeepsItsFiles() { var a = _temp.NewFolder("clip"); Age(); _temp.CleanUp(() => throw new InvalidOperationException("busy")); Assert.IsTrue(Directory.Exists(a)); }

    [TestMethod]
    public void CopiesLeftByASaveThatNeverEndedGo() { var a = _temp.NewFolder("edit"); var b = _temp.NewFolder("new"); File.WriteAllText(a + "\\text", "x"); File.WriteAllText(b + "\\n.txt", ""); Age(); CleanUp(); Assert.IsFalse(Directory.Exists(a)); Assert.IsFalse(Directory.Exists(b)); }

    [TestMethod]
    public void EmptyFoldersGo() { var a = _temp.NewFolder("drag"); Age(); CleanUp(); Assert.IsFalse(Directory.Exists(a)); }

    [TestMethod]
    public void CopiesOfOlderVersions()
    {
        string zip = Old("zip", "A1", "sub\\z.txt", -1000), zipChanged = Old("zip", "A2", "z.txt", 1), online = Old("online", "B1", "o.txt"), onlineChanged = Old("online", "B2", "o.txt", 60), two = Old("online", "B3", "o.txt");
        Old("online", "B3", "mine.txt"); Age(); CleanUp();
        Assert.IsFalse(File.Exists(zip)); Assert.IsFalse(File.Exists(online)); Assert.IsTrue(File.Exists(zipChanged)); Assert.IsTrue(File.Exists(onlineChanged)); Assert.IsTrue(File.Exists(two));
    }

    [TestMethod]
    public void OtherFoldersAreNotTouched() { var f = Old("something", "x", "y.txt"); Age(); CleanUp(); Assert.IsTrue(File.Exists(f)); }

    [TestMethod]
    public void NothingToDo() => CleanUp();
}
