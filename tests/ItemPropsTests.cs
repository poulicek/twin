namespace Twin.Tests;

[TestClass]
public class ItemTipTests
{
    private static TipItem File(long size = 1500, string? folder = null, string cloud = "", FileAttributes attr = 0, bool dir = false, long dirSize = -1)
        => new("a.jpg", dir, size, dirSize, new DateTime(2026, 12, 21, 13, 5, 0), attr, folder, cloud);
    private static string Show(IEnumerable<TipFact> rows) => string.Join(" | ", rows.Select(r => r.Label + "=" + r.Value));

    [TestMethod] public void A_file_shows_size_with_exact_bytes_and_the_date()
        => Assert.AreEqual("Size=1.5 KB (1,500 bytes) | Modified=21 Dec 2026, 13:05", Show(ItemTip.Basic(File())));

    [TestMethod] public void A_tiny_file_has_no_bracket_and_flags_and_places_are_added_only_when_there_are_some()
    {
        Assert.AreEqual("Size=12 B | Modified=21 Dec 2026, 13:05 | Attributes=Read-only, Hidden | Folder=docs | OneDrive=Syncing…",
            Show(ItemTip.Basic(File(12, "docs", "Syncing…", FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.Archive))));
    }

    [TestMethod] public void A_folder_shows_its_size_only_when_it_is_known()
    {
        Assert.AreEqual("Modified=21 Dec 2026, 13:05", Show(ItemTip.Basic(File(-1, dir: true))));
        Assert.IsTrue(Show(ItemTip.Basic(File(-1, dir: true, dirSize: 5000))).StartsWith("Size=4.9 KB"));
    }

    [TestMethod] public void The_type_comes_first_and_the_kind_specific_rows_last()
    {
        var shell = new[] { new TipFact("Date taken", "1 Jan 2025"), new TipFact("Type", "JPEG image"), new TipFact("Dimensions", "4000 x 3000") };
        Assert.AreEqual("Type=JPEG image | Size=1.5 KB (1,500 bytes) | Modified=21 Dec 2026, 13:05 | Date taken=1 Jan 2025 | Dimensions=4000 x 3000", Show(ItemTip.All(File(), shell)));
    }

    [TestMethod] public void Only_real_items_get_a_tooltip()
    {
        Assert.IsTrue(ItemTip.Wanted(false, false, false));
        Assert.IsFalse(ItemTip.Wanted(true, false, false)); Assert.IsFalse(ItemTip.Wanted(false, true, false)); Assert.IsFalse(ItemTip.Wanted(false, false, true));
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
