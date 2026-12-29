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
        Assert.AreEqual("Modified=21 Dec 2026, 13:05 | Size=4.9 KB (5,000 bytes)", Show(ItemProps.Basic(File(-1, dir: true, dirSize: 5000))));      // (late: after what was there)
    }

    [TestMethod] public void What_windows_tells_later_is_only_added_after_the_text_that_was_there()
    {
        var shell = new[] { new PropFact("Type", "JPEG image"), new PropFact("Dimensions", "4000 x 3000"), new PropFact("Length", "0:01:23") };
        var before = ItemProps.Status(File(), null, Array.Empty<PropFact>());
        var after = ItemProps.Status(File(), null, shell);
        Assert.AreEqual("1.5 KB (1,500 bytes)  ·  21 Dec 2026, 13:05", before);
        Assert.AreEqual(before + "  ·  JPEG image  ·  Dimensions: 4000 x 3000  ·  Length: 0:01:23", after);
        Assert.AreEqual("", ItemProps.Status(File(-1, dir: true) with { Time = default }, null, Array.Empty<PropFact>()));
    }

    [TestMethod] public void The_tooltip_of_a_cut_off_line_has_one_fact_per_line()
    {
        var line = ItemProps.Status(File(), "3 files · 1 KB", new[] { new PropFact("Type", "JPEG image"), new PropFact("Length", "0:01:23") });
        Assert.AreEqual("1.5 KB (1,500 bytes)\n21 Dec 2026, 13:05\n3 files · 1 KB\nJPEG image\nLength: 0:01:23", ItemProps.Tip(line));
    }

    [TestMethod] public void Beside_notes_only_the_type_is_said()
    {
        Assert.AreEqual("Markdown file (.md)", ItemProps.Kind(new Entry { Name = "Plan v1.2.MD" }));
        Assert.AreEqual("Text file (.txt)", ItemProps.Kind(new Entry { Name = "<new>", IsAdd = true, IsNew = true }));
        Assert.AreEqual("File", ItemProps.Kind(new Entry { Name = "LICENSE" }));
        Assert.AreEqual("Folder", ItemProps.Kind(new Entry { Name = "docs.old", IsDir = true }));
        Assert.AreEqual("Folder", ItemProps.Kind(new Entry { Name = "..", IsUp = true }));
        Assert.AreEqual("Text file (.txt)  ·  docs\\sub", ItemProps.Beside(new Entry { Name = "a.txt", Folder = @"docs\sub" }));
        Assert.AreEqual("Text file (.txt)", ItemProps.Beside(new Entry { Name = "a.txt", Folder = "" }));
    }

    [TestMethod] public void The_extra_text_of_the_open_folder_sits_between_the_two()
        => Assert.AreEqual("21 Dec 2026, 13:05  ·  3 files  ·  File folder", ItemProps.Status(File(-1, dir: true), "3 files", new[] { new PropFact("Type", "File folder") }));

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
