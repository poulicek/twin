namespace Twin.Tests;

// F5 / F6 "as ZIP": the name of the one archive that holds the items.
[TestClass]
public class TransferZipTests
{
    private static Entry F(string name) { var e = new Entry(); e.Rename(name); return e; }
    private static Entry D(string name) => new() { Name = name, Stem = name, IsDir = true };
    private static string? P(string text, string zipBase, params Entry[] items) { var (p, problem) = TransferName.ResolveZip(text, items, @"C:\Work", zipBase); return p ?? "!" + problem; }

    [TestMethod] public void The_untouched_field_gives_the_name_of_the_item_or_of_the_folder_the_items_are_in()
    {
        Assert.AreEqual("report.zip", P(TransferName.Default(new[] { F("report.docx") }), "Trips", F("report.docx")));
        Assert.AreEqual("Photos.zip", P(TransferName.Default(new[] { D("Photos") }), "Trips", D("Photos")));
        Assert.AreEqual("Trips.zip", P(TransferName.Default(new[] { F("a.txt"), F("b.txt") }), "Trips", F("a.txt"), F("b.txt")));
        Assert.AreEqual("Archive.zip", P("[Name].[E]", "", F("a.txt"), F("b.txt")));      // (items from search results have no folder)
    }

    [TestMethod] public void A_typed_name_gets_the_ending_when_it_lacks_one_and_folders_are_kept()
    {
        Assert.AreEqual("backup.zip", P("backup", "Trips", F("a.txt"), F("b.txt")));
        Assert.AreEqual("Backup.ZIP", P("Backup.ZIP", "Trips", F("a.txt")));      // (an ending that is there stays as typed)
        Assert.AreEqual(@"2026\old\backup.zip", P(@"2026\old\backup", "Trips", F("a.txt"), F("b.txt")));
        Assert.AreEqual("backup.zip", P("backup.docx", "Trips", F("report.docx")));      // (the field starts with the item's name: its ending is not part of the archive's)
        Assert.AreEqual("notes.txt.zip", P("notes.txt", "Trips", F("a.txt"), F("b.txt")));      // (several items: no ending of theirs to drop)
    }

    [TestMethod] public void Variables_are_worked_out_with_the_first_item()
    {
        Assert.AreEqual("report - copy.zip", P("[Name] - copy", "Trips", F("report.docx")));
        Assert.AreEqual("a.zip", P("[Name]", "Trips", F("a.txt"), F("b.txt")));
    }

    [TestMethod] public void A_name_that_cannot_be_one_is_refused()
    {
        StringAssert.StartsWith(P("a?b", "Trips", F("a.txt"), F("b.txt")), "!");
        StringAssert.StartsWith(P(@"..\x", "Trips", F("a.txt")), "!");
        Assert.AreEqual("!Nothing to pack", P("x", "Trips"));
    }
}
