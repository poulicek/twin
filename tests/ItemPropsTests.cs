namespace Twin.Tests;

[TestClass]
public class ItemPropsTests
{
    private static PropItem File(long size = 1500, string? folder = null, FileAttributes attr = 0, bool dir = false, long dirSize = -1)
        => new(dir, size, dirSize, new DateTime(2026, 12, 21, 13, 5, 0), attr, folder);
    private static string Show(IEnumerable<PropFact> rows) => string.Join(" | ", rows.Select(r => r.Label + "=" + r.Value));

    [TestMethod] public void A_file_shows_size_with_exact_bytes_and_the_date()
        => Assert.AreEqual("Size=1.5 KB (1,500 bytes) | Modified=21 Dec 2026, 13:05", Show(ItemProps.Basic(File())));

    [TestMethod] public void A_tiny_file_has_no_bracket_and_flags_and_folder_are_added_only_when_there_are_some()
    {
        Assert.AreEqual("Size=12 B | Modified=21 Dec 2026, 13:05 | Attributes=Read-only, Hidden | Folder=docs",
            Show(ItemProps.Basic(File(12, "docs", FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.Archive))));
    }

    [TestMethod] public void A_folder_shows_its_size_only_when_it_is_known()
    {
        Assert.AreEqual("Modified=21 Dec 2026, 13:05", Show(ItemProps.Basic(File(-1, dir: true))));
        Assert.IsTrue(Show(ItemProps.Basic(File(-1, dir: true, dirSize: 5000))).StartsWith("Size=4.9 KB"));
    }

    [TestMethod] public void The_type_comes_first_and_the_kind_specific_rows_last()
    {
        var shell = new[] { new PropFact("Date taken", "1 Jan 2025"), new PropFact("Type", "JPEG image"), new PropFact("Dimensions", "4000 x 3000") };
        Assert.AreEqual("Type=JPEG image | Size=1.5 KB (1,500 bytes) | Modified=21 Dec 2026, 13:05 | Date taken=1 Jan 2025 | Dimensions=4000 x 3000", Show(ItemProps.All(File(), shell)));
    }

    [TestMethod] public void The_status_line_says_type_size_and_date_bare_and_names_the_rest()
    {
        var shell = new[] { new PropFact("Type", "JPEG image"), new PropFact("Dimensions", "4000 x 3000"), new PropFact("Length", "0:01:23") };
        Assert.AreEqual("JPEG image  ·  1.5 KB (1,500 bytes)  ·  21 Dec 2026, 13:05  ·  Dimensions: 4000 x 3000  ·  Length: 0:01:23", ItemProps.Line(ItemProps.All(File(), shell)));
        Assert.AreEqual("", ItemProps.Line(Array.Empty<PropFact>()));
    }

    [TestMethod] public void Windows_tells_the_type_and_the_size_of_a_picture_it_knows()
    {
        var f = Path.Combine(Path.GetTempPath(), "tip" + Guid.NewGuid().ToString("N") + ".png");
        using (var b = new System.Drawing.Bitmap(40, 30)) b.Save(f, System.Drawing.Imaging.ImageFormat.Png);
        try
        {
            var rows = ShellProps.Read(f, false);
            Assert.IsTrue(rows.Any(r => r.Label == "Type" && r.Value.Length > 0), Show(rows));
            Assert.IsTrue(rows.Any(r => r.Label == "Dimensions" && r.Value.Contains("40") && r.Value.Contains("30")), Show(rows));
        }
        finally { System.IO.File.Delete(f); }
    }
}
