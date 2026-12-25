using System.IO.Compression;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Twin;

namespace Twin.Tests;

// Transfers and archives through their interface: what arrives, what is asked, and above all that no contents are lost. Files and archives are
// real (a temporary folder), OneDrive is another temporary folder.
[TestClass]
public sealed class TransferTests
{
    private string _dir = "";
    private FakeCloud _cloud = null!;

    private sealed class FakeCloud(string root) : Transfer.ICloud
    {
        public string? Broken; public bool Offline; public int Calls;
        public string Map(string p) => Path.Combine(root, string.Join("\\", OnlinePath.Segments(p)));
        private void Try(string name) { Calls++; if (Offline) throw new OnlineException("offline", offline: true); if (name == Broken) throw new OnlineException("broken"); }
        private static void CopyTree(string a, string b) { if (File.Exists(a)) { File.Copy(a, b, true); return; } Directory.CreateDirectory(b); foreach (var f in Directory.GetFileSystemEntries(a)) CopyTree(f, Path.Combine(b, Path.GetFileName(f))); }
        private static void Remove(string p) { if (Directory.Exists(p)) Directory.Delete(p, true); else File.Delete(p); }
        public List<Entry> List(string dir) => PaneLocation.Of(Map(dir)).List(true, null).Items;
        public void Download(OnlineItem i, string dir, string name) { Try(name); CopyTree(Map(i.Path), Path.Combine(dir, name)); }
        public void Upload(string local, string dir, string name) { Try(name); CopyTree(local, Path.Combine(Map(dir), name)); }
        public void Copy(OnlineItem i, string dir, string name, bool move) { Try(name); CopyTree(Map(i.Path), Path.Combine(Map(dir), name)); if (move) Remove(Map(i.Path)); }
        public void Delete(string path) => Remove(Map(path));
    }

