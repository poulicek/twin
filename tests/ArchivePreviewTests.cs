using System.IO.Compression;
using Twin;

namespace Twin.Tests;

// The preview of files inside an archive.
[TestClass]
public class ArchivePreviewTests
{
    private string _dir = "", _zip = "";

    [TestInitialize] public void Make()
    {
        _dir = Directory.CreateTempSubdirectory("twin-preview").FullName;
        _zip = Path.Combine(_dir, "a.zip");
        using var za = ZipFile.Open(_zip, ZipArchiveMode.Create);
        using (var w = new StreamWriter(za.CreateEntry("docs/a.txt").Open())) w.Write("Hello\nworld");
    }

    [TestCleanup] public void Remove() => Directory.Delete(_dir, true);

    private static Entry E(string name, long size = 10) { var e = new Entry { Size = size }; e.Rename(name); return e; }

    [TestMethod] public void A_text_is_read_from_the_archive()
    {
        Assert.AreEqual("Hello\nworld", TextFile.Load(_zip + @"\docs\a.txt").Text);
        Assert.AreNotEqual("", TextFile.Load(_zip + @"\docs\gone.txt").Note);
    }

    [TestMethod] public void A_copy_is_unpacked_once_and_a_file_on_the_disk_is_its_own()
    {
        var copy = ArchivePreview.Local(_zip + @"\docs\a.txt");
        Assert.AreEqual("Hello\nworld", File.ReadAllText(copy));
        Assert.AreEqual(copy, ArchivePreview.Local(_zip + @"\docs\a.txt"));
        Assert.AreEqual(_zip, ArchivePreview.Local(_zip));
        Assert.IsFalse(ArchivePreview.Is(_zip));
    }

    [TestMethod] public void The_view_shows_files_in_an_archive_but_no_picture_of_a_large_one()
    {
        var at = PaneLocation.Of(_zip + @"\docs");
        var thumbs = Thumbnails.Shared;
        Assert.AreEqual(FullKind.Text, FullView.KindOf(E("a.txt", ArchivePreview.MaxCopy + 1), at));
        Assert.AreEqual(FullKind.Picture, FullView.KindOf(E("a.jpg"), at, thumbnails: thumbs));
        Assert.AreEqual(FullKind.Empty, FullView.KindOf(E("a.jpg", ArchivePreview.MaxCopy + 1), at, thumbnails: thumbs));
    }
}
