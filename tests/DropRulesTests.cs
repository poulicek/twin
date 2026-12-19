using static Twin.DropRules;

namespace Twin.Tests;

// What dropping on a panel means: DropRules (the place under the pointer, who carries the drop out, the effect, the lit row). [DoNotParallelize]: one test
// replaces the disk probe of archives to prove that nothing here asks the disk.
[TestClass, DoNotParallelize]
public class DropRulesTests
{
    private const DragDropEffects Both = DragDropEffects.Copy | DragDropEffects.Move, Copy = DragDropEffects.Copy, Move = DragDropEffects.Move, None = DragDropEffects.None;

    private static readonly PanelFacts Disk = new(@"C:\d", @"C:", false, false, false, false);
    private static readonly PanelFacts Zip = new(@"C:\d\a.zip\sub", @"C:\d\a.zip", false, true, false, false);
    private static readonly PanelFacts ZipTop = new(@"C:\d\a.zip", @"C:\d", false, true, false, true);
    private static readonly PanelFacts Cloud = new(@"onedrive:\x", @"onedrive:\", false, false, true, false);
    private static readonly PanelFacts Results = new(@"C:\d", @"C:", true, false, false, false);
    private static readonly PanelFacts ThisPc = new("", null, false, false, false, false);

    private static Dragged Files(params string[] f) => new(f, Array.Empty<(string, bool)>(), false);
    private static Dragged Online(bool known = true, params string[] p) => new(Array.Empty<string>(), p.Select(x => (x, false)).ToList(), known);
    private static readonly Dragged DiskFiles = Files(@"C:\other\1.txt", @"C:\other\2.txt");
    private static readonly Dragged SameAccount = Online(true, @"onedrive:\y\1.jpg");
    private static readonly Dragged OtherAccount = Online(true, @"onedrive:\*b@example.com\1.jpg");
    private static readonly Dragged Drive = Online(true, @"gdrive:\*me\1.jpg");

    private static DropRow Folder(string p) => new(RowKind.Folder, p);
    private static DropRow Up => new(RowKind.Up);
    private static DropRow ArchiveRow(string p) => new(RowKind.ArchiveFile, p);
    private static DropRow FileRow => new(RowKind.Other);

    // ---- the place under the pointer ----
    [TestMethod] public void A_folder_row_or_a_drive_is_the_place_and_is_lit()
    {
        Assert.AreEqual(new DropPlace(@"C:\d\f", Kind.Folder, true), PlaceAt(Disk, Folder(@"C:\d\f")));
        Assert.AreEqual(new DropPlace(@"D:\", Kind.Folder, true), PlaceAt(ThisPc, Folder(@"D:\")));
        Assert.AreEqual(new DropPlace(@"onedrive:\x\f", Kind.Online, true), PlaceAt(Cloud, Folder(@"onedrive:\x\f")));
    }

    [TestMethod] public void The_up_row_is_the_folder_above()
    {
        Assert.AreEqual(new DropPlace("C:", Kind.Folder, true), PlaceAt(Disk, Up));
        Assert.AreEqual(DropPlace.None.Dir, PlaceAt(ThisPc, Up).Dir);      // (nothing above This PC: the panel itself is no place either)
        Assert.AreEqual(new DropPlace(@"onedrive:\", Kind.Online, true), PlaceAt(Cloud, Up));
    }

    [TestMethod] public void The_up_row_in_search_results_is_no_place_and_the_rest_of_the_results_neither()
    {
        Assert.IsNull(PlaceAt(Results, Up).Dir); Assert.IsNull(PlaceAt(Results, FileRow).Dir); Assert.IsNull(PlaceAt(Results, null).Dir);
        Assert.AreEqual(new DropPlace(@"C:\d\f", Kind.Folder, true), PlaceAt(Results, Folder(@"C:\d\f")));      // (a folder among the hits is still a folder)
    }

    [TestMethod] public void A_file_row_or_the_empty_area_is_the_whole_panel_and_This_PC_is_nothing()
    {
        Assert.AreEqual(new DropPlace(@"C:\d", Kind.Folder, false), PlaceAt(Disk, FileRow)); Assert.AreEqual(new DropPlace(@"C:\d", Kind.Folder, false), PlaceAt(Disk, null));
        Assert.AreEqual(new DropPlace(@"onedrive:\x", Kind.Online, false), PlaceAt(Cloud, FileRow));
        Assert.IsNull(PlaceAt(ThisPc, FileRow).Dir); Assert.IsNull(PlaceAt(ThisPc, null).Dir);
    }

    [TestMethod] public void An_archive_file_row_of_a_folder_is_an_archive_to_add_to()
        => Assert.AreEqual(new DropPlace(@"C:\d\a.zip", Kind.ArchiveFile, true), PlaceAt(Disk, ArchiveRow(@"C:\d\a.zip")));

    [TestMethod] public void Inside_an_archive_a_folder_row_is_a_folder_of_it_and_a_file_row_the_folder_shown()
    {
        Assert.AreEqual(new DropPlace(@"C:\d\a.zip\sub\f", Kind.ArchiveFolder, true), PlaceAt(Zip, Folder(@"C:\d\a.zip\sub\f")));
        Assert.AreEqual(new DropPlace(@"C:\d\a.zip\sub", Kind.ArchiveFolder, false), PlaceAt(Zip, FileRow));
    }

    [TestMethod] public void Inside_an_archive_the_up_row_is_the_folder_above_but_at_the_top_only_the_folder_shown()
    {
        Assert.AreEqual(new DropPlace(@"C:\d\a.zip", Kind.ArchiveFolder, true), PlaceAt(Zip, Up));
        Assert.AreEqual(new DropPlace(@"C:\d\a.zip", Kind.ArchiveFolder, false), PlaceAt(ZipTop, Up));      // (the folder of the disk above is no target: the panel itself is)
    }

    [TestMethod] public void An_archive_file_inside_an_archive_or_online_is_no_place()
    {
        // the panel decides the row kind (PaneView never says ArchiveFile there), so here: a plain file row inside an archive is the panel
        Assert.AreEqual(Kind.ArchiveFolder, PlaceAt(Zip, FileRow).Kind); Assert.AreEqual(Kind.Online, PlaceAt(Cloud, FileRow).Kind);
    }

    [TestMethod] public void Finding_the_place_never_asks_the_disk_about_archives()
    {
        var was = ZipPath.Exists; int asked = 0; ZipPath.Exists = p => { asked++; return was(p); };
        try
        {
            foreach (var panel in new[] { Disk, Zip, ZipTop, Cloud, Results, ThisPc })
                foreach (var row in new DropRow?[] { null, Up, FileRow, Folder(@"C:\d\x"), ArchiveRow(@"C:\d\a.zip") })
                    foreach (var keys in new[] { DragKeys.None, new DragKeys(true, false, false, false), new DragKeys(false, false, false, true) })
                    {
                        var place = PlaceAt(panel, row);
                        foreach (var d in new[] { DiskFiles, SameAccount, Dragged.Virtual }) Decide(d, place, keys, Both, panel.InZip);
                    }
        }
        finally { ZipPath.Exists = was; }
        Assert.AreEqual(0, asked);
    }

    // ---- disk files ----
    private static Decision Over(Dragged d, PanelFacts p, DropRow? row, DragKeys? keys = null, DragDropEffects allowed = Both) => Decide(d, PlaceAt(p, row), keys ?? DragKeys.None, allowed, p.InZip);

    [TestMethod] public void Disk_files_on_a_folder_row_or_the_panel_are_the_shells()
    {
        foreach (var row in new DropRow?[] { Folder(@"C:\d\f"), null, FileRow, Up })
        {
            var r = Over(DiskFiles, Disk, row);
            Assert.AreEqual(Doer.Shell, r.Who); Assert.AreEqual(Both, r.Effect); Assert.IsTrue(r.Lit);
        }
    }

    [TestMethod] public void Disk_files_dropped_where_they_already_are_do_nothing_unless_a_key_asks_for_something_else()
    {
        var here = Files(@"C:\d\1.txt");
        Assert.AreEqual(Doer.Nobody, Over(here, Disk, null).Who);
        Assert.AreEqual(Doer.Shell, Over(here, Disk, null, new DragKeys(true, false, false, false)).Who);      // Ctrl: a copy next to them
        Assert.AreEqual(Doer.Shell, Over(here, Disk, null, new DragKeys(false, false, false, true)).Who);      // right button: the menu
        Assert.AreEqual(Doer.Shell, Over(here, Disk, null, new DragKeys(false, false, true, false)).Who);
        Assert.AreEqual(Doer.Nobody, Over(here, Disk, null, new DragKeys(false, true, false, false)).Who);      // Shift = the usual move
        Assert.AreEqual(Doer.Shell, Over(here, Disk, Up).Who);      // (the folder above is another place)
    }

    [TestMethod] public void A_folder_never_goes_on_itself()
        => Assert.AreEqual(Doer.Nobody, Over(Files(@"C:\d\f"), Disk, Folder(@"C:\d\f"), new DragKeys(true, false, false, false)).Who);

    [TestMethod] public void Disk_files_on_an_archive_file_row_are_added_to_the_archive_by_Twin_as_a_copy()
    {
        foreach (var keys in new[] { DragKeys.None, new DragKeys(true, false, false, false), new DragKeys(false, true, false, false) })
        {
            var r = Over(DiskFiles, Disk, ArchiveRow(@"C:\d\a.zip"), keys);
            Assert.AreEqual(Doer.ArchiveAdd, r.Who); Assert.AreEqual(Copy, r.Effect); Assert.IsTrue(r.Lit);
        }
        Assert.AreEqual(Doer.ArchiveAdd, Over(DiskFiles, Disk, ArchiveRow(@"C:\d\a.zip"), allowed: Move | Copy).Who);
    }

    [TestMethod] public void An_archive_dropped_on_itself_is_refused()
        => Assert.AreEqual(Doer.Nobody, Over(Files(@"C:\d\a.zip"), Disk, ArchiveRow(@"C:\d\a.zip")).Who);

    [TestMethod] public void A_source_that_allows_no_copy_cannot_add_to_an_archive()
    {
        Assert.AreEqual(Doer.Nobody, Over(DiskFiles, Disk, ArchiveRow(@"C:\d\a.zip"), allowed: Move).Who);
        Assert.AreEqual(Doer.Nobody, Over(DiskFiles, Zip, null, allowed: Move).Who);
    }

    [TestMethod] public void Disk_files_into_an_archive_panel_go_into_the_folder_row_the_folder_shown_or_the_folder_above()
    {
        foreach (var (row, dir) in new (DropRow?, string)[] { (Folder(@"C:\d\a.zip\sub\f"), @"C:\d\a.zip\sub\f"), (FileRow, @"C:\d\a.zip\sub"), (null, @"C:\d\a.zip\sub"), (Up, @"C:\d\a.zip") })
        {
            var place = PlaceAt(Zip, row); Assert.AreEqual(dir, place.Dir);
            var r = Decide(DiskFiles, place, DragKeys.None, Both, true);
            Assert.AreEqual(Doer.ArchiveAdd, r.Who); Assert.AreEqual(Copy, r.Effect);
        }
        Assert.AreEqual(Doer.ArchiveAdd, Over(DiskFiles, ZipTop, null).Who);
        var up = Over(DiskFiles, ZipTop, Up); Assert.AreEqual(Doer.ArchiveAdd, up.Who); Assert.IsFalse(PlaceAt(ZipTop, Up).OnRow);      // (above the top: only the folder shown, not lit as a row)
    }

    [TestMethod] public void Virtual_files_are_the_shells_on_a_folder_and_not_welcome_in_an_archive_or_online_as_a_transfer()
    {
        Assert.AreEqual(Doer.Shell, Over(Dragged.Virtual, Disk, Folder(@"C:\d\f")).Who);
        Assert.AreEqual(Doer.Nobody, Over(Dragged.Virtual, Disk, ArchiveRow(@"C:\d\a.zip")).Who);
        Assert.AreEqual(Doer.Nobody, Over(Dragged.Virtual, Zip, null).Who);
        Assert.AreEqual(Doer.Nobody, Over(Dragged.Virtual, Cloud, null).Who);      // (nothing known to upload)
    }

    [TestMethod] public void Search_results_and_This_PC_take_nothing()
    {
        foreach (var d in new[] { DiskFiles, SameAccount, Dragged.Virtual })
        {
            Assert.AreEqual(Doer.Nobody, Over(d, Results, null).Who); Assert.AreEqual(Doer.Nobody, Over(d, Results, FileRow).Who); Assert.AreEqual(Doer.Nobody, Over(d, ThisPc, null).Who);
        }
    }

    // ---- to or from an online service ----
    [TestMethod] public void Disk_files_on_an_online_folder_are_uploaded_by_Twin_copy_or_with_shift_a_move()
    {
        var r = Over(DiskFiles, Cloud, null); Assert.AreEqual(Doer.Transfer, r.Who); Assert.AreEqual(Copy, r.Effect); Assert.IsFalse(r.Move);
        r = Over(DiskFiles, Cloud, null, new DragKeys(false, true, false, false)); Assert.AreEqual(Doer.Transfer, r.Who); Assert.AreEqual(Move, r.Effect); Assert.IsTrue(r.Move);
        r = Over(DiskFiles, Cloud, Folder(@"onedrive:\x\f"), new DragKeys(true, false, false, false)); Assert.AreEqual(Copy, r.Effect);
        Assert.AreEqual(Doer.Transfer, Over(DiskFiles, Cloud, null, new DragKeys(false, false, false, true)).Who);      // (the right button gets no menu online)
        Assert.AreEqual(Copy, Over(DiskFiles, Cloud, null, new DragKeys(false, true, false, false), Copy).Effect);      // (a source that cannot move: a copy)
        Assert.AreEqual(Doer.Nobody, Over(DiskFiles, Cloud, null, allowed: None).Who);
    }

    [TestMethod] public void Items_of_the_same_account_move_within_it_with_ctrl_a_copy_and_not_where_they_are()
    {
        var r = Over(SameAccount, Cloud, null); Assert.AreEqual(Doer.Transfer, r.Who); Assert.AreEqual(Move, r.Effect); Assert.IsTrue(r.Move);
        r = Over(SameAccount, Cloud, null, new DragKeys(true, false, false, false)); Assert.AreEqual(Copy, r.Effect);
        r = Over(SameAccount, Cloud, null, new DragKeys(false, true, false, false)); Assert.AreEqual(Move, r.Effect);
        Assert.AreEqual(Doer.Nobody, Over(Online(true, @"onedrive:\x\1.jpg"), Cloud, null).Who);      // already there
        Assert.AreEqual(Copy, Over(Online(true, @"onedrive:\x\1.jpg"), Cloud, null, new DragKeys(true, false, false, false)).Effect);      // (a copy next to itself)
        Assert.AreEqual(Doer.Nobody, Decide(new(Array.Empty<string>(), new[] { (@"onedrive:\x\f", true) }, true), PlaceAt(Cloud, Folder(@"onedrive:\x\f")), DragKeys.None, Both, false).Who);      // a folder into itself
    }

    [TestMethod] public void Items_dropped_on_another_account_or_drive_are_copied()
    {
        Assert.AreEqual(Copy, Over(OtherAccount, Cloud, null).Effect); Assert.AreEqual(Copy, Over(Drive, Cloud, null).Effect);
        Assert.AreEqual(Move, Over(OtherAccount, Cloud, null, new DragKeys(false, true, false, false)).Effect);
        Assert.AreEqual(Copy, Over(SameAccount, Cloud, null, allowed: Copy).Effect);
    }

    [TestMethod] public void Online_items_on_a_folder_of_the_disk_are_downloaded_by_Twin_unless_the_right_button_asks_for_the_menu_or_the_mount_is_unknown()
    {
        var r = Over(SameAccount, Disk, Folder(@"C:\d\f")); Assert.AreEqual(Doer.Transfer, r.Who); Assert.AreEqual(Copy, r.Effect);
        r = Over(SameAccount, Disk, null, new DragKeys(false, true, false, false)); Assert.AreEqual(Move, r.Effect);
        Assert.AreEqual(Doer.Shell, Over(SameAccount, Disk, null, new DragKeys(false, false, false, true)).Who);
        Assert.AreEqual(Doer.Shell, Over(Online(false, @"onedrive:\?link\1.jpg"), Disk, null).Who);
        Assert.AreEqual(Doer.Nobody, Over(SameAccount, Results, null).Who);
    }

    [TestMethod] public void Online_items_on_an_archive_file_row_show_no_drop_because_an_archive_and_an_online_drive_cannot_be_combined()
    {
        foreach (var d in new[] { SameAccount, OtherAccount, Drive })
            foreach (var keys in new[] { DragKeys.None, new DragKeys(true, false, false, false), new DragKeys(false, true, false, false), new DragKeys(false, false, false, true) })
            {
                var r = Over(d, Disk, ArchiveRow(@"C:\d\a.zip"), keys);
                Assert.AreEqual(Doer.Nobody, r.Who); Assert.AreEqual(None, r.Effect); Assert.IsFalse(r.Lit);
            }
    }

    [TestMethod] public void Online_items_in_an_archive_panel_are_refused_and_archive_items_do_not_go_online()
    {
        Assert.AreEqual(Doer.Nobody, Over(SameAccount, Zip, null).Who); Assert.AreEqual(Doer.Nobody, Over(SameAccount, Zip, Folder(@"C:\d\a.zip\sub\f")).Who);
        Assert.AreEqual(Doer.Nobody, Over(Online(true, @"onedrive:\y\1.jpg"), ZipTop, Up).Who);
    }

    [TestMethod] public void Files_and_online_items_together_follow_the_online_rules()
    {
        var both = new Dragged(new[] { @"C:\o\1.txt" }, new[] { (@"onedrive:\y\1.jpg", false) }, true);
        Assert.AreEqual(Doer.Nobody, Over(both, Disk, ArchiveRow(@"C:\d\a.zip")).Who);
        Assert.AreEqual(Doer.Transfer, Over(both, Cloud, null).Who);
    }

    [TestMethod] public void Every_combination_answers_something_sensible()
    {
        var sources = new[] { DiskFiles, SameAccount, OtherAccount, Drive, Dragged.Virtual };
        var panels = new[] { (Disk, new DropRow?[] { null, Up, FileRow, Folder(@"C:\d\f"), ArchiveRow(@"C:\d\a.zip") }), (Zip, new DropRow?[] { null, Up, FileRow, Folder(@"C:\d\a.zip\sub\f") }),
            (ZipTop, new DropRow?[] { null, Up, FileRow }), (Cloud, new DropRow?[] { null, Up, FileRow, Folder(@"onedrive:\x\f") }), (Results, new DropRow?[] { null, Up, FileRow, Folder(@"C:\d\f") }), (ThisPc, new DropRow?[] { null, Up, Folder(@"D:\") })};
        foreach (var d in sources) foreach (var (p, rows) in panels) foreach (var row in rows)
            foreach (var keys in new[] { DragKeys.None, new DragKeys(true, false, false, false), new DragKeys(false, true, false, false), new DragKeys(false, false, true, false), new DragKeys(false, false, false, true) })
                foreach (var allowed in new[] { None, Copy, Move, Both })
                {
                    var r = Over(d, p, row, keys, allowed);
                    var where = $"{(d == DiskFiles ? "disk" : d == Dragged.Virtual ? "virtual" : "online")} on {p.Path} {row} {keys} {allowed}";
                    if (r.Who == Doer.Nobody) { Assert.AreEqual(None, r.Effect, where); Assert.IsFalse(r.Lit, where); }
                    else { Assert.IsTrue(r.Lit, where); if (r.Who != Doer.Shell) Assert.AreNotEqual(None, r.Effect, where); }
                    if (r.Who is Doer.Transfer or Doer.ArchiveAdd) Assert.IsTrue(Both.HasFlag(r.Effect) && (allowed & r.Effect) != 0 || r.Effect == Copy, where);
                    if (r.Who == Doer.ArchiveAdd) Assert.AreEqual(Copy, r.Effect, where);
                    if (r.Who == Doer.Shell) Assert.AreEqual(allowed, r.Effect, where);      // (the shell answers with what the source allows)
                    if (d != DiskFiles) Assert.AreNotEqual(Doer.ArchiveAdd, r.Who, where);      // (only files of the disk go into an archive)
                }
    }
}
