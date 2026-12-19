using System.IO.Compression;

namespace Twin.Tests;

// A typed or pasted path that points inside an archive: opened when it exists there, like a path on the disk.
[TestClass]
public class ZipPlacesTests
{
    private string _dir = "", _zip = "";

    [TestInitialize] public void Make()
    {
        _dir = Path.Combine(Path.GetTempPath(), "twin-zipplaces-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(_dir);
        _zip = Path.Combine(_dir, "pack.zip");
        using var za = ZipFile.Open(_zip, ZipArchiveMode.Create);
        foreach (var n in new[] { "top.txt", "docs/a.txt", "docs/deep/b.txt" }) { using var w = new StreamWriter(za.CreateEntry(n).Open()); w.Write("x"); }
    }

    [TestCleanup] public void Clean() { try { Directory.Delete(_dir, true); } catch { } }

    [TestMethod] public void A_folder_inside_the_archive_is_opened()
    {
        Assert.AreEqual((_zip + @"\docs", (string?)null), Places.Resolve(_zip + @"\docs", ""));
        Assert.AreEqual((_zip + @"\docs\deep", (string?)null), Places.Resolve(_zip + @"\docs\deep\", ""));      // (a trailing backslash does no harm)
        Assert.AreEqual((_zip + @"\DOCS", (string?)null), Places.Resolve("\"" + _zip + @"\DOCS"" ", ""));      // (quotes, spaces; the case stays as typed, as on the disk)
        Assert.AreEqual((_zip + @"\docs\deep", (string?)null), Places.Resolve(_zip + "/docs/deep", ""));      // (slashes as inside the archive)
    }

    [TestMethod] public void A_file_inside_the_archive_opens_its_folder_with_the_cursor_on_it()
    {
        Assert.AreEqual((_zip + @"\docs", (string?)"a.txt"), Places.Resolve(_zip + @"\docs\a.txt", ""));
        Assert.AreEqual((_zip, (string?)"top.txt"), Places.Resolve(_zip + @"\top.txt", ""));
    }

    [TestMethod] public void A_path_that_is_not_in_the_archive_is_not_a_place()
    {
        Assert.IsNull(Places.Resolve(_zip + @"\nothing", ""));
        Assert.IsNull(Places.Resolve(_zip + @"\docs\nothing\more", ""));
        Assert.IsNull(Places.Resolve(_zip + @"\docs\a.txt\more", ""));      // (a file is no folder)
    }

    [TestMethod] public void The_archive_itself_is_still_a_file_of_its_folder()
    {
        Assert.AreEqual((_dir, (string?)"pack.zip"), Places.Resolve(_zip, ""));
    }

    [TestMethod] public void Kind_tells_folder_file_and_nothing()
    {
        Assert.AreEqual('d', ZipOps.Kind(_zip, "docs")); Assert.AreEqual('d', ZipOps.Kind(_zip, "")); Assert.AreEqual('f', ZipOps.Kind(_zip, "docs/a.txt"));
        Assert.AreEqual('-', ZipOps.Kind(_zip, "docs/b.txt")); Assert.AreEqual('-', ZipOps.Kind(Path.Combine(_dir, "missing.zip"), "docs"));
    }
}
