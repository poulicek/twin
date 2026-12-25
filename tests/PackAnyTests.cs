using System.IO.Compression;

namespace Twin.Tests;

// "Copy as ZIP" from any place: the items of a folder, of OneDrive (a folder stands for it here), of an archive, or a mixture, become one archive.
[TestClass]
public sealed class PackAnyTests
{
    private string _dir = "";

    private FakeCloud _cloud = null!;

    [TestInitialize] public void Make() { _dir = TestFiles.NewDir(); Directory.CreateDirectory(_dir + "\\cloud"); _cloud = new(_dir + "\\cloud"); }
    [TestCleanup] public void Clean() => Directory.Delete(_dir, true);

    private string File_(string rel, string text) { var p = Path.Combine(_dir, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, text); return p; }
    private static OnlineItem I(string path, bool dir = false) => new(path, dir, DateTime.Now);
    private static string Show(string zip) => TestFiles.Show(zip);

    [TestMethod] public void Items_of_a_folder_on_the_disk_are_packed_where_they_are()
    {
        var a = File_("local\\a.txt", "1"); var b = File_("local\\sub\\b.txt", "2"); var zip = Path.Combine(_dir, "out.zip"); var stage = Path.Combine(_dir, "stage"); Directory.CreateDirectory(stage);
        Transfer.Pack(new[] { I(a), I(Path.GetDirectoryName(b)!, true) }, stage, zip, _cloud);
        Assert.AreEqual("a.txt=1 sub/b.txt=2", Show(zip));
        Assert.IsEmpty(Directory.GetFileSystemEntries(stage));      // (nothing needed a copy first)
    }

    [TestMethod] public void Items_of_OneDrive_are_copied_to_the_stage_first()
    {
        File_("cloud\\Docs\\x.txt", "cloud"); File_("cloud\\Docs\\sub\\y.txt", "deep"); File_("cloud\\top.txt", "t");
        var zip = Path.Combine(_dir, "out.zip"); var stage = Path.Combine(_dir, "stage"); Directory.CreateDirectory(stage);
        Transfer.Pack(new[] { I("onedrive:\\Docs", true), I("onedrive:\\top.txt") }, stage, zip, _cloud);
        Assert.AreEqual("Docs/sub/y.txt=deep Docs/x.txt=cloud top.txt=t", Show(zip));
    }

    [TestMethod] public void Items_of_an_archive_and_of_the_disk_can_be_mixed()
    {
        var src = TestFiles.Zip(Path.Combine(_dir, "src.zip"), "in/z.txt=zipped");
        var a = File_("local\\a.txt", "1"); var zip = Path.Combine(_dir, "out.zip"); var stage = Path.Combine(_dir, "stage"); Directory.CreateDirectory(stage);
        Transfer.Pack(new[] { I(a), I(src + "\\in", true) }, stage, zip, _cloud);
        Assert.AreEqual("a.txt=1 in/z.txt=zipped", Show(zip));
    }

    [TestMethod] public void When_an_item_does_not_arrive_there_is_no_archive()
    {
        File_("cloud\\x.txt", "1"); var a = File_("local\\a.txt", "1"); var zip = Path.Combine(_dir, "out.zip"); var stage = Path.Combine(_dir, "stage"); Directory.CreateDirectory(stage);
        _cloud.Offline = true;
        Assert.ThrowsExactly<IOException>(() => Transfer.Pack(new[] { I(a), I("onedrive:\\x.txt") }, stage, zip, _cloud));
        Assert.IsFalse(File.Exists(zip));
    }
}
