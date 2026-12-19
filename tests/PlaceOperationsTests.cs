using Microsoft.VisualStudio.TestTools.UnitTesting;
using Twin;

namespace Twin.Tests;

// Making and renaming items through a place: the rules are the same whatever is behind it. The in-memory place stands for a folder
// that compares names without regard to case; the disk place runs on a temporary folder; the online place on a fake service.
[TestClass]
public sealed class PlaceOperationsTests
{
    private sealed class MemoryPlace : IPlace
    {
        public readonly Dictionary<string, string> Items = new(StringComparer.OrdinalIgnoreCase);      // name -> "dir" or "file"
        public string? FailOn;      // a rename of this name fails
        public string? Problem(string name) => name.IndexOfAny(new[] { '\\', '/' }) >= 0 ? "Invalid characters in name" : null;
        public bool Taken(string folder, string name) => Items.ContainsKey(name);
        public bool IsFile(string folder, string name) => Items.TryGetValue(name, out var k) && k == "file";
        public void MakeFolder(string folder, string name) => Items[name] = "dir";
        public void MakeFile(string folder, string name, Action<string> make, bool parents) { make(name); Items[name] = "file"; }
        public void Rename(string path, bool isDir, string newName) { var old = Path.GetFileName(path); if (old == FailOn) throw new IOException("in use"); var k = Items[old]; Items.Remove(old); Items[newName] = k; }
        public void Move(string from, string to, bool isDir) => Rename(from, isDir, Path.GetFileName(to));
    }

    [TestMethod]
    public void ANewFolderOrFileIsMade()
    {
        var p = new MemoryPlace();
        Assert.IsNull(PlaceOperations.Make(p, "f", "dir", true));
        string? wrote = null;
        Assert.IsNull(PlaceOperations.Make(p, "f", "a.txt", false, n => wrote = n));
        Assert.AreEqual("dir", p.Items["dir"]); Assert.AreEqual("file", p.Items["a.txt"]); Assert.AreEqual("a.txt", wrote);
    }

    [TestMethod]
    public void ATakenNameIsRefusedWhateverTheCaseAndNothingIsChanged()
    {
        var p = new MemoryPlace(); p.Items["Notes"] = "file";
        var r = PlaceOperations.Make(p, "f", "notes", true);
        Assert.IsNotNull(r); Assert.IsTrue(r!.Value.Taken); Assert.AreEqual("Already exists: notes", r.Value.Message);
        Assert.AreEqual("file", p.Items["Notes"]); Assert.AreEqual(1, p.Items.Count);
    }

    [TestMethod]
    public void InvalidCharactersAreRefusedBeforeTheNameIsLookedUp()
    {
        var p = new MemoryPlace(); p.Items["a\\b"] = "file";
        var r = PlaceOperations.Vet(p, "f", "a\\b");
        Assert.AreEqual("Invalid characters in name", r!.Value.Message); Assert.IsFalse(r.Value.Taken);
    }

    [TestMethod]
    public void AllOrNoneForSeveralRenames()
    {
        var p = new MemoryPlace(); p.Items["a"] = "file"; p.Items["b"] = "file"; p.Items["c"] = "file"; p.FailOn = "c";
        var plan = new List<Renaming.Item> { new(@"x\a", false, "a2"), new(@"x\b", false, "b2"), new(@"x\c", false, "c2") };
        var ex = Assert.ThrowsExactly<IOException>(() => PlaceOperations.RenameMany(p, plan));
        StringAssert.Contains(ex.Message, "Nothing was renamed");
        CollectionAssert.AreEquivalent(new[] { "a", "b", "c" }, p.Items.Keys.ToList());
    }

    [TestMethod]
    public void OneRenameChangesOnlyTheName()
    {
        var p = new MemoryPlace(); p.Items["a"] = "dir";
        PlaceOperations.Rename(p, @"x\a", true, "A2");
        CollectionAssert.AreEqual(new[] { "A2" }, p.Items.Keys.ToList()); Assert.AreEqual("dir", p.Items["A2"]);
    }

    // ---- the disk ----
    private string _dir = "";
    [TestInitialize] public void MakeFolder() { _dir = Path.Combine(Path.GetTempPath(), "Twin.Tests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(_dir); }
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
        Assert.IsTrue(PlaceOperations.Make(p, _dir, "dir", true)!.Value.Taken);
        Assert.IsTrue(PlaceOperations.Make(p, _dir, "Note.txt", true)!.Value.Taken);
        Assert.AreEqual("mine", File.ReadAllText(Path.Combine(_dir, "Note.txt")));
    }

    [TestMethod]
    public void OnDiskTheDiskAloneJudgesTheCharacters()
    {
        Assert.IsNull(new DiskPlace().Problem(@"a\b"));      // "a\b" makes a folder in a folder: the disk's own rule stays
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

    [TestMethod]
    public void OnDiskSeveralRenamesAreAllOrNoneAFileInUseUndoesThem()
    {
        File.WriteAllText(Path.Combine(_dir, "a"), "a"); File.WriteAllText(Path.Combine(_dir, "b"), "b");
        var plan = new List<Renaming.Item> { new(Path.Combine(_dir, "a"), false, "a2"), new(Path.Combine(_dir, "b"), false, "b2") };
        using (new FileStream(Path.Combine(_dir, "b"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsExactly<IOException>(() => PlaceOperations.RenameMany(new DiskPlace(), plan));
        CollectionAssert.AreEquivalent(new[] { "a", "b" }, Directory.GetFiles(_dir).Select(Path.GetFileName).ToList());
        PlaceOperations.RenameMany(new DiskPlace(), plan);
        CollectionAssert.AreEquivalent(new[] { "a2", "b2" }, Directory.GetFiles(_dir).Select(Path.GetFileName).ToList());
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
        var (p, s) = Online("Taken");
        Assert.AreEqual("Invalid characters in name", PlaceOperations.Make(p, @"onedrive:\", @"a\b", true)!.Value.Message);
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
