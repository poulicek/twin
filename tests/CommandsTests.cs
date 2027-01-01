using Microsoft.VisualStudio.TestTools.UnitTesting;
using Twin;

namespace Twin.Tests;

// Where each command can run, and what is said where it cannot. Keys, menus, the key bar and the Ctrl card all ask Commands.For.
[TestClass]
public sealed class CommandsTests
{
    private static readonly string Zip = TestFiles.Zip(Path.Combine(TestFiles.NewDir(), "a.zip"));
    [ClassCleanup] public static void CleanUp() => Directory.Delete(Path.GetDirectoryName(Zip)!, true);

    private static Entry E(string name, bool dir = false, bool drive = false) { var e = new Entry { IsDir = dir || drive, IsDrive = drive }; e.Rename(name); return e; }
    private static readonly Entry File1 = E("a.txt"), Pack = E("b.zip"), Folder = E("docs", dir: true), Drive = E(@"C:\", drive: true);
    private static Situation S(string path, bool results, params Entry[] items) => new(PaneLocation.Of(path), results, items, items.FirstOrDefault());
    private static readonly Situation Other = S(@"C:\other", false);
    // the columns of the table: folder, search results, archive, OneDrive, This PC
    private static Situation[] Places(params Entry[] items) => new[] { S(@"C:\x", false, items), S(@"C:\x", true, items), S(Zip + @"\in", false, items), S(@"onedrive:\x", false, items), S("", false, Drive) };
    private static readonly string[] Why = { "", "Not available in search results", "Not available inside an archive", "Not available in OneDrive", "Not available on This PC" };

    [TestMethod]
    public void Nothing_of_a_read_only_archive_is_changed()
    {
        var rar = Path.Combine(Path.GetDirectoryName(Zip)!, "a.rar"); File.WriteAllBytes(rar, Array.Empty<byte>());
        var inside = S(rar, false, File1) with { Other = Other };
        foreach (var c in new[] { Cmd.Delete, Cmd.Paste, Cmd.Move }) Assert.AreEqual(new Answer(Can.Never, ArchiveFormats.ReadOnlyText), Commands.For(c, inside), c.ToString());
        Assert.AreEqual(new Answer(Can.Yes), Commands.For(Cmd.Copy, inside));
        Assert.AreEqual(new Answer(Can.NotNow, ArchiveFormats.ReadOnlyText), Commands.For(Cmd.Copy, Other with { Items = new[] { File1 }, Other = inside }));
        Assert.AreEqual(DropRules.Kind.None, DropRules.PlaceAt(new(rar, @"C:\x", false, true, false, true, true), null).Kind);
    }

    // y = yes, - = never; the five places in the order above
    [TestMethod]
    [DataRow(nameof(Cmd.New), "y--y-")] [DataRow(nameof(Cmd.Paste), "y-yy-")] [DataRow(nameof(Cmd.NewFile), "y----")]
    [DataRow(nameof(Cmd.Copy), "yyyyD")] [DataRow(nameof(Cmd.ClipCopy), "yyyyD")] [DataRow(nameof(Cmd.Move), "yyyyD")] [DataRow(nameof(Cmd.Cut), "yy-yD")]
    [DataRow(nameof(Cmd.Rename), "yy-yD")] [DataRow(nameof(Cmd.Delete), "yyyyD")] [DataRow(nameof(Cmd.DeleteForever), "yyyyD")]
    [DataRow(nameof(Cmd.View), "yyyyy")] [DataRow(nameof(Cmd.OpenWith), "yy--y")] [DataRow(nameof(Cmd.Share), "yy--D")] [DataRow(nameof(Cmd.Edit), "yy--D")]
    [DataRow(nameof(Cmd.Compress), "y---D")] [DataRow(nameof(Cmd.Properties), "yy--y")] [DataRow(nameof(Cmd.CopyPath), "yyyyD")] [DataRow(nameof(Cmd.CopyName), "yyyyD")]
    [DataRow(nameof(Cmd.DirSizes), "yy---")] [DataRow(nameof(Cmd.DirSizesAll), "yy---")] [DataRow(nameof(Cmd.Search), "yyyyy")] [DataRow(nameof(Cmd.Terminal), "yy---")] [DataRow(nameof(Cmd.Compare), "yyy--")]
    [DataRow(nameof(Cmd.Reveal), "yyy-y")] [DataRow(nameof(Cmd.OpenInExplorer), "yyy--")] [DataRow(nameof(Cmd.LocateLeft), "yyy-y")] [DataRow(nameof(Cmd.LocateRight), "yyy-y")] [DataRow(nameof(Cmd.DriveInfo), "yyy--")]
    [DataRow(nameof(Cmd.Refresh), "yyyyy")] [DataRow(nameof(Cmd.Filter), "yyyyy")] [DataRow(nameof(Cmd.Hidden), "yyyyy")] [DataRow(nameof(Cmd.SwapPanels), "yyyyy")] [DataRow(nameof(Cmd.OpenInOther), "yyyyy")] [DataRow(nameof(Cmd.ChangeDir), "yyyyy")] [DataRow(nameof(Cmd.Places), "yyyyy")] [DataRow(nameof(Cmd.ToggleFavorite), "yyyyy")]
    [DataRow(nameof(Cmd.NewPad), "yyyyy")] [DataRow(nameof(Cmd.PopOut), "yy-yD")]
    public void Where_a_command_runs(string command, string want)
    {
        var c = Enum.Parse<Cmd>(command); var places = Places(File1);
        for (int i = 0; i < places.Length; i++)
        {
            var a = Commands.For(c, places[i] with { Other = Other });
            Assert.AreEqual(want[i] == 'y' ? new Answer(Can.Yes) : new Answer(Can.Never, want[i] == 'D' ? "Not available for a drive" : Why[i]), a, $"{c} in place {i}");
            Assert.AreEqual(a.Can == Can.Never, Commands.For(c, places[i] with { Other = Other, Items = Array.Empty<Entry>(), Cursor = null }).Can == Can.Never, $"{c} in place {i}: never does not depend on the item (the key bar asks without one)");
        }
    }

    [TestMethod]
    public void A_shown_text_is_edited_and_a_copied_path_is_gone_to_where_the_command_is_otherwise_refused()
    {
        var online = S(@"onedrive:\x", false, File1);
        Assert.AreEqual(Can.Never, Commands.For(Cmd.Edit, online).Can); Assert.IsTrue(Commands.For(Cmd.Edit, online with { TextShown = true }).Ok);
        Assert.AreEqual(new Answer(Can.NotNow, "Select a text file first"), Commands.For(Cmd.PopOut, S(@"C:\x", false, E("a.png"))));
        Assert.IsTrue(Commands.For(Cmd.PopOut, S(@"C:\x", false) with { TextShown = true }).Ok, "a new text without a file");
        var results = S(@"C:\x", true) with { Clipboard = false };
        Assert.AreEqual(Can.Never, Commands.For(Cmd.Paste, results).Can); Assert.IsTrue(Commands.For(Cmd.Paste, results with { PathCopied = true }).Ok);
        Assert.AreEqual("Ctrl+3", Commands.JumpKey(Jump.HotGo, 3)); Assert.AreEqual("Ctrl+Shift+9", Commands.JumpKey(Jump.Favorite, 9));
    }

    [TestMethod]
    public void Extra_copies_are_marked_only_among_duplicates()
    {
        foreach (var p in Places(File1)) Assert.AreEqual(new Answer(Can.Never, Duplicates.OnlyThere), Commands.For(Cmd.MarkCopies, p));
        Assert.IsTrue(Commands.For(Cmd.MarkCopies, S(@"C:\x", true) with { Duplicates = true }).Ok); Assert.AreEqual(Cmd.MarkCopies, Commands.Find(Keys.Control | Keys.Shift | Keys.D));
    }

    [TestMethod]
    public void Extract_needs_an_archive()
    {
        string In(Situation s) => Commands.For(Cmd.Extract, s) is var a && a.Ok ? "yes" : a.Can + ": " + a.Why;
        CollectionAssert.AreEqual(new[] { "yes", "yes", "yes", "Never: Not available in OneDrive", "Never: Not available on This PC" }, Places(Pack).Select(In).ToArray());
        Assert.AreEqual("NotNow: Select an archive first", In(S(@"C:\x", false, File1))); Assert.AreEqual("yes", In(S(Zip, false)));      // (inside one: that archive)
        Assert.AreEqual("yes", In(S("", true, Pack)));      // found on all drives
    }

    [TestMethod]
    public void Results_found_on_all_drives_are_items_like_others_but_have_no_folder()
    {
        var s = S("", true, File1) with { Other = Other };
        foreach (var c in new[] { Cmd.Rename, Cmd.Copy, Cmd.Move, Cmd.Cut, Cmd.Delete, Cmd.Share, Cmd.Edit, Cmd.OpenWith, Cmd.DirSizes, Cmd.Properties }) Assert.IsTrue(Commands.For(c, s).Ok, c.ToString());
        foreach (var c in new[] { Cmd.Terminal, Cmd.DriveInfo, Cmd.OpenInExplorer, Cmd.Compare }) Assert.AreEqual(new Answer(Can.Never, "Not available on This PC"), Commands.For(c, s), c.ToString());
        foreach (var c in new[] { Cmd.New, Cmd.NewFile, Cmd.Paste, Cmd.Compress }) Assert.AreEqual(new Answer(Can.Never, "Not available in search results"), Commands.For(c, s), c.ToString());
        var online = S(@"onedrive:\x", true, File1);      // results on OneDrive: both rules
        Assert.AreEqual("Not available in OneDrive", Commands.For(Cmd.Share, online).Why); Assert.AreEqual("Not available in search results", Commands.For(Cmd.New, online).Why); Assert.IsTrue(Commands.For(Cmd.Rename, online).Ok);
    }

    [TestMethod]
    public void On_the_row_that_goes_up_there_is_no_item()
    {
        var s = S(@"C:\x", false) with { Other = Other };
        foreach (var c in new[] { Cmd.Rename, Cmd.OpenWith, Cmd.Share, Cmd.Copy, Cmd.Move, Cmd.Delete, Cmd.DeleteForever, Cmd.Edit, Cmd.Cut, Cmd.ClipCopy, Cmd.Compress, Cmd.CopyPath, Cmd.LocateLeft })
            Assert.AreEqual(new Answer(Can.NotNow, "Select an item first"), Commands.For(c, s), c.ToString());
        Assert.IsTrue(Commands.For(Cmd.Properties, s).Ok);      // those of the folder
        Assert.IsTrue(Commands.For(Cmd.Delete, s with { Items = new[] { File1 } }).Ok);      // marked items, the cursor on ".."
        Assert.AreEqual(new Answer(Can.NotNow, "Select an item first"), Commands.For(Cmd.Rename, s with { Items = new[] { File1 } }));
        Assert.AreEqual(new Answer(Can.NotNow, "Select a file first"), Commands.For(Cmd.Edit, S(@"C:\x", false, Folder)));
        Assert.AreEqual(new Answer(Can.NotNow, "Nothing to paste"), Commands.For(Cmd.Paste, s with { Clipboard = false })); Assert.AreEqual(Can.Never, Commands.For(Cmd.Paste, S(@"C:\x", true) with { Clipboard = false }).Can);
    }

    [TestMethod]
    public void On_the_row_that_goes_up_F5_and_F6_ask_for_the_files()
    {
        var s = S(@"C:\x", false) with { Other = Other, Up = true };
        foreach (var c in new[] { Cmd.Copy, Cmd.Move })
        {
            Assert.IsTrue(Commands.For(c, s).Ok); Assert.AreEqual(Can.NotNow, Commands.For(c, s with { Other = S("", false) }).Can);
            Assert.AreEqual(Can.NotNow, Commands.For(c, s with { Results = true }).Can);
        }
        Assert.AreEqual(new Answer(Can.NotNow, "Select an item first"), Commands.For(Cmd.Copy, s with { Other = null }));
        Assert.AreEqual(new Answer(Can.NotNow, "Select an item first"), Commands.For(Cmd.Delete, s));
    }

    [TestMethod]
    public void The_other_panel_counts()
    {
        var s = S(@"C:\x", false, File1);
        foreach (var c in new[] { Cmd.Copy, Cmd.Move })
        {
            Assert.AreEqual(new Answer(Can.NotNow, "The other panel shows search results"), Commands.For(c, s with { Other = S(@"C:\y", true) }));
            Assert.AreEqual(new Answer(Can.NotNow, "Open a folder in the other panel first"), Commands.For(c, s with { Other = S("", false) }));
            foreach (var to in new[] { Zip, @"onedrive:\y" }) Assert.IsTrue(Commands.For(c, s with { Other = S(to, false) }).Ok);
        }
        Assert.AreEqual(new Answer(Can.Never, "Not available in OneDrive (the other panel)"), Commands.For(Cmd.Compare, s with { Other = S(@"onedrive:\y", false) }));
        Assert.AreEqual(new Answer(Can.Never, "Not available on This PC (the other panel)"), Commands.For(Cmd.Compare, s with { Other = S("", false) }));
        // one panel: F5 makes a copy next to the original, what needs the other panel says so
        Assert.IsTrue(Commands.For(Cmd.Copy, s).Ok); Assert.IsTrue(Commands.For(Cmd.Copy, S(@"onedrive:\x", false, File1)).Ok); Assert.AreEqual(new Answer(Can.Never, "Not available inside an archive with one panel"), Commands.For(Cmd.Copy, S(Zip, false, File1)));
        foreach (var c in new[] { Cmd.Move, Cmd.Compare, Cmd.SwapPanels, Cmd.OpenInOther, Cmd.LocateLeft, Cmd.LocateRight }) Assert.AreEqual(new Answer(Can.Never, "Only with two panels"), Commands.For(c, s), c.ToString());
    }

    [TestMethod]
    public void Every_command_has_its_keys_and_an_answer_everywhere()
    {
        foreach (var c in Enum.GetValues<Cmd>())
        {
            Assert.AreEqual(c != Cmd.OpenWith, Commands.Key(c).Length > 0, c.ToString());      // (Open with: menus only)
            foreach (var p in Places(File1)) Assert.AreEqual(Commands.For(c, p).Ok, Commands.For(c, p).Why.Length == 0, c.ToString());
        }
        Assert.AreEqual("Ctrl+/", Commands.Key(Cmd.Terminal)); Assert.AreEqual(Cmd.Properties, Commands.Find(Keys.Alt | Keys.Enter));
    }

    // 1920 x 1080 at 150 %: the room is smaller than the table, and nothing of it may be cut.
    [TestMethod] public void An_import_can_be_asked_for_anywhere() { Assert.AreEqual(Cmd.Import, Commands.Find(Keys.Control | Keys.Shift | Keys.I)); foreach (var at in new[] { "", @"C:\a", @"onedrive:\x", FavoritesFolder.Root }) Assert.IsTrue(Commands.For(Cmd.Import, new(PaneLocation.Of(at), true, [], null)).Ok, at); }

    [TestMethod] public void F1_is_scaled_to_fit_the_screen()
    {
        var room = new Size(1860, 940);
        float s = HelpDialog.Fit(1.5f, new Size(2140, 1180), room);
        Assert.IsTrue(s < 1.5f && 2140 * s / 1.5f <= room.Width && 1180 * s / 1.5f <= room.Height, s.ToString());
    }

    // Each column of F1 is as wide as its longest row: one long sentence pushes the last column off the screen.
    [TestMethod] public void Every_line_of_F1_is_short()
    {
        foreach (var (keys, what) in HelpDialog.Columns.SelectMany(c => c).SelectMany(s => s.Rows)) Assert.IsLessThanOrEqualTo(50, what.Length, keys + " " + what);
    }
}
