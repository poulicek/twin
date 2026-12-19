namespace Twin.Tests;

// Where items may go and what a paste, drop or delete means, for every kind of place: FileRoute.
[TestClass]
public class FileRouteTests
{
    private const DragDropEffects Both = DragDropEffects.Copy | DragDropEffects.Move;

    [TestMethod] public void An_item_is_already_in_its_own_folder_local_or_online()
    {
        Assert.IsTrue(FileRoute.AlreadyIn(@"C:\a\b.txt", @"C:\a")); Assert.IsTrue(FileRoute.AlreadyIn(@"C:\a\b.txt", @"c:\A\"));
        Assert.IsFalse(FileRoute.AlreadyIn(@"C:\a\b.txt", @"C:\a\b")); Assert.IsFalse(FileRoute.AlreadyIn(@"C:\a\b.txt", @"C:\"));
        Assert.IsTrue(FileRoute.AlreadyIn(@"onedrive:\x\y.jpg", @"onedrive:\x")); Assert.IsFalse(FileRoute.AlreadyIn(@"onedrive:\x\y.jpg", @"gdrive:\x"));
    }

    [TestMethod] public void A_folder_never_goes_into_itself_or_below_itself()
    {
        Assert.IsTrue(FileRoute.IntoItself(@"C:\a", true, @"C:\a")); Assert.IsTrue(FileRoute.IntoItself(@"C:\a", true, @"C:\A\b"));
        Assert.IsFalse(FileRoute.IntoItself(@"C:\a", true, @"C:\ab")); Assert.IsFalse(FileRoute.IntoItself(@"C:\a", false, @"C:\a\b"));
    }

    [TestMethod] public void Copied_into_its_own_folder_an_item_is_copied_next_to_itself_and_moved_there_it_goes_the_usual_way()
    {
        var items = new[] { @"C:\a\1.txt", @"C:\b\2.txt" };
        var (here, rest) = FileRoute.Split(items, p => p, @"C:\a", move: false);
        CollectionAssert.AreEqual(new[] { @"C:\a\1.txt" }, here); CollectionAssert.AreEqual(new[] { @"C:\b\2.txt" }, rest);
        (here, rest) = FileRoute.Split(items, p => p, @"C:\a", move: true);
        Assert.IsEmpty(here); Assert.HasCount(2, rest);
    }

    [TestMethod] public void Online_items_move_within_an_account_and_are_copied_to_another()
    {
        var a = new List<(string, bool)> { (@"onedrive:\x\p.jpg", false) };
        Assert.AreEqual(DragDropEffects.Move, FileRoute.OnlineDrop(a, false, @"onedrive:\y", false, false, Both));
        Assert.AreEqual(DragDropEffects.Copy, FileRoute.OnlineDrop(a, false, @"onedrive:\y", true, false, Both));
        Assert.AreEqual(DragDropEffects.Copy, FileRoute.OnlineDrop(a, false, @"onedrive:\*b@example.com\y", false, false, Both));
        Assert.AreEqual(DragDropEffects.Copy, FileRoute.OnlineDrop(a, false, @"gdrive:\y", false, false, Both));
        Assert.AreEqual(DragDropEffects.Copy, FileRoute.OnlineDrop(a, false, @"C:\y", false, false, Both));
        Assert.AreEqual(DragDropEffects.Move, FileRoute.OnlineDrop(a, false, @"C:\y", false, true, Both));
        Assert.AreEqual(DragDropEffects.Copy, FileRoute.OnlineDrop(a, false, @"onedrive:\y", false, false, DragDropEffects.Copy));      // (the source allows only a copy)
    }

    [TestMethod] public void Online_items_are_not_dropped_where_they_are_or_into_themselves()
    {
        var a = new List<(string, bool)> { (@"onedrive:\x\p.jpg", false) };
        Assert.AreEqual(DragDropEffects.None, FileRoute.OnlineDrop(a, false, @"onedrive:\x", false, false, Both));
        Assert.AreEqual(DragDropEffects.Copy, FileRoute.OnlineDrop(a, false, @"onedrive:\x", true, false, Both));      // (Ctrl: a copy there)
        var d = new List<(string, bool)> { (@"onedrive:\x", true) };
        Assert.AreEqual(DragDropEffects.None, FileRoute.OnlineDrop(d, false, @"onedrive:\x\sub", true, false, Both));
    }

    [TestMethod] public void Local_files_dropped_on_an_online_folder_are_copied_and_Shift_moves_them()
    {
        var none = new List<(string, bool)>();
        Assert.AreEqual(DragDropEffects.Copy, FileRoute.OnlineDrop(none, true, @"onedrive:\x", false, false, Both));
        Assert.AreEqual(DragDropEffects.Move, FileRoute.OnlineDrop(none, true, @"onedrive:\x", false, true, Both));
        Assert.AreEqual(DragDropEffects.None, FileRoute.OnlineDrop(none, false, @"onedrive:\x", false, false, Both));      // (virtual files: nothing to carry)
    }

    [TestMethod] public void Dropping_local_files_where_they_are_is_pointless_unless_a_key_asks_for_more()
    {
        var f = new[] { @"C:\a\1.txt", @"C:\a\2.txt" };
        Assert.IsTrue(FileRoute.PointlessDrop(f, @"C:\a", false)); Assert.IsFalse(FileRoute.PointlessDrop(f, @"C:\a", true));
        Assert.IsFalse(FileRoute.PointlessDrop(f, @"C:\b", false));
        Assert.IsTrue(FileRoute.PointlessDrop(new[] { @"C:\a" }, @"C:\a\", true));      // (a folder on itself: never)
    }

    [TestMethod] public void Deleting_asks_what_the_place_does_with_the_items()
    {
        Assert.AreEqual(("Move 2 items to the Recycle Bin?", "Recycle"), FileRoute.Delete(LocationKind.Folder, false, "2 items"));
        Assert.AreEqual(("Permanently delete 2 items? This cannot be undone.", "Delete"), FileRoute.Delete(LocationKind.Folder, true, "2 items"));
        Assert.AreEqual("Delete", FileRoute.Delete(LocationKind.Zip, false, "x").Button); StringAssert.Contains(FileRoute.Delete(LocationKind.Zip, false, "x").Question, "cannot be undone");
        Assert.AreEqual("Delete from Google Drive? The items go to its trash.", FileRoute.Delete(LocationKind.Online, false, "x", "Google Drive", "trash").Question);
    }

    // ---- which kinds of place may go into which ----
    private const string NoFolder = "Open a folder first", NoDirs = "A folder cannot be added inside an archive here", NoZipZip = "Copying between archives is not supported", NoMix = "Archives and online drives cannot be combined";

    // from (F folder, Z archive, O online) x to x with sub-folders: "" = may, else why not. As ZIP: only the sub-folders (and This PC) can refuse.
    [TestMethod]
    [DataRow("Folder", "Folder", false, "")] [DataRow("Folder", "Folder", true, "")]
    [DataRow("Folder", "Zip", false, "")] [DataRow("Folder", "Zip", true, NoDirs)]
    [DataRow("Folder", "Online", false, "")] [DataRow("Folder", "Online", true, "")]
    [DataRow("Zip", "Folder", false, "")] [DataRow("Zip", "Folder", true, "")]
    [DataRow("Zip", "Zip", false, NoZipZip)] [DataRow("Zip", "Zip", true, NoDirs)]
    [DataRow("Zip", "Online", false, NoMix)] [DataRow("Zip", "Online", true, NoMix)]
    [DataRow("Online", "Folder", false, "")] [DataRow("Online", "Folder", true, "")]
    [DataRow("Online", "Zip", false, NoMix)] [DataRow("Online", "Zip", true, NoDirs)]
    [DataRow("Online", "Online", false, "")] [DataRow("Online", "Online", true, "")]
    [DataRow("Folder", "ThisPc", false, NoFolder)] [DataRow("Zip", "ThisPc", true, NoFolder)] [DataRow("Online", "ThisPc", false, NoFolder)]
    public void Which_places_take_items_of_which(string from, string to, bool subFolders, string why)
    {
        var v = FileRoute.MayGo(new[] { Enum.Parse<LocationKind>(from) }, Enum.Parse<LocationKind>(to), subFolders);
        Assert.AreEqual(why.Length == 0, v.Ok); Assert.AreEqual(why, v.Why);
    }

    [TestMethod] public void As_ZIP_any_place_may_send_to_any_folder_place_but_sub_folders_need_one_that_has_them()
    {
        foreach (var from in new[] { LocationKind.Folder, LocationKind.Zip, LocationKind.Online })
        {
            foreach (var to in new[] { LocationKind.Folder, LocationKind.Zip, LocationKind.Online }) Assert.IsTrue(FileRoute.MayGo(new[] { from }, to, false, asZip: true).Ok, $"{from} -> {to}");
            Assert.IsFalse(FileRoute.MayGo(new[] { from }, LocationKind.Zip, true, asZip: true).Ok); Assert.IsTrue(FileRoute.MayGo(new[] { from }, LocationKind.Online, true, asZip: true).Ok);
            Assert.AreEqual(NoFolder, FileRoute.MayGo(new[] { from }, LocationKind.ThisPc, false, asZip: true).Why);
        }
    }

    [TestMethod] public void Items_from_several_kinds_are_refused_when_any_of_them_is()
    {
        Assert.AreEqual(NoMix, FileRoute.MayGo(new[] { LocationKind.Folder, LocationKind.Online }, LocationKind.Zip).Why);
        Assert.IsTrue(FileRoute.MayGo(new[] { LocationKind.Folder, LocationKind.Zip, LocationKind.Online }, LocationKind.Folder).Ok);
        Assert.IsTrue(FileRoute.MayGo(Array.Empty<LocationKind>(), LocationKind.Zip).Ok);
    }

    [TestMethod] public void A_transfer_refuses_with_the_words_of_the_same_rule()
    {
        var dir = Path.Combine(Path.GetTempPath(), "Twin.Tests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        try
        {
            var z = Path.Combine(dir, "a.zip"); using (var za = System.IO.Compression.ZipFile.Open(z, System.IO.Compression.ZipArchiveMode.Create)) za.CreateEntry("x");
            var ex = Assert.ThrowsExactly<IOException>(() => Transfer.Plan(new[] { new OnlineItem(z + "\\x", false, default) }, z, false));
            Assert.AreEqual(NoZipZip, ex.Message);
            ex = Assert.ThrowsExactly<IOException>(() => Transfer.Plan(new[] { new OnlineItem(@"onedrive:\p.txt", false, default) }, z, false));
            Assert.AreEqual(NoMix, ex.Message);
        }
        finally { Directory.Delete(dir, true); }
    }
}
