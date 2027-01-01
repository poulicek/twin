using Microsoft.VisualStudio.TestTools.UnitTesting;
using Twin;

namespace Twin.Tests;

// Which rows the right-click menu has in each kind of place, in which order, with which labels, and which are greyed. The expectations were taken from the
// hand-written branches of MainForm.ShowQuick before QuickMenu replaced them, so they pin what the user has always seen. No window needed.
[TestClass]
public sealed partial class QuickMenuTests
{
    private static readonly string Zip = TestFiles.Zip(Path.Combine(TestFiles.NewDir(), "a.zip"));
    [ClassCleanup] public static void CleanUp() => Directory.Delete(Path.GetDirectoryName(Zip)!, true);

    private static Entry E(string name, bool dir = false, bool drive = false) { var e = new Entry { IsDir = dir || drive, IsDrive = drive }; e.Rename(name); return e; }
    private static readonly Entry File1 = E("a.txt"), File2 = E("b.txt"), Pack = E("b.zip"), Pack2 = E("c.zip"), Folder = E("docs", dir: true), DriveC = E(@"C:\", drive: true);
    private static Situation S(string path, bool results = false, bool clip = true, Situation? other = null, params Entry[] items) => new(PaneLocation.Of(path), results, items, items.FirstOrDefault(), other, clip);
    private static readonly Situation Other = S(@"C:\other");
    private static readonly string Win = @"C:\x", Cloud = @"onedrive:\x", Gdrive = @"gdrive:\x";
    [TestMethod]
    public void AMenuIsForTheMarkedItemsOnlyWhenTheyHoldTheCursor()
    {
        List<Entry> marked = new() { File1, File2 };
        CollectionAssert.AreEqual(marked, QuickMenu.Aim(File2, true, () => marked));
        CollectionAssert.AreEqual(new[] { Folder }, QuickMenu.Aim(Folder, true, () => marked));
        Assert.AreEqual(0, QuickMenu.Aim(File1, false, () => marked).Count);
        Assert.AreEqual(0, QuickMenu.Aim(new Entry { IsUp = true }, true, () => marked).Count);
        Assert.AreEqual(0, QuickMenu.Aim(null, true, () => marked).Count);
    }

    private static string In(string zip) => zip + @"\in";

    // "Open | Cut - | ¦ | ...": rows in order, "-" after a greyed one, "¦" a separator (several in a row, or at an end, draw as none)
    private static string Show(List<QuickRow> rows)
    {
        var l = new List<string>();
        foreach (var r in rows)
        {
            if (r.Act == QuickAct.Separator) { if (l.Count > 0 && l[^1] != "¦") l.Add("¦"); continue; }
            l.Add(r.Text.Split('\t')[0] + (r.Enabled ? "" : " -"));
        }
        if (l.Count > 0 && l[^1] == "¦") l.RemoveAt(l.Count - 1);
        return string.Join(" | ", l);
    }
    private static string Menu(Situation at, bool inCloud = false, string? signOut = null, params GitEntry[] git) => Show(QuickMenu.For(new QuickContext(at, false, inCloud, signOut, git)));
    private static Situation With(string path, Situation? other, params Entry[] items) => S(path, false, true, other, items);

    private static readonly GitEntry Pull = new(GitVerb.Pull, "Git pull (main)", true, new("d", new[] { "." }, "r")), Push = new(GitVerb.Push, "Git push…", false, new("d", new[] { "." }, "r"));

    [TestMethod]
    public void Duplicates_have_a_row_that_marks_the_extra_copies()
    {
        var at = S(Win, results: true, other: Other) with { Duplicates = true };
        StringAssert.Contains(Menu(at), "Mark extra copies"); StringAssert.Contains(Menu(at with { Items = new[] { File1 }, Cursor = File1 }), "Delete | Mark extra copies");
        Assert.IsFalse(Menu(at with { Duplicates = false }).Contains("extra"));
    }

    // ---- a folder ----

    [TestMethod]
    public void One_item_with_something_to_show_has_its_preview_after_Open()
    {
        foreach (var path in new[] { Win, Cloud, In(Zip) })
            StringAssert.StartsWith(Show(QuickMenu.For(new QuickContext(With(path, Other, File1), false, false, null, [], Preview: "Preview"))), "Open | Preview | ", path);
        Assert.IsFalse(Show(QuickMenu.For(new QuickContext(With(Win, Other, File1, File2), false, false, null, [], Preview: "Preview"))).Contains("Preview"), "several");
    }

    [TestMethod]
    public void A_file_in_a_folder()
    {
        Assert.AreEqual("Open | Open with… | Show in File Explorer | ¦ | Cut | Copy | Paste | Copy as path | Share | ¦ | Compress to ZIP | ¦ | Rename | Delete | ¦ | Properties | ¦ | Show more options",
            Menu(With(Win, Other, File1)));
        Assert.AreEqual(Menu(With(Win, Other, File1)), Menu(With(Win, null, File1)));      // (one panel: the same, nothing here needs the other)
    }

    [TestMethod]
    public void A_folder_in_a_folder_has_no_Open_row()
    {
        Assert.AreEqual("Open in File Explorer | Open in Terminal | ¦ | Cut | Copy | Paste | Copy as path | Share | ¦ | Compress to ZIP | ¦ | Rename | Delete | ¦ | Properties | ¦ | Show more options",
            Menu(With(Win, Other, Folder)));
    }

    [TestMethod]
    public void A_zip_file_is_extracted_not_compressed()
    {
        Assert.AreEqual("Open | Open with… | Show in File Explorer | ¦ | Cut | Copy | Paste | Copy as path | Share | ¦ | Extract here | Extract to folder | ¦ | Rename | Delete | ¦ | Properties | ¦ | Show more options",
            Menu(With(Win, Other, Pack)));
        StringAssert.Contains(Menu(With(Win, Other, Pack, Pack2)), "Extract here | Extract to folder");
        StringAssert.Contains(Menu(With(Win, Other, Pack, File1)), "Compress to ZIP");      // not all of them are archives
    }

    [TestMethod]
    public void Several_items_have_no_single_item_rows()
    {
        Assert.AreEqual("Open - | ¦ | Cut | Copy | Paste | Copy as path | Share | ¦ | Compress to ZIP | ¦ | Rename | Delete | ¦ | Properties - | ¦ | Show more options",
            Menu(With(Win, Other, File1, Folder)));
    }

    [TestMethod]
    public void The_folder_itself_when_no_item_is_meant()
    {
        Assert.AreEqual("New | Paste | Refresh | Open in Terminal | ¦ | Properties | ¦ | Show more options", Menu(With(Win, Other)));
        Assert.AreEqual("New | Paste - | Refresh | Open in Terminal | ¦ | Properties | ¦ | Show more options", Menu(S(Win, clip: false, other: Other)));      // nothing on the clipboard
        Assert.AreEqual("Refresh | Open in Terminal | ¦ | Properties | ¦ | Show more options", Menu(S(Win, results: true, other: Other)));      // nothing is made or pasted in search results
    }

    [TestMethod]
    public void Up_is_the_folder_shown_with_the_rows_of_a_folder_but_what_moves_or_removes_it()
    {
        string Up(string path, bool clip = true, bool cloud = false, params GitEntry[] git)
        {
            var itself = PaneLocation.Of(path).Itself();
            return Show(QuickMenu.For(new QuickContext(S(path, clip: clip, other: Other, items: itself == null ? [] : [itself]), false, cloud, null, git, Up: true)));
        }
        Assert.AreEqual("Open in File Explorer | Open in Terminal | ¦ | Copy | Paste | Copy as path | Share | ¦ | Compress to ZIP | ¦ | New | Refresh | ¦ | Properties | ¦ | Show more options", Up(Win));
        StringAssert.Contains(Up(Win, false, true, Pull), "Copy | Paste - | Copy as path | Share | ¦ | Compress to ZIP | ¦ | Git pull (main) | ¦ | Always keep on this device | Free up space | ¦ | New");
        Assert.AreEqual("Open in File Explorer | Open in Terminal | ¦ | Paste | ¦ | New | Refresh | ¦ | Properties | ¦ | Show more options", Up(@"C:\"), "a drive is not copied or packed");
    }

    [TestMethod]
    public void A_folder_of_the_disk_is_an_item_itself_by_its_own_path()
    {
        var at = PaneLocation.Of(@"C:\x\a.b"); var e = at.Itself()!;
        Assert.AreEqual(@"C:\x\a.b", at.PathOf(e)); Assert.AreEqual("a.b", e.Name); Assert.IsTrue(e.IsDir);
        foreach (var path in new[] { "", @"C:\", @"\\server\share", Cloud, In(Zip) }) Assert.IsNull(PaneLocation.Of(path).Itself(), path);
    }

    [TestMethod]
    public void This_PC_has_no_folder_rows()
    {
        Assert.AreEqual("Refresh | ¦ | Show more options", Menu(S("", other: Other)));      // no Properties of "" either
    }

    [TestMethod]
    public void Search_results_hold_files_like_a_folder_but_make_nothing()
    {
        Assert.AreEqual("Open | Open with… | Show in File Explorer | ¦ | Cut | Copy | Copy as path | Share | ¦ | Rename | Delete | ¦ | Properties | ¦ | Show more options",
            Menu(S(Win, results: true, other: Other, items: File1)));
    }

    [TestMethod]
    public void A_drive_has_its_own_short_menu_with_Eject_where_it_can_be()
    {
        var rows = QuickMenu.For(new QuickContext(With("", Other, DriveC), true, false, null, Array.Empty<GitEntry>()));
        Assert.AreEqual("Open | Open in File Explorer | Open in Terminal | ¦ | Properties | ¦ | Show more options", Show(rows));
        Assert.AreEqual("Open | Open in File Explorer | Open in Terminal | ¦ | Import photos and videos… | Eject | Properties | ¦ | Show more options", Show(QuickMenu.For(new QuickContext(With("", Other, DriveC), true, false, null, Array.Empty<GitEntry>(), true))));
        Assert.AreEqual("Search here | ¦ | Open | Open in File Explorer | Open in Terminal | ¦ | Properties | ¦ | Show more options", Show(QuickMenu.For(new QuickContext(With("", Other, DriveC), true, false, null, Array.Empty<GitEntry>(), Search: true))));
        CollectionAssert.AreEqual(new[] { QuickAct.DriveOpen, QuickAct.DriveExplorer, QuickAct.DriveTerminal, QuickAct.Separator, QuickAct.DriveProperties, QuickAct.Separator, QuickAct.MoreOptions }, rows.Select(r => r.Act).ToArray());
    }

    [TestMethod]
    public void Git_rows_sit_after_Compress_and_after_Terminal_with_their_entries_attached()
    {
        var git = new[] { Pull, Push };
        Assert.AreEqual("Open | Open with… | Show in File Explorer | ¦ | Cut | Copy | Paste | Copy as path | Share | ¦ | Compress to ZIP | ¦ | Git pull (main) | Git push… - | ¦ | Rename | Delete | ¦ | Properties | ¦ | Show more options",
            Menu(With(Win, Other, File1), false, null, git));
        Assert.AreEqual("New | Paste | Refresh | Open in Terminal | ¦ | Git pull (main) | Git push… - | ¦ | Properties | ¦ | Show more options", Menu(With(Win, Other), false, null, git));
        var rows = QuickMenu.For(new QuickContext(With(Win, Other), false, false, null, git));
        Assert.AreSame(Pull, rows.First(r => r.Act == QuickAct.Git).Git);
    }

    [TestMethod]
    public void A_synced_OneDrive_folder_adds_pin_and_free_up_after_Git()
    {
        Assert.AreEqual("Open | Open with… | Show in File Explorer | ¦ | Cut | Copy | Paste | Copy as path | Share | ¦ | Compress to ZIP | ¦ | Git pull (main) | ¦ | Always keep on this device | Free up space | ¦ | Rename | Delete | ¦ | Properties | ¦ | Show more options",
            Menu(With(Win, Other, File1), true, null, Pull));
        StringAssert.Contains(Menu(With(Win, Other, File1), true), "Compress to ZIP | ¦ | Always keep on this device | Free up space | ¦ | Rename");
        Assert.IsFalse(Menu(With(Win, Other), true).Contains("Free up"));      // only for items
    }

    // ---- an archive ----

    [TestMethod]
    public void Items_in_an_archive()
    {
        Assert.AreEqual("Open | Copy | Extract to the other panel | Delete from archive | ¦ | Paste | Extract all to a folder | Refresh", Menu(With(In(Zip), Other, File1)));
        Assert.AreEqual("Open | Copy | Delete from archive | ¦ | Paste | Extract all to a folder | Refresh", Menu(With(In(Zip), null, File1)));      // one panel: no other to extract to
        Assert.AreEqual("Open - | Copy | Extract to the other panel | Delete from archive | ¦ | Paste | Extract all to a folder | Refresh", Menu(With(In(Zip), Other, File1, Folder)));
        Assert.AreEqual("Open | Copy | Extract to the other panel - | Delete from archive | ¦ | Paste | Extract all to a folder | Refresh", Menu(With(In(Zip), S("", other: null), File1)));      // the other panel is This PC
    }

    [TestMethod]
    public void The_archive_itself()
    {
        Assert.AreEqual("Paste | Extract all to a folder | Refresh", Menu(With(In(Zip), Other)));
        Assert.AreEqual("Paste - | Extract all to a folder | Refresh", Menu(S(In(Zip), clip: false, other: Other)));
    }

    // ---- OneDrive and Google Drive ----

    [TestMethod]
    [DataRow(@"onedrive:\x")] [DataRow(@"gdrive:\x")]
    public void Items_in_an_online_folder(string path)
    {
        Assert.AreEqual("Open | Open in browser | Cut | Copy | Rename | Delete | ¦ | Copy to the other panel | Move to the other panel | ¦ | Paste | Open this folder in browser | New | Refresh", Menu(With(path, Other, File1)));
        Assert.AreEqual("Open | Open in browser | Cut | Copy | Rename | Delete | ¦ | Paste | Open this folder in browser | New | Refresh", Menu(With(path, null, File1)));      // one panel: no copy / move to the other
        Assert.AreEqual("Open - | Open in browser - | Cut | Copy | Rename | Delete | ¦ | Copy to the other panel | Move to the other panel | ¦ | Paste | Open this folder in browser | New | Refresh", Menu(With(path, Other, File1, Folder)));
        Assert.AreEqual("Open | Open in browser | Cut | Copy | Rename | Delete | ¦ | Copy to the other panel - | Move to the other panel - | ¦ | Paste | Open this folder in browser | New | Refresh", Menu(With(path, S(""), File1)));
    }

    [TestMethod]
    public void An_online_folder_itself_and_signing_out()
    {
        Assert.AreEqual("Paste | Open this folder in browser | New | Refresh", Menu(With(Cloud, Other)));
        Assert.AreEqual("Paste | Open this folder in browser | New | Refresh | ¦ | Sign out of me@example.com…", Menu(With(Cloud, Other), false, "me@example.com"));
        Assert.AreEqual("Open | Open in browser | Cut | Copy | Rename | Delete | ¦ | Copy to the other panel | Move to the other panel | ¦ | Paste | Open this folder in browser | New | Refresh | ¦ | Sign out of x…", Menu(With(Cloud, Other, File1), false, "x"));
        Assert.AreEqual("Paste - | Open this folder in browser | New | Refresh", Menu(S(Gdrive, clip: false, other: Other)));
        Assert.AreEqual("Open this folder in browser | Refresh", Menu(S(Cloud, results: true, other: Other)));      // New and Paste never in results
    }

    // ---- the actions and the shortcut texts ----

    [TestMethod]
    public void Each_row_has_its_action_and_the_shortcut_of_its_command()
    {
        var rows = QuickMenu.For(new QuickContext(With(Win, Other, File1), false, false, null, Array.Empty<GitEntry>()));
        string Text(QuickAct a) => rows.Single(r => r.Act == a).Text;
        Assert.AreEqual(Commands.Menu("Cut", Cmd.Cut), Text(QuickAct.Cut)); Assert.AreEqual(Commands.Menu("Copy", Cmd.ClipCopy), Text(QuickAct.Copy));
        Assert.AreEqual(Commands.Menu("Paste", Cmd.Paste), Text(QuickAct.Paste)); Assert.AreEqual(Commands.Menu("Rename", Cmd.Rename), Text(QuickAct.Rename));
        Assert.AreEqual(Commands.Menu("Delete", Cmd.Delete), Text(QuickAct.Delete)); Assert.AreEqual(Commands.Menu("Open with…", Cmd.OpenWith), Text(QuickAct.OpenWith));
        Assert.AreEqual(Commands.Menu("Properties", Cmd.Properties), Text(QuickAct.Properties)); Assert.AreEqual(Commands.Menu("Compress to ZIP", Cmd.Compress), Text(QuickAct.Compress));
        Assert.AreEqual("Open\tEnter", Text(QuickAct.Open)); Assert.AreEqual("Show more options\tShift+F10", Text(QuickAct.MoreOptions));
        var online = QuickMenu.For(new QuickContext(With(Cloud, Other, File1), false, false, null, Array.Empty<GitEntry>()));
        Assert.AreEqual(Commands.Menu("Copy to the other panel", Cmd.Copy), online.Single(r => r.Act == QuickAct.CopyToOther).Text);
        Assert.AreEqual("Open in browser", online.Single(r => r.Act == QuickAct.OpenInBrowser).Text);      // no key
    }
}