    [TestInitialize]
    public void MakeFolder() { _dir = Path.Combine(Path.GetTempPath(), "Twin.Tests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(_dir + "\\cloud"); _cloud = new FakeCloud(_dir + "\\cloud"); }

    [TestCleanup]
    public void DeleteFolder() => Directory.Delete(_dir, true);

    // ---- helpers: "name=text" makes a file ----

    private string Make(string folder, params string[] files)
    {
        var d = Path.Combine(_dir, folder); Directory.CreateDirectory(d);
        foreach (var f in files) { var (n, t) = (f.Split('=')[0], f.Split('=')[1]); var p = Path.Combine(d, n); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, t); }
        return d;
    }

    private string Zip(string name, params string[] files)
    {
        var z = Path.Combine(_dir, name + ".zip"); using var za = ZipFile.Open(z, ZipArchiveMode.Create);
        foreach (var f in files) { using var w = new StreamWriter(za.CreateEntry(f.Split('=')[0]).Open()); w.Write(f.Split('=')[1]); }
        return z;
    }

    private static string Show(string place)
    {
        if (!File.Exists(place)) return string.Join(" ", Directory.GetFiles(place, "*", SearchOption.AllDirectories).Select(f => f[(place.Length + 1)..] + "=" + File.ReadAllText(f)).OrderBy(x => x, StringComparer.Ordinal));
        using var za = ZipFile.OpenRead(place);
        return string.Join(" ", za.Entries.Where(e => e.Name.Length > 0).Select(e => { using var r = new StreamReader(e.Open()); return e.FullName + "=" + r.ReadToEnd(); }).OrderBy(x => x, StringComparer.Ordinal));
    }

    private static List<OnlineItem> Items(string dir, params string[] names) =>
        names.Select(n => new OnlineItem(Path.Combine(dir, n), !n.Contains('.'), DateTime.Now)).ToList();

    private Transfer.Result Go(List<OnlineItem> items, string dest, bool move = false, string clashes = "", bool overwrite = true)
    {
        var t = Transfer.Plan(items, dest, move, _cloud);
        Assert.AreEqual(clashes, string.Join(" ", t.Clashes));
        var r = t.Run(overwrite);
        foreach (var p in r.Originals) if (Directory.Exists(p)) Directory.Delete(p, true); else File.Delete(p);      // what the Recycle Bin does in the app
        return r;
    }

    // ---- files that exist there already ----

    [TestMethod]
    public void OverwritingIsAskedOnEveryRoute()
    {
        var local = Make("local", "a.txt=mine", "b.txt=mine"); Make("cloud", "a.txt=cloud"); var zip = Zip("z", "a.txt=zip");
        Go(Items("onedrive:\\", "a.txt"), local, clashes: "a.txt", overwrite: false);
        Go(Items(zip, "a.txt"), local, clashes: "a.txt", overwrite: false);
        Go(Items(local, "a.txt"), "onedrive:\\", clashes: "a.txt", overwrite: false);
        Go(Items(local, "a.txt"), zip, clashes: "a.txt", overwrite: false);
        Assert.AreEqual("a.txt=mine b.txt=mine", Show(local)); Assert.AreEqual("a.txt=cloud", Show(_dir + "\\cloud")); Assert.AreEqual("a.txt=zip", Show(zip));
        Go(Items("onedrive:\\", "a.txt"), local, clashes: "a.txt"); Assert.AreEqual("a.txt=cloud b.txt=mine", Show(local));
        Go(Items(zip, "a.txt"), local, clashes: "a.txt"); Assert.AreEqual("a.txt=zip b.txt=mine", Show(local));
    }

    [TestMethod]
    public void SkippedFilesStayWhenMoving()
    {
        var local = Make("local", "a.txt=1", "b.txt=2"); var zip = Zip("z", "A.TXT=old");
        var r = Go(Items(local, "a.txt", "b.txt"), zip, move: true, clashes: "a.txt", overwrite: false);
        Assert.AreEqual("a.txt=1", Show(local)); Assert.AreEqual("A.TXT=old b.txt=2", Show(zip)); Assert.AreEqual(1, r.Skipped); Assert.AreEqual("a.txt", Path.GetFileName(r.Left.Single().Path));
    }

    [TestMethod]
    public void FoldersAreMerged()
    {
        var local = Make("local", "docs\\a.txt=new", "docs\\sub\\b.txt=new"); Make("cloud", "Docs\\a.txt=old", "Docs\\keep.txt=old");
        Go(Items(local, "docs"), "onedrive:\\", move: true, clashes: "Docs\\a.txt", overwrite: false);
        Assert.AreEqual("Docs\\a.txt=old Docs\\keep.txt=old Docs\\sub\\b.txt=new", Show(_dir + "\\cloud")); Assert.AreEqual("docs\\a.txt=new", Show(local));
        Go(Items(local, "docs"), "onedrive:\\", move: true, clashes: "Docs\\a.txt");
        Assert.AreEqual("", Show(local)); Assert.IsFalse(Directory.Exists(local + "\\docs"));
    }

    [TestMethod]
    public void AMergedFolderWithinOneDriveLeavesNothingBehind()
    {
        Make("cloud", "x\\docs\\a.txt=new", "docs\\a.txt=old", "docs\\k.txt=k");
        var r = Go(Items("onedrive:\\x", "docs"), "onedrive:\\", move: true, clashes: "docs\\a.txt");
        Assert.AreEqual("docs\\a.txt=new docs\\k.txt=k", Show(_dir + "\\cloud")); Assert.IsFalse(Directory.Exists(_dir + "\\cloud\\x\\docs")); Assert.AreEqual("onedrive:\\x\\docs", r.Gone.Single());
    }

    [TestMethod]
    public void AFileNeverReplacesAFolder()
    {
        var local = Make("local", "a.txt=1", "b.txt=2"); Make("cloud", "a.txt\\x.txt=in the folder");
        var r = Go(Items(local, "a.txt", "b.txt"), "onedrive:\\", move: true);
        Assert.AreEqual("a.txt", r.Failed.Single().Name); Assert.AreEqual("a.txt=1", Show(local)); Assert.AreEqual("a.txt\\x.txt=in the folder b.txt=2", Show(_dir + "\\cloud"));
    }

    // ---- two items of one name ----

    [TestMethod]
    public void TwoItemsOfOneNameBothArrive()
    {
        foreach (var dest in new[] { Zip("z", "k.txt=k"), "onedrive:\\to" })
        {
            var local = Make("local", "x\\a.txt=X", "y\\a.txt=Y", "z\\a (2).txt=Z"); Make("cloud\\to", "k.txt=k");
            Go(Items(local, "x\\a.txt", "y\\a.txt", "z\\a (2).txt"), dest, move: true);
            Assert.AreEqual("a (2).txt=Z a (3).txt=Y a.txt=X k.txt=k", Show(OnlinePath.Is(dest) ? _cloud.Map(dest) : dest)); Assert.AreEqual("", Show(local));
        }
        Make("cloud", "x\\a.txt=X", "y\\a.txt=Y"); var to = Make("to");
        Go(Items("onedrive:\\", "x\\a.txt", "y\\a.txt"), to, move: true); Assert.AreEqual("a (2).txt=Y a.txt=X", Show(to));
    }

    [TestMethod]
    public void FreeNames()
    {
        Assert.AreEqual("a (2).txt", Transfer.FreeName("a.txt", false, _ => false)); Assert.AreEqual("a.b (2)", Transfer.FreeName("a.b", true, _ => false));
        Assert.AreEqual("a.txt", Transfer.FreeName("a.txt", false, _ => false, first: true)); Assert.AreEqual("a (3).txt", Transfer.FreeName("a.txt", false, n => n is "a.txt" or "a (2).txt", first: true));
    }

    // ---- when something fails ----

    [TestMethod]
    public void OnlyWhatArrivedIsRemoved()
    {
        Make("cloud", "a.txt=1", "b.txt=2", "c.txt=3"); var to = Make("to"); _cloud.Broken = "b.txt";
        var r = Go(Items("onedrive:\\", "a.txt", "b.txt", "c.txt"), to, move: true);
        Assert.AreEqual("a.txt=1 c.txt=3", Show(to)); Assert.AreEqual("b.txt=2", Show(_dir + "\\cloud")); Assert.AreEqual("b.txt", r.Failed.Single().Name); Assert.AreEqual(2, r.Done); Assert.HasCount(1, r.Left);
    }

    [TestMethod]
    public void WithoutAConnectionItStops()
    {
        var local = Make("local", "a.txt=1", "b.txt=2"); var t = Transfer.Plan(Items(local, "a.txt", "b.txt"), "onedrive:\\", true, _cloud); _cloud.Offline = true;
        var r = t.Run(true); Assert.AreEqual(1, _cloud.Calls); Assert.HasCount(2, r.Failed); Assert.IsEmpty(r.Originals);
    }

    [TestMethod]
    public void AFailedAddLeavesTheArchiveAsItWas()
    {
        var local = Make("local", "a.txt=new", "b.txt=new"); var zip = Zip("z", "a.txt=old", "c.txt=c"); var before = File.ReadAllBytes(zip);
        using (new FileStream(local + "\\b.txt", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.ThrowsExactly<IOException>(() => Go(Items(local, "a.txt", "b.txt"), zip, move: true, clashes: "a.txt"));
        CollectionAssert.AreEqual(before, File.ReadAllBytes(zip)); Assert.AreEqual("a.txt=new b.txt=new", Show(local));
    }

    [TestMethod]
    public void AFileOpenInItsProgramCanBeAdded()      // Word and others let others read
    {
        var local = Make("local", "a.txt=new"); var zip = Zip("z", "a.txt=old");
        using (new FileStream(local + "\\a.txt", FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) Go(Items(local, "a.txt"), zip, clashes: "a.txt");
        Assert.AreEqual("a.txt=new", Show(zip));
    }

    [TestMethod]
    public void ADamagedEntryKeepsTheFileItWasToReplace()
    {
        var zip = Zip("z", "a.txt=" + new string('x', 500)); var b = File.ReadAllBytes(zip); for (int i = 36; i < 42; i++) b[i] ^= 0xFF; File.WriteAllBytes(zip, b);
        var local = Make("local", "a.txt=mine"); var r = Go(Items(zip, "a.txt"), local, move: true, clashes: "a.txt");
        Assert.HasCount(1, r.Failed); Assert.AreEqual("a.txt=mine", Show(local)); CollectionAssert.AreEqual(b, File.ReadAllBytes(zip));
    }

    [TestMethod]
    public void TheRestOfAFolderStillArrives()
    {
        var zip = Zip("z", "d/a.txt=" + new string('x', 500), "d/b.txt=" + new string('y', 300_000), "d/c.txt=3"); var b = File.ReadAllBytes(zip); for (int i = 38; i < 44; i++) b[i] ^= 0xFF; File.WriteAllBytes(zip, b);
        var to = Make("to"); var r = Go(Items(zip, "d"), to, move: true);
        StringAssert.StartsWith(r.Failed.Single().Problem, "a.txt: "); Assert.AreEqual(300_000, new FileInfo(to + "\\d\\b.txt").Length); Assert.IsTrue(File.Exists(to + "\\d\\c.txt")); Assert.IsFalse(File.Exists(to + "\\d\\a.txt"));
        CollectionAssert.AreEqual(b, File.ReadAllBytes(zip));
    }

    // ---- archives ----

    [TestMethod]
    public void NamesThatDifferInCaseAreSeparateEntries()
    {
        var zip = Zip("z", "README.md=1", "readme.md=2", "d/A.txt=3", "d/a.txt=4"); var to = Make("to");
        Go(PaneLocation.Of(zip).List(true, null).Items.Select(e => new OnlineItem(zip + "\\" + e.Name, e.IsDir, e.Time)).ToList(), to, move: true);
        Assert.AreEqual("README.md=1 d\\A.txt=3 d\\a (2).txt=4 readme (2).md=2", Show(to)); Assert.AreEqual("", Show(zip));
    }

    [TestMethod]
    public void DeletingOneOfThemKeepsTheOther() { var zip = Zip("z", "README.md=1", "readme.md=2"); ZipOps.Delete(zip, new[] { ("readme.md", false) }); Assert.AreEqual("README.md=1", Show(zip)); }

    [TestMethod]
    public void AddingWithAnotherCaseReplaces() { var local = Make("local", "readme.md=new"); var zip = Zip("z", "README.md=old"); Go(Items(local, "readme.md"), zip, clashes: "readme.md"); Assert.AreEqual("readme.md=new", Show(zip)); }

    [TestMethod]
    public void IntoAndOutOfAFolderOfAnArchive()
    {
        var local = Make("local", "n\\deep\\a.txt=1", "b.txt=2"); Directory.CreateDirectory(local + "\\n\\empty"); var zip = Zip("z", "in/k.txt=k");
        Go(Items(local, "n", "b.txt"), zip + "\\in", move: true); Assert.AreEqual("in/b.txt=2 in/k.txt=k in/n/deep/a.txt=1", Show(zip)); Assert.AreEqual("", Show(local));
        var to = Make("to"); Go(Items(zip + "\\in", "n"), to, move: true); Assert.AreEqual("n\\deep\\a.txt=1", Show(to)); Assert.IsTrue(Directory.Exists(to + "\\n\\empty")); Assert.AreEqual("in/b.txt=2 in/k.txt=k", Show(zip));
    }

    [TestMethod]
    public void UnsafeNamesStayOutside()
    {
        var zip = Zip("z", "d/../../evil.txt=1", "ok.txt=2"); var to = Make("to\\here");
        var r = Go(Items(zip, "d", "ok.txt"), to); Assert.AreEqual("d", r.Failed.Single().Name); Assert.AreEqual("ok.txt=2", Show(to)); Assert.IsFalse(File.Exists(_dir + "\\to\\evil.txt")); Assert.IsFalse(File.Exists(_dir + "\\evil.txt"));
    }

    [TestMethod]
    public void AnArchiveOfItemsWithOneName()
    {
        var local = Make("local", "x\\a.txt=X", "y\\a.txt=Y"); ZipOps.CreateAt(_dir + "\\new.zip", new[] { local + "\\x\\a.txt", local + "\\y\\a.txt" }); Assert.AreEqual("a (2).txt=Y a.txt=X", Show(_dir + "\\new.zip"));
        Assert.ThrowsExactly<IOException>(() => ZipOps.CreateAt(_dir + "\\new.zip", new[] { local + "\\x\\a.txt" })); Assert.AreEqual("a (2).txt=Y a.txt=X", Show(_dir + "\\new.zip"));      // never overwrites
    }

    // ---- nothing to do, or not possible ----

    [TestMethod]
    public void An_item_arrives_under_the_name_it_was_given()
    {
        var local = Make("local", "a.txt=1", "b.txt=2"); Make("cloud");
        Transfer.Plan(Items(local, "a.txt", "b.txt"), "onedrive:\\", false, _cloud, i => "new " + Path.GetFileName(i.Path)).Run(true);
        Assert.AreEqual("new a.txt=1 new b.txt=2", Show(_dir + "\\cloud")); Assert.IsTrue(File.Exists(local + "\\a.txt"));      // a copy
        Make("local2", "c.txt=3"); var same = Items(Path.Combine(_dir, "local2"), "c.txt");
        Assert.IsFalse(Transfer.Plan(same, Path.Combine(_dir, "local2"), false, _cloud, i => "d.txt").Empty);      // next to itself under another name
        Assert.IsTrue(Transfer.Plan(same, Path.Combine(_dir, "local2"), false, _cloud, i => "C.TXT").Empty);
    }

    [TestMethod]
    public void AlreadyThere() { var local = Make("local", "a.txt=1"); Assert.IsTrue(Transfer.Plan(Items(local, "a.txt"), local, true).Empty); Make("cloud", "a.txt=1"); Assert.IsTrue(Transfer.Plan(Items("onedrive:\\", "a.txt"), "onedrive:\\", true, _cloud).Empty); }

    [TestMethod]
    public void AFolderIntoItself() { Make("cloud", "d\\sub\\a.txt=1"); var r = Go(Items("onedrive:\\", "d"), "onedrive:\\d\\sub", move: true); Assert.HasCount(1, r.Failed); Assert.AreEqual("d\\sub\\a.txt=1", Show(_dir + "\\cloud")); }

    [TestMethod]
    public void ArchivesAndOneDriveDoNotMix()
    {
        var zip = Zip("z", "a.txt=1"); var other = Zip("y", "b.txt=1"); Make("cloud", "c.txt=1");
        Assert.ThrowsExactly<IOException>(() => Go(Items(zip, "a.txt"), "onedrive:\\")); Assert.ThrowsExactly<IOException>(() => Go(Items("onedrive:\\", "c.txt"), zip)); Assert.ThrowsExactly<IOException>(() => Go(Items(zip, "a.txt"), other));
    }
}
