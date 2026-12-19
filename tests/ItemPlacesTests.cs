using System.IO.Compression;

namespace Twin.Tests;

// What kind of place an item is in, asked once per operation: ItemPlaces, and that Transfer / Transfer.Pack ask it instead of the disk.
// [DoNotParallelize]: the tests replace the disk probe of archives (ZipPath.Exists) to count it.
[TestClass, DoNotParallelize]
public class ItemPlacesTests
{
    private Func<string, bool> _was = null!; private readonly List<string> _probes = new(); private string _dir = "";

    [TestInitialize] public void Before()
    {
        _was = ZipPath.Exists; ZipPath.Exists = p => { _probes.Add(p); return _was(p); };
        _dir = Path.Combine(Path.GetTempPath(), "Twin.Tests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(_dir);
    }
    [TestCleanup] public void After() { ZipPath.Exists = _was; Directory.Delete(_dir, true); }

    private string MakeZip(string rel, params string[] entries)
    {
        var p = Path.Combine(_dir, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        using var za = ZipFile.Open(p, ZipArchiveMode.Create); foreach (var e in entries) za.CreateEntry(e);
        return p;
    }
    private string MakeFile(string rel) { var p = Path.Combine(_dir, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, "x"); return p; }
    private static OnlineItem I(string path, bool dir = false) => new(path, dir, default);

    [TestMethod] public void The_kind_of_an_item_is_a_folder_an_archive_or_an_online_service_and_an_archive_file_is_a_file_of_its_folder()
    {
        var z = MakeZip("a.zip", "x.txt"); var places = new ItemPlaces();
        Assert.AreEqual(LocationKind.Folder, places.KindOf(MakeFile("f.txt"))); Assert.AreEqual(LocationKind.Folder, places.KindOf(z));
        Assert.AreEqual(LocationKind.Zip, places.KindOf(z + "\\x.txt")); Assert.AreEqual(LocationKind.Online, places.KindOf(@"onedrive:\a.jpg")); Assert.AreEqual(LocationKind.Online, places.KindOf(@"gdrive:\*me\a.jpg"));
    }

    [TestMethod] public void The_disk_is_probed_once_per_path_however_often_it_is_asked_and_never_for_a_path_without_an_archive_part()
    {
        var z = MakeZip("a.zip", "x.txt"); var places = new ItemPlaces(); _probes.Clear();
        for (int i = 0; i < 5; i++) { places.KindOf(z); places.KindOf(z + "\\x.txt"); places.KindOf(@"C:\plain\f.txt"); places.KindOf(@"onedrive:\a.zip"); }
        CollectionAssert.AreEquivalent(new[] { z, z }, _probes);      // (once for the archive file, once for the item inside it; the others have no archive part or are online)
    }

    [TestMethod] public void A_destination_is_asked_once()
    {
        var places = new ItemPlaces(); var to = Path.Combine(_dir, "t.zip"); _probes.Clear();
        for (int i = 0; i < 4; i++) Assert.AreEqual(LocationKind.Folder, places.Place(to).Kind);      // (no such archive: a folder)
        Assert.HasCount(1, _probes);
    }

    [TestMethod] public void A_plain_F5_asks_the_disk_once_per_item_from_the_rules_to_the_transfer()
    {
        var z = MakeZip("src\\a.zip", "x.txt"); var f = MakeFile("src\\b.txt"); var to = Path.Combine(_dir, "to"); Directory.CreateDirectory(to);
        var from = new[] { I(z), I(f) }; var places = new ItemPlaces(); _probes.Clear();
        var kinds = places.KindsOf(from); var toKind = places.Place(to).Kind;      // (the dialog's question)
        Assert.IsTrue(FileRoute.MayGo(kinds, toKind).Ok); Assert.IsTrue(FileRoute.MayGo(places.KindsOf(from), toKind, false).Ok);      // (the check before the copy)
        var plan = Transfer.Plan(from, to, false, null, null, places); Assert.IsFalse(plan.Empty);
        CollectionAssert.AreEqual(new[] { z }, _probes);      // (the archive file once; a plan of its own used to ask again and again)
    }

    [TestMethod] public void A_plan_without_shared_places_still_asks_each_item_once()
    {
        var z = MakeZip("src\\a.zip", "x.txt"); var to = Path.Combine(_dir, "to"); Directory.CreateDirectory(to); _probes.Clear();
        Transfer.Plan(new[] { I(z), I(z + "\\x.txt") }, to, false);
        Assert.AreEqual(2, _probes.Count(p => p == z));      // (the archive file and an item inside it: one path each)
        Assert.AreEqual(2, _probes.Count);
    }

    [TestMethod] public void A_move_to_a_folder_that_holds_a_same_named_item_stays_a_no_op_and_a_copy_under_another_name_does_not()
    {
        var f = MakeFile("here\\a.txt");
        Assert.IsTrue(Transfer.Plan(new[] { I(f) }, Path.GetDirectoryName(f)!, true).Empty);
        Assert.IsFalse(Transfer.Plan(new[] { I(f) }, Path.GetDirectoryName(f)!, false, null, _ => "b.txt").Empty);
    }

    [TestMethod] public void Packing_an_archive_file_of_a_disk_folder_packs_it_whole_and_asks_the_disk_once()
    {
        var inner = MakeZip("local\\inner.zip", "x.txt"); var t = MakeFile("local\\t.txt"); var zip = Path.Combine(_dir, "out.zip"); var stage = Path.Combine(_dir, "stage"); Directory.CreateDirectory(stage);
        var places = new ItemPlaces(); _probes.Clear();
        Transfer.Pack(new[] { I(inner), I(t) }, stage, zip, null, null, places);
        using var z = ZipFile.OpenRead(zip);
        CollectionAssert.AreEquivalent(new[] { "inner.zip", "t.txt" }, z.Entries.Select(e => e.FullName).ToArray());
        CollectionAssert.AreEqual(new[] { inner }, _probes);
        Assert.IsEmpty(Directory.GetFileSystemEntries(stage));
    }

    [TestMethod] public void The_refusal_of_a_pair_says_the_same_words_before_and_inside_the_transfer()
    {
        var z = MakeZip("a.zip", "x"); var places = new ItemPlaces(); var from = new[] { I(z + "\\x") };
        var said = FileRoute.MayGo(places.KindsOf(from), places.Place(z).Kind);
        Assert.IsFalse(said.Ok);
        Assert.AreEqual(said.Why, Assert.ThrowsExactly<IOException>(() => Transfer.Plan(from, z, false, null, null, places)).Message);
    }
}
