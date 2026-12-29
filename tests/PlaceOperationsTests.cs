using Microsoft.VisualStudio.TestTools.UnitTesting;
using Twin;

namespace Twin.Tests;

// Making and renaming items through a place: the rules are the same whatever is behind it. The disk place runs on a
// temporary folder, the online place on a fake service. Several renames at once: RenamingTests.
[TestClass]
public sealed class PlaceOperationsTests
{
    // ---- the disk ----
    private string _dir = "";
    [TestInitialize] public void MakeFolder() { _dir = TestFiles.NewDir(); }
    [TestCleanup] public void DeleteFolder() => Directory.Delete(_dir, true);

    [TestMethod]
    public void OnDiskFoldersAndFilesAreMadeAndTheFoldersOnTheWayToo()
    {
        var p = new DiskPlace();
        Assert.IsNull(PlaceOperations.Make(p, _dir, "one", true));
        Assert.IsNull(PlaceOperations.Make(p, _dir, @"a\b", true));
        Assert.IsNull(PlaceOperations.Make(p, _dir, @"c\d.txt", false, f => File.WriteAllText(f, "x")));
        Assert.IsTrue(Directory.Exists(Path.Combine(_dir, "one"))); Assert.IsTrue(Directory.Exists(Path.Combine(_dir, "a", "b"))); Assert.AreEqual("x", File.ReadAllText(Path.Combine(_dir, "c", "d.txt")));
    }

    [TestMethod]
    public void OnDiskATakenNameIsRefusedAnyCaseAndNeverOverwritten()
    {
        File.WriteAllText(Path.Combine(_dir, "Note.txt"), "mine"); Directory.CreateDirectory(Path.Combine(_dir, "Dir"));
        var p = new DiskPlace();
        Assert.IsTrue(PlaceOperations.Make(p, _dir, "note.TXT", false, f => File.WriteAllText(f, "new"))!.Value.Taken);
        Assert.AreEqual(new PlaceOperations.Refusal("Already exists: dir", true), PlaceOperations.Make(p, _dir, "dir", true));
        Assert.IsTrue(PlaceOperations.Make(p, _dir, "Note.txt", true)!.Value.Taken);
        Assert.AreEqual("mine", File.ReadAllText(Path.Combine(_dir, "Note.txt")));
    }

    [TestMethod]
    public void OnDiskAFileIsToldFromAFolder()
    {
        File.WriteAllText(Path.Combine(_dir, "f"), ""); Directory.CreateDirectory(Path.Combine(_dir, "d"));
        var p = new DiskPlace(); Assert.IsTrue(p.IsFile(_dir, "f")); Assert.IsFalse(p.IsFile(_dir, "d")); Assert.IsFalse(p.IsFile(_dir, "none"));
    }

    [TestMethod]
    public void OnDiskARenameKeepsTheContentsAndChangesCase()
    {
        File.WriteAllText(Path.Combine(_dir, "a.txt"), "A"); Directory.CreateDirectory(Path.Combine(_dir, "d"));
        var p = new DiskPlace();
        PlaceOperations.Rename(p, Path.Combine(_dir, "a.txt"), false, "A.TXT"); PlaceOperations.Rename(p, Path.Combine(_dir, "d"), true, "e");
        Assert.AreEqual("A", File.ReadAllText(Path.Combine(_dir, "A.TXT"))); Assert.IsTrue(Directory.Exists(Path.Combine(_dir, "e")));
        Assert.AreEqual("A.TXT", Directory.GetFiles(_dir).Select(Path.GetFileName).Single());
    }

    // ---- online ----
    private sealed class FakeService : IOnlineWrites
    {
        public readonly List<string> Calls = new();
        public void CreateFolder(string parent, string name) => Calls.Add($"folder {parent}|{name}");
        public void CreateFile(string parent, string name, byte[] contents) => Calls.Add($"file {parent}|{name}|{System.Text.Encoding.UTF8.GetString(contents)}");
        public void Rename(string path, string newName) => Calls.Add($"rename {path}|{newName}");
    }

    private static (OnlinePlace Place, FakeService Service) Online(params string[] listed)
    {
        var s = new FakeService(); var names = listed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (new OnlinePlace(names.Contains, _ => s), s);
    }

    [TestMethod]
    public void OnlineInvalidCharactersAndNamesTheListingHasAreRefused()
    {
        var (p, s) = Online("Taken", @"a\b");
        Assert.AreEqual(new PlaceOperations.Refusal("Invalid characters in name", false), PlaceOperations.Make(p, @"onedrive:\", @"a\b", true));      // (said before the listing is asked)
        Assert.AreEqual("Invalid characters in name", PlaceOperations.Make(p, @"onedrive:\", "a:b", true)!.Value.Message);
        Assert.IsTrue(PlaceOperations.Make(p, @"onedrive:\", "taken", true)!.Value.Taken);
        Assert.AreEqual(0, s.Calls.Count);
    }

    [TestMethod]
    public void OnlineAFolderAFileAndARenameAreRequests()
    {
        var (p, s) = Online();
        Assert.IsNull(PlaceOperations.Make(p, @"onedrive:\d", "new", true));
        Assert.IsNull(PlaceOperations.Make(p, @"onedrive:\d", "n.txt", false, f => File.WriteAllText(f, "hello")));
        PlaceOperations.Rename(p, @"onedrive:\d\n.txt", false, "m.txt");
        CollectionAssert.AreEqual(new[] { @"folder onedrive:\d|new", @"file onedrive:\d|n.txt|hello", @"rename onedrive:\d\n.txt|m.txt" }, s.Calls);
    }

    [TestMethod]
    public void OnlineSeveralRenamesTakeTheNameOfTheTarget()
    {
        var (p, s) = Online();
        PlaceOperations.RenameMany(p, new List<Renaming.Item> { new(@"onedrive:\d\a", false, "b"), new(@"onedrive:\d\x", true, "y") });
        CollectionAssert.AreEqual(new[] { @"rename onedrive:\d\a|b", @"rename onedrive:\d\x|y" }, s.Calls);
    }
}
