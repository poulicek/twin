namespace Twin.Tests;

// The favorites as a folder: what it lists, what its commands allow and what may be copied or dropped into it.
[TestClass]
public class FavoritesFolderTests
{
    private static Entry Dir(string name) => new() { IsDir = true, Name = name, Stem = name };
    private static Entry FileItem(string name) { var e = new Entry(); e.Rename(name); return e; }
    private static Situation S(string path, params Entry[] items) => new(PaneLocation.Of(path), false, items, items.FirstOrDefault());

    [TestMethod] public void Every_favorite_is_a_folder_row_pointing_to_its_path()
    {
        var l = FavoritesFolder.Entries(new SavedPlaces.Favorite[] { new(1, @"C:\a\docs", "docs", true), new(2, @"D:\docs", "docs", false) });
        CollectionAssert.AreEqual(new[] { "docs", "docs (2)" }, l.Select(e => e.Name).ToArray());
        CollectionAssert.AreEqual(new[] { @"C:\a\docs", @"D:\docs" }, l.Select(e => e.Target).ToArray());
        Assert.IsTrue(l.All(e => e.IsDir)); Assert.IsFalse(l[0].Hidden); Assert.IsTrue(l[1].Hidden); Assert.AreEqual(2, l[1].Number);
    }

    [TestMethod] public void It_is_a_place_of_its_own_with_nothing_above()
    {
        var at = PaneLocation.Of(FavoritesFolder.Root);
        Assert.AreEqual(LocationKind.Favorites, at.Kind); Assert.IsNull(at.Parent); Assert.IsNull(at.Root); Assert.IsFalse(at.CanWatch);
        Assert.AreEqual("Favorites", PaneLocation.TitleOf(FavoritesFolder.Root)); Assert.AreEqual("Favorites", at.Crumbs().Single().Label);
        Assert.IsTrue(FavoritesFolder.Typed("favorites")); Assert.IsFalse(FavoritesFolder.Is(@"C:\favorites"));
        Assert.IsFalse(at.CanSearch); Assert.IsTrue(PaneLocation.Of(@"C:\favorites").CanSearch);

        // a folder or file of that name where one stands is gone to; the list still has its full name
        var dir = TestFiles.NewDir(); Directory.CreateDirectory(Path.Combine(dir, "Favorites"));
        Assert.AreEqual(Path.Combine(dir, "Favorites"), Places.Resolve("favorites", dir)!.Value.Dir, ignoreCase: true);
        Assert.AreEqual(FavoritesFolder.Root, Places.Resolve("favorites:", dir)!.Value.Dir);
        Assert.AreEqual(FavoritesFolder.Root, Places.Resolve("favorites", Path.Combine(dir, "Favorites"))!.Value.Dir);
        Directory.Delete(dir, true);
    }

    [TestMethod] public void The_list_is_edited_but_the_folders_are_not_worked_on()
    {
        var s = S(FavoritesFolder.Root, Dir("docs"));
        foreach (var c in new[] { Cmd.Rename, Cmd.Delete, Cmd.DeleteForever, Cmd.Paste, Cmd.CopyPath, Cmd.Refresh }) Assert.IsTrue(Commands.For(c, s).Ok, c.ToString());
        foreach (var c in new[] { Cmd.Copy, Cmd.Move, Cmd.Cut, Cmd.ClipCopy, Cmd.New, Cmd.NewFile, Cmd.Edit, Cmd.Share, Cmd.Compress, Cmd.Search, Cmd.Properties, Cmd.ToggleFavorite })
            Assert.AreEqual(Can.Never, Commands.For(c, s).Can, c.ToString());
    }

    [TestMethod] public void A_file_favorite_is_a_file_row_with_the_type_of_its_target()
    {
        var e = FavoritesFolder.Entries(new SavedPlaces.Favorite[] { new(1, @"C:\a\note.txt", "note.txt", true, true), new(2, @"C:\a\b.zip", "Backup", true, true) });
        Assert.IsFalse(e[0].IsDir); Assert.AreEqual("txt", e[0].Ext); Assert.AreEqual("note", e[0].Stem);
        Assert.AreEqual(-1, e[0].Size, "its size is not known, so none is shown");
        Assert.AreEqual("zip", e[1].Ext); Assert.AreEqual("Backup", e[1].Stem);
    }

    [TestMethod] public void Ctrl_D_takes_the_marked_items_else_the_cursor_and_on_the_way_up_the_folder()
    {
        var a = FileItem("a.txt"); var b = Dir("b"); var up = new Entry { IsUp = true, IsDir = true, Name = ".." };
        CollectionAssert.AreEqual(new[] { a, b }, FavoritesFolder.Aim(up, new() { a, b }));
        CollectionAssert.AreEqual(new[] { a }, FavoritesFolder.Aim(a, new()));
        Assert.IsEmpty(FavoritesFolder.Aim(up, new())); Assert.IsEmpty(FavoritesFolder.Aim(null, new()));
    }

    [TestMethod] public void Anything_is_copied_into_it_and_nothing_is_moved_there()
    {
        var other = S(FavoritesFolder.Root);
        Assert.IsTrue(Commands.For(Cmd.Copy, S(@"C:\x", Dir("a"), FileItem("b.txt")) with { Other = other }).Ok);
        Assert.AreEqual(Can.Never, Commands.For(Cmd.Move, S(@"C:\x", Dir("a")) with { Other = other }).Can);
    }

    [TestMethod] public void A_drop_on_its_empty_part_adds_and_on_a_row_goes_into_that_folder()
    {
        var panel = new DropRules.PanelFacts(FavoritesFolder.Root, null, false, false, false, false);
        var files = new DropRules.Dragged(new[] { @"C:\x\a" }, Array.Empty<(string, bool)>(), false);
        var whole = DropRules.PlaceAt(panel, null);
        var d = DropRules.Decide(files, whole, DropRules.DragKeys.None, DragDropEffects.All, false);
        Assert.IsTrue(DropRules.IsOwn(files, whole, DropRules.DragKeys.None, false)); Assert.AreEqual(DragDropEffects.Copy, d.Effect); Assert.AreEqual(DropRules.Doer.Transfer, d.Who);
        var row = DropRules.PlaceAt(panel, new(DropRules.RowKind.Folder, @"C:\docs"));
        Assert.AreEqual(@"C:\docs", row.Dir); Assert.AreEqual(DropRules.Kind.Folder, row.Kind);

        // a row's folder may be in an archive (7z, RAR: nothing goes in)
        Assert.AreEqual(DropRules.Kind.ArchiveFolder, DropRules.PlaceAt(panel, new(DropRules.RowKind.Folder, @"C:\a.zip\in", Archived: true)).Kind);
        Assert.IsNull(DropRules.PlaceAt(panel, new(DropRules.RowKind.Folder, @"C:\a.7z", Archived: true, ReadOnly: true)).Dir);
    }
}
