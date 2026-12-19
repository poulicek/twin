namespace Twin.Tests;

// The address of a place inside an archive: made once from a path, then plain arithmetic on names. The disk is replaced by a list of archives.
[TestClass, DoNotParallelize]      // (it replaces the disk probe everybody uses)
public class ArchiveAddressTests
{
    private int _probes;
    private Func<string, bool> _was = File.Exists;

    [TestInitialize]
    public void Before()
    {
        _was = ZipPath.Exists; _probes = 0;
        ZipPath.Exists = p =>
        {
            if (!p.StartsWith(@"C:\data", StringComparison.OrdinalIgnoreCase) && !p.StartsWith(@"C:\my docs", StringComparison.OrdinalIgnoreCase) && !p.StartsWith(@"C:\DATA", StringComparison.OrdinalIgnoreCase)) return File.Exists(p);
            _probes++; return p.Equals(@"C:\data\Pack.zip", StringComparison.OrdinalIgnoreCase) || p.Equals(@"C:\my docs\a.b.zip", StringComparison.OrdinalIgnoreCase);
        };
    }
    [TestCleanup] public void After() => ZipPath.Exists = _was;

    [TestMethod]
    public void The_root_of_an_archive()
    {
        var a = ZipPath.Split(@"C:\data\Pack.zip")!.Value;
        Assert.AreEqual(@"C:\data\Pack.zip", a.Zip); Assert.AreEqual("", a.Inner);
        Assert.IsTrue(a.IsRoot); Assert.AreEqual(@"C:\data\Pack.zip", a.Display); Assert.IsNull(a.Parent);
        Assert.AreEqual(a, ZipPath.Split(@"C:\data\Pack.zip\")!.Value);
    }

    [TestMethod]
    public void A_file_and_a_folder_inside()
    {
        var f = ZipPath.Split(@"C:\data\Pack.zip\docs\deep\x.txt")!.Value;
        Assert.AreEqual("docs/deep/x.txt", f.Inner); Assert.AreEqual(@"C:\data\Pack.zip\docs\deep\x.txt", f.Display);
        Assert.AreEqual(new ArchiveAddress(@"C:\data\Pack.zip", "docs/deep"), f.Parent);
        Assert.AreEqual(new ArchiveAddress(@"C:\data\Pack.zip", ""), f.Parent!.Value.Parent!.Value.Parent);
        Assert.IsNull(f.Parent!.Value.Parent!.Value.Parent!.Value.Parent);
    }

    [TestMethod]
    public void Trailing_and_doubled_backslashes()
    {
        Assert.AreEqual("docs", ZipPath.Split(@"C:\data\Pack.zip\docs\")!.Value.Inner);
        Assert.AreEqual("docs", ZipPath.Split(@"C:\data\Pack.zip\\docs\\")!.Value.Inner);
        Assert.AreEqual("a/b", ZipPath.Split(@"C:\data\Pack.zip\a\b")!.Value.Inner);
    }

    [TestMethod]
    public void Slashes_after_the_archive_do_not_make_a_place()
    {
        Assert.IsNull(ZipPath.Split("C:\\data\\Pack.zip/docs"));
        Assert.AreEqual("a/b", ZipPath.Split(@"C:\data\Pack.zip\a/b")!.Value.Inner);      // (inside, both separators mean a level)
    }

    [TestMethod]
    public void Case_is_kept_as_typed()
    {
        var b = ZipPath.Split(@"C:\DATA\pack.ZIP\Docs\X.TXT")!.Value;      // (the disk is case-blind)
        Assert.AreEqual(@"C:\DATA\pack.ZIP", b.Zip); Assert.AreEqual("Docs/X.TXT", b.Inner); Assert.AreEqual(@"C:\DATA\pack.ZIP\Docs\X.TXT", b.Display);
    }

    [TestMethod]
    public void Names_with_spaces_and_dots()
    {
        var a = ZipPath.Split(@"C:\my docs\a.b.zip\my folder\v1.2 notes.txt")!.Value;
        Assert.AreEqual(@"C:\my docs\a.b.zip", a.Zip); Assert.AreEqual("my folder/v1.2 notes.txt", a.Inner);
        Assert.AreEqual(@"C:\my docs\a.b.zip\my folder\v1.2 notes.txt", a.Display);
    }

    [TestMethod]
    public void Joining_names_into_an_entry_path()
    {
        var root = ArchiveAddress.Root(@"C:\data\Pack.zip"); var docs = new ArchiveAddress(@"C:\data\Pack.zip", "docs");
        Assert.AreEqual("x.txt", root.EntryOf(null, "x.txt")); Assert.AreEqual("x.txt", root.EntryOf("", "x.txt"));
        Assert.AreEqual("docs/x.txt", docs.EntryOf("", "x.txt"));
        Assert.AreEqual("docs/a/b/x.txt", docs.EntryOf(@"a\b", "x.txt"));
        Assert.AreEqual("a/x.txt", root.EntryOf("a", "x.txt"));
        Assert.AreEqual("docs/a/x.txt", docs.EntryOf(new Entry { Folder = "a", Name = "x.txt" }));
        Assert.AreEqual("docs/x.txt", docs.EntryOf(new Entry { Name = "x.txt" }));
    }

    [TestMethod]
    public void From_the_path_on_screen_and_back()
    {
        var a = ArchiveAddress.Root(@"C:\data\Pack.zip");
        Assert.AreEqual(@"C:\data\Pack.zip\a\b\c.txt", a.DisplayOf("a/b/c.txt"));
        Assert.AreEqual("a/b/c.txt", a.EntryBelow(@"C:\data\Pack.zip\a\b\c.txt"));
        Assert.AreEqual("a/b", a.EntryBelow(@"C:\data\Pack.zip\a\b\"));
        Assert.AreEqual("a/b", ArchiveAddress.ToEntry(@"\a\b\"));
        Assert.AreEqual("n", ArchiveAddress.ToEntry("n"));
        Assert.AreEqual("a/b/c.txt", a.EntryBelow(a.DisplayOf("a/b/c.txt")));
    }

    [TestMethod]
    public void The_archive_file_is_an_item_of_its_folder_and_a_path_below_it_is_inside()
    {
        Assert.IsNull(ZipPath.Inside(@"C:\data\Pack.zip"));
        Assert.IsNull(ZipPath.Inside(@"C:\data\Pack.zip\"));
        Assert.AreEqual("x.txt", ZipPath.Inside(@"C:\data\Pack.zip\x.txt")!.Value.Inner);
        Assert.IsNull(ZipPath.Inside(@"C:\data\other.zip"));      // not an archive on the disk
        Assert.IsNull(ZipPath.Inside(@"C:\data\file.txt"));
    }

    [TestMethod]
    public void A_path_without_an_archive_never_touches_the_disk()
    {
        Assert.IsNull(ZipPath.Split(@"C:\data\folder\x.txt")); Assert.IsNull(ZipPath.Split(@"onedrive:\x")); Assert.AreEqual(0, _probes);
    }

    [TestMethod]
    public void An_address_made_once_is_handed_down_without_asking_the_disk_again()
    {
        var a = ZipPath.Split(@"C:\data\Pack.zip\docs")!.Value;
        Assert.AreEqual(1, _probes);
        var names = Enumerable.Range(0, 500).Select(i => a.EntryOf(null, "f" + i)).ToList();
        var shown = names.Select(a.DisplayOf).ToList(); var back = shown.Select(a.EntryBelow).ToList();
        Assert.AreEqual(1, _probes);
        CollectionAssert.AreEqual(names.Select(n => n.Replace("docs/", "")).Select(n => "f" + n[1..]).ToList(), names.Select(n => n[5..]).ToList());
        Assert.AreEqual("docs/f7", names[7]); Assert.AreEqual("docs/f7", back[7].Replace("docs/", "docs/"));
    }
}
