namespace Twin.Tests;

// The editing session without a window: keys and text in, what the panel shows and what Enter comes to out.
[TestClass]
public class EditSessionNewItemTests
{
    private static readonly NewChoice Folder = new() { Label = "Folder", IsFolder = true }, Txt = new() { Label = "Text", Ext = "txt" }, Md = new() { Label = "Markdown", Ext = "md" }, Zip = new() { Label = "ZIP", Ext = "zip", Pack = _ => { } };
    private static readonly DateTime Day = new(2026, 3, 5, 10, 0, 0);

    private static EditSession Start(string[]? listed = null, string[]? onDisk = null, string[]? folderPats = null, string[]? filePats = null, bool online = false, List<NewChoice>? choices = null)
    {
        var l = new HashSet<string>(listed ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var d = new HashSet<string>(onDisk ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        return EditSession.NewItem(new(@"C:\work\Trips", online, () => l, n => !online && d.Contains(n), choices ?? new() { Folder, Txt, Md, Zip },
            folderPats ?? Array.Empty<string>(), filePats ?? Array.Empty<string>(), () => Day));
    }
    private static void Type(EditSession s, string text, int? caret = null) => s.Typed(text, caret ?? text.Length, 0);
    private static EditSession.MakeItem Made(EditSession s) => (EditSession.MakeItem)s.Commit();

    [TestMethod] public void Starts_on_a_free_New_folder_with_all_of_it_selected()
    {
        var v = Start().View; Assert.AreEqual("New folder", v.Text); Assert.AreEqual((0, 10), (v.SelStart, v.SelLen));
        Assert.AreEqual("New folder (3)", Start(onDisk: new[] { "New folder", "New folder (2)" }).View.Text);
    }

    [TestMethod] public void A_name_is_taken_where_the_place_looks_for_it()
    {
        Assert.AreEqual("New folder (2)", Start(listed: new[] { "New folder" }, online: true).View.Text);
        Assert.AreEqual("New folder", Start(onDisk: new[] { "New folder" }, online: true).View.Text);      // online the disk is not asked
        Assert.AreEqual("New folder (2)", Start(onDisk: new[] { "New folder" }).View.Text);
    }

    [TestMethod] public void Down_picks_the_next_type_and_keeps_what_was_typed()
    {
        var s = Start(); Assert.IsTrue(s.Key(EditSession.EditKey.Down));
        var v = s.View; Assert.AreEqual("New Text.txt", v.Text); Assert.AreEqual((0, 8), (v.SelStart, v.SelLen)); Assert.AreSame(Txt, v.Shape);
        Type(s, "notes"); s.Key(EditSession.EditKey.Down); Assert.AreEqual("notes.md", s.Text);
        s.Key(EditSession.EditKey.Up); s.Key(EditSession.EditKey.Up); Assert.AreEqual("notes", s.Text);      // back on the folder
    }

    [TestMethod] public void Up_from_the_first_row_goes_round_to_the_last()
    {
        var s = Start(); s.Key(EditSession.EditKey.Up); Assert.AreSame(Zip, s.View.Rows[s.View.RowSel]); Assert.AreEqual("New ZIP.zip", s.Text);
    }

    [TestMethod] public void A_click_on_a_row_picks_it()
    {
        var s = Start(); s.PickRow(s.View.Rows.ToList().IndexOf(Txt)); Assert.AreEqual("New Text.txt", s.Text);
        s.PickRow(99); Assert.AreEqual("New Text.txt", s.Text);
    }

    [TestMethod] public void A_known_ending_decides_the_type_and_the_rest_is_a_folder()
    {
        var s = Start(); Type(s, "a.txt"); Assert.AreSame(Txt, s.View.Shape); var m = Made(s); Assert.AreEqual("a.txt", m.Name); Assert.AreSame(Txt, m.Type);
        Type(s, "v1.Release"); m = Made(s); Assert.AreEqual("v1.Release", m.Name); Assert.IsTrue(m.Type.IsFolder);
    }

    [TestMethod] public void A_begun_ending_narrows_the_rows()
    {
        var s = Start(); Type(s, "a.m"); CollectionAssert.AreEqual(new[] { Folder, Md }, s.View.Rows.ToList());
        Type(s, "a.q"); CollectionAssert.AreEqual(new[] { Folder, Txt, Md, Zip }, s.View.Rows.ToList());
    }

    [TestMethod] public void The_name_that_was_put_there_is_text_not_variables()
    {
        var notes = new NewChoice { Label = "Text", Ext = "txt", DefaultStem = "Notes [D]", IsDefault = true };
        var s = Start(choices: new() { Folder, notes });
        Assert.AreEqual("Notes [D].txt", s.Text); var m = Made(s); Assert.AreEqual("Notes [D].txt", m.Name); Assert.IsNull(m.Remember);
    }

    [TestMethod] public void Nothing_typed_makes_nothing_and_bad_characters_are_refused()
    {
        var s = Start(); Type(s, "  "); Assert.IsInstanceOfType<EditSession.Nothing>(s.Commit());
        Type(s, "a?"); Assert.AreEqual("Invalid characters in name", ((EditSession.Refused)s.Commit()).Message);
        Type(s, "[E]"); Assert.IsInstanceOfType<EditSession.Refused>(s.Commit());      // an empty name
    }

    [TestMethod] public void Variables_are_filled_in_with_one_clock()
    {
        var s = Start(); Type(s, "[D] [NOW:yyyy]"); Assert.AreEqual("2026-03-05 2026", Made(s).Name);
        Type(s, "a [C:3]"); Assert.AreEqual("a 001", Made(s).Name);
        s = Start(listed: new[] { "a 001" }); Type(s, "a [C:3]"); Assert.AreEqual("a 002", Made(s).Name);
        s = Start(onDisk: new[] { "a 001" }); Type(s, "a [C:3]"); Assert.AreEqual("a 002", Made(s).Name);      // taken on disk counts when Enter is pressed
    }

    [TestMethod] public void The_note_says_what_Enter_would_make()
    {
        var s = Start(); Assert.AreEqual(EditSession.NewHint, s.View.Note);
        Type(s, "[D]"); Assert.AreEqual("\u2192  2026-03-05", s.View.Note); Assert.IsFalse(s.View.NoteBad);
        Type(s, "[D:dd/MM]"); Assert.IsTrue(s.View.NoteBad);      // not a folder on the way, a date
    }

    [TestMethod] public void An_open_bracket_offers_the_variables()
    {
        var s = Start(); Type(s, "a [", 3); var v = s.View; Assert.IsTrue(v.Vars.Count > 0); Assert.AreEqual("[Name]", v.Vars[0].Token); Assert.AreEqual("", v.Note); Assert.AreEqual(-1, v.VarSel);
        Assert.IsTrue(s.Key(EditSession.EditKey.Down)); Assert.AreEqual(0, s.View.VarSel);
        Assert.IsTrue(s.Key(EditSession.EditKey.Enter)); Assert.AreEqual("a [Name]", s.Text); Assert.AreEqual(8, s.View.SelStart); Assert.AreEqual(0, s.View.Vars.Count);
        Type(s, "b [D", 4); Assert.IsFalse(s.Key(EditSession.EditKey.Enter));      // nothing highlighted: Enter is Enter
        Assert.IsTrue(s.Key(EditSession.EditKey.Tab)); Assert.AreEqual("b [D]", s.Text);
        Type(s, "c"); Assert.IsFalse(s.Key(EditSession.EditKey.Tab));
    }

    [TestMethod] public void Moving_the_caret_out_of_the_bracket_closes_the_list()
    {
        var s = Start(); Type(s, "a [D", 4); Assert.IsTrue(s.View.Vars.Count > 0); s.Moved("a [D", 1, 0); Assert.AreEqual(0, s.View.Vars.Count);
    }

    [TestMethod] public void The_variables_walk_round_with_Up_and_Down()
    {
        var s = Start(); Type(s, "[", 1); int n = s.View.Vars.Count; s.Key(EditSession.EditKey.Up); Assert.AreEqual(n - 1, s.View.VarSel); s.Key(EditSession.EditKey.Down); Assert.AreEqual(0, s.View.VarSel);
    }

    [TestMethod] public void A_remembered_name_comes_first_and_selects_its_Name()
    {
        var s = Start(folderPats: new[] { "[Name] [D]" }); Assert.AreEqual("[Name] [D]", s.View.Rows[0].Pattern); Assert.AreSame(Folder, s.View.Rows[s.View.RowSel]);
        s.Key(EditSession.EditKey.Up); var v = s.View; Assert.AreEqual("[Name] [D]", v.Text); Assert.AreEqual((0, 6), (v.SelStart, v.SelLen));
        var m = Made(s); Assert.AreEqual("New folder 2026-03-05", m.Name); Assert.AreEqual(("[Name] [D]", true), m.Remember);
    }

    [TestMethod] public void An_own_name_typed_over_Name_still_counts_as_that_pattern()
    {
        var s = Start(folderPats: new[] { "[Name] [D]" }); s.Key(EditSession.EditKey.Up); Type(s, "Meeting [D]");
        var m = Made(s); Assert.AreEqual("Meeting 2026-03-05", m.Name); Assert.AreEqual(("[Name] [D]", true), m.Remember);
        Type(s, "Meeting [C]"); Assert.AreEqual(("Meeting [C]", true), Made(s).Remember);      // changed: what was typed
        Type(s, "Meeting"); Assert.IsNull(Made(s).Remember);
        Type(s, "[Name]"); Assert.IsNull(Made(s).Remember);      // (the name alone is no pattern)
    }

    [TestMethod] public void A_file_pattern_keeps_the_ending_of_its_type()
    {
        var s = Start(filePats: new[] { "[Name] [D].md" }); var row = s.View.Rows[0]; Assert.AreEqual("md", row.Ext);
        s.PickRow(0); var m = Made(s); Assert.AreEqual("New Markdown 2026-03-05.md", m.Name); Assert.AreSame(Md, m.Type); Assert.AreEqual(("[Name] [D].md", false), m.Remember);
    }

    [TestMethod] public void A_name_with_variables_that_was_typed_is_remembered_the_first_time()
    {
        var s = Start(); Type(s, "Trip [D]"); Assert.AreEqual(("Trip [D]", true), Made(s).Remember);
        Type(s, "a [live]"); Assert.IsNull(Made(s).Remember);      // only text
    }

    [TestMethod] public void A_remembered_name_can_be_forgotten_and_the_text_stays()
    {
        var s = Start(folderPats: new[] { "[Name] [D]" }); s.Key(EditSession.EditKey.Up);
        Assert.IsTrue(s.Key(EditSession.EditKey.Forget));
        CollectionAssert.AreEqual(new[] { ("[Name] [D]", true) }, s.TakeForgotten()); Assert.AreEqual(0, s.TakeForgotten().Count);
        Assert.AreEqual("[Name] [D]", s.Text); Assert.IsFalse(s.View.Rows.Any(r => r.Pattern != null)); Assert.IsFalse(s.Key(EditSession.EditKey.Forget));
    }

    [TestMethod] public void The_cross_of_a_row_forgets_that_row()
    {
        var s = Start(folderPats: new[] { "a [D]", "b [D]" }); s.Forget(1);
        CollectionAssert.AreEqual(new[] { ("b [D]", true) }, s.TakeForgotten()); Assert.AreEqual(1, s.View.Rows.Count(r => r.Pattern != null));
        s.Forget(0 + s.View.Rows.Count - 1); Assert.AreEqual(0, s.TakeForgotten().Count);      // a type has no cross
    }
}

[TestClass]
public class EditSessionRenameTests
{
    private const string Dir = @"C:\work\Trips";
    private static readonly DateTime Day = new(2026, 3, 5, 10, 0, 0), Old = new(2026, 1, 2);
    private static Entry E(string name, bool dir = false) { var e = new Entry { IsDir = dir, Time = Old }; e.Rename(name); return e; }

    private static EditSession.RenameContext Ctx(Entry[] items, string[]? folderPats = null, string[]? filePats = null, string[]? taken = null) =>
        new(items, _ => Dir, e => Path.Combine(Dir, e.Name), () => taken == null ? null : new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase),
            folderPats ?? Array.Empty<string>(), filePats ?? Array.Empty<string>(), () => Day);
    private static EditSession One(Entry e, string[]? folderPats = null, string[]? filePats = null) => EditSession.RenameOneItem(Ctx(new[] { e }, folderPats, filePats));
    private static EditSession Many(params Entry[] items) => EditSession.RenameManyItems(Ctx(items));
    private static void Type(EditSession s, string text, int? caret = null) => s.Typed(text, caret ?? text.Length, 0);

    [TestMethod] public void One_item_starts_on_its_name_with_the_part_before_the_extension_selected()
    {
        var v = One(E("report.txt")).View; Assert.AreEqual("report.txt", v.Text); Assert.AreEqual((0, 6), (v.SelStart, v.SelLen)); Assert.AreEqual(EditSession.RenameHint, v.Hint);
        v = One(E("Docs", true)).View; Assert.AreEqual((0, 4), (v.SelStart, v.SelLen));
    }

    [TestMethod] public void One_item_shows_the_name_the_variables_make_and_whether_it_can_be_used()
    {
        var s = One(E("report.txt")); Type(s, "[Name] [D].[E]"); var p = s.View.Preview.Single(); Assert.AreEqual(("report.txt", "report 2026-01-02.txt", false), (p.Old, p.New, p.Bad)); Assert.AreEqual("", s.View.Hint);
        Type(s, "a?[D]"); Assert.IsTrue(s.View.Preview.Single().Bad);
        Type(s, "[NOW:yyyy]"); Assert.AreEqual("2026", s.View.Preview.Single().New);      // the clock is the one given
        Type(s, "plain"); Assert.AreEqual(0, s.View.Preview.Count); Assert.AreEqual(EditSession.RenameHint, s.View.Hint);
    }

    [TestMethod] public void One_item_commit_says_what_to_rename()
    {
        var e = E("report.txt"); var s = One(e);
        Assert.IsInstanceOfType<EditSession.Nothing>(s.Commit());      // unchanged
        Type(s, "new.txt"); var r = (EditSession.RenameOne)s.Commit(); Assert.AreSame(e, r.Item); Assert.AreEqual("new.txt", r.NewName); Assert.IsNull(r.Remember);
        Type(s, "[Name] [D].[E]"); Assert.AreEqual("report 2026-01-02.txt", ((EditSession.RenameOne)s.Commit()).NewName);
        Type(s, "a?"); Assert.AreEqual("Invalid characters in name", ((EditSession.Refused)s.Commit()).Message);
        Type(s, "   "); Assert.IsInstanceOfType<EditSession.Nothing>(s.Commit());
    }

    [TestMethod] public void A_name_that_is_the_old_name_with_brackets_is_not_expanded()
    {
        var s = One(E("[D] notes.txt")); Assert.IsInstanceOfType<EditSession.Nothing>(s.Commit());
    }

    [TestMethod] public void A_typed_name_with_variables_is_remembered_without_its_ending()
    {
        var s = One(E("report.txt")); Type(s, "Meeting [D].txt"); Assert.AreEqual(("Meeting [D]", false), ((EditSession.RenameOne)s.Commit()).Remember);
        s = One(E("Docs", true)); Type(s, "Docs [C]"); Assert.AreEqual(("Docs [C]", true), ((EditSession.RenameOne)s.Commit()).Remember);
    }

    [TestMethod] public void Remembered_names_read_for_renaming_and_are_walked_with_Up_and_Down()
    {
        var s = One(E("report.txt"), new[] { "[Name] [D]" }, new[] { "[Name] [D].txt", "a [C]" });
        CollectionAssert.AreEqual(new[] { "[Name] [D].[E]", "a [C].[E]" }, s.View.Pats.ToList());      // one row for the same name of a folder and a file
        Assert.IsTrue(s.Key(EditSession.EditKey.Down)); var v = s.View; Assert.AreEqual("[Name] [D].[E]", v.Text); Assert.AreEqual((0, 6), (v.SelStart, v.SelLen)); Assert.AreEqual(0, v.PatSel);
        s.Key(EditSession.EditKey.Down); Assert.AreEqual("a [C].[E]", s.Text); s.Key(EditSession.EditKey.Down); Assert.AreEqual("[Name] [D].[E]", s.Text);
        s.Key(EditSession.EditKey.Up); s.Key(EditSession.EditKey.Up); Assert.AreEqual("[Name] [D].[E]", s.Text);
        Type(s, "Mine [D].[E]"); Assert.AreEqual(-1, s.View.PatSel);      // typed over
        Assert.AreEqual(("[Name] [D]", false), ((EditSession.RenameOne)s.Commit()).Remember);      // still that name
    }

    [TestMethod] public void A_remembered_name_is_forgotten_with_every_list_it_came_from()
    {
        var s = One(E("report.txt"), new[] { "[Name] [D]" }, new[] { "[Name] [D].txt" });
        Assert.IsFalse(s.Key(EditSession.EditKey.Forget)); s.Key(EditSession.EditKey.Down); Assert.IsTrue(s.Key(EditSession.EditKey.Forget));
        CollectionAssert.AreEqual(new[] { ("[Name] [D]", true), ("[Name] [D].txt", false) }, s.TakeForgotten()); Assert.AreEqual(0, s.View.Pats.Count);
        s = One(E("report.txt"), new[] { "a [D]", "b [D]" }); s.Forget(1); CollectionAssert.AreEqual(new[] { ("b [D]", true) }, s.TakeForgotten()); Assert.AreEqual(1, s.View.Pats.Count);
    }

    [TestMethod] public void A_click_on_a_remembered_name_picks_it()
    {
        var s = One(E("report.txt"), new[] { "a [D]", "b [D]" }); s.PickRow(1); Assert.AreEqual("b [D].[E]", s.Text); s.PickRow(9); Assert.AreEqual("b [D].[E]", s.Text);
    }

    [TestMethod] public void The_variables_are_those_of_renaming_and_take_the_place_of_the_remembered_names()
    {
        var s = One(E("report.txt"), new[] { "a [D]" }); Type(s, "[", 1); var v = s.View;
        Assert.AreEqual("[Name]", v.Vars[0].Token); Assert.AreEqual("Name without extension", v.Vars[0].Desc); Assert.AreEqual(0, v.Pats.Count);
        Assert.IsTrue(s.Key(EditSession.EditKey.Up)); Assert.IsTrue(s.Key(EditSession.EditKey.Down)); Assert.IsTrue(s.Key(EditSession.EditKey.Enter)); Assert.AreEqual(0, s.View.Vars.Count);
        Assert.AreEqual(1, s.View.Pats.Count);
    }

    [TestMethod] public void Several_items_start_on_one_mask_and_preview_the_first_names()
    {
        var items = Enumerable.Range(1, 8).Select(i => E($"p{i}.jpg")).ToArray(); var s = Many(items); var v = s.View;
        Assert.AreEqual("[Name].[E]", v.Text); Assert.AreEqual((0, 10), (v.SelStart, v.SelLen)); Assert.AreEqual(EditSession.PreviewRows, v.Preview.Count); Assert.AreEqual(2, v.More); Assert.AreEqual("", v.Hint);
        Type(s, "Trip [C:2]"); Assert.AreEqual(("p1.jpg", "Trip 01", false), (s.View.Preview[0].Old, s.View.Preview[0].New, s.View.Preview[0].Bad));
        Type(s, "same"); Assert.IsTrue(s.View.Preview.All(p => p.Bad));      // all the same name
    }

    [TestMethod] public void Several_items_are_renamed_all_or_none()
    {
        var a = E("a.txt"); var b = E("b.txt"); var s = Many(a, b);
        Type(s, "[Name] [C:2].[E]"); var r = (EditSession.RenameMany)s.Commit();
        CollectionAssert.AreEqual(new[] { "a 01.txt", "b 02.txt" }, r.Names); Assert.AreEqual(Path.Combine(Dir, "a.txt"), r.Plan[0].Path); Assert.AreEqual("b 02.txt", r.Plan[1].New);
        Type(s, "same"); var refused = (EditSession.Refused)s.Commit(); Assert.IsTrue(refused.KeepOpen); Assert.IsFalse(string.IsNullOrEmpty(refused.Message));      // the editor stays open
        s = EditSession.RenameManyItems(Ctx(new[] { a, b }, taken: new[] { Path.Combine(Dir, "x 01.txt") })); Type(s, "x [C:2].txt");
        Assert.IsTrue(((EditSession.Refused)s.Commit()).KeepOpen);      // OneDrive: a name already in the list
    }

    [TestMethod] public void Several_folders_remember_a_typed_mask_as_a_folder_name()
    {
        var s = Many(E("a", true), E("b", true)); Type(s, "Trip [C]"); Assert.AreEqual(("Trip [C]", true), ((EditSession.RenameMany)s.Commit()).Remember);
        s = Many(E("a", true), E("b.txt")); Type(s, "Trip [C]"); Assert.AreEqual(("Trip [C]", false), ((EditSession.RenameMany)s.Commit()).Remember);
    }

    [TestMethod] public void A_title_previews_without_the_ending_unless_it_changes()
    {
        var e = new Entry { Name = "a.txt", Stem = "a", Ext = "txt" };
        var s = EditSession.TitleItem(new(new[] { e }, _ => @"C:\x", _ => @"C:\x\a.txt", () => null, new List<string>(), new List<string>()), "a");
        s.Typed("[Name] [C]", 10, 0);
        Assert.AreEqual(new EditSession.Preview("a", "a 1", false), s.View.Preview.Single());
        s.Typed("[Name].md", 9, 0);
        Assert.AreEqual(new EditSession.Preview("a.txt", "a.md", false), s.View.Preview.Single());
    }
}

[TestClass]
public class EditSessionAddressTests
{
    private static EditSession Start(string path = @"C:\work\a.zip", bool canSearch = true, Func<string, (string, string?)?>? resolve = null) =>
        EditSession.AddressItem(new(path, resolve ?? (_ => null), canSearch));

    [TestMethod] public void The_address_starts_with_all_of_it_selected()
    {
        var v = Start().View; Assert.AreEqual(@"C:\work\a.zip", v.Text); Assert.AreEqual((0, 13), (v.SelStart, v.SelLen));
    }

    [TestMethod] public void A_path_that_resolves_is_gone_to()
    {
        var s = Start(resolve: t => t == "~\\Docs" ? (@"C:\home\Docs", "x.txt") : null); s.Typed("  ~\\Docs ", 8, 0);
        var go = (EditSession.GoTo)s.Commit(); Assert.AreEqual(@"C:\home\Docs", go.Dir); Assert.AreEqual("x.txt", go.Focus);
    }

    [TestMethod] public void Text_that_is_not_a_path_is_searched_where_the_place_can_be_searched()
    {
        var s = Start(); s.Typed("budget", 6, 0); Assert.AreEqual("budget", ((EditSession.Search)s.Commit()).Text);
        s = Start(canSearch: false); s.Typed("budget", 6, 0); Assert.AreEqual("Path not found: budget", ((EditSession.Refused)s.Commit()).Message);
    }

    [TestMethod] public void Text_that_looks_like_a_path_is_never_searched()
    {
        foreach (var t in new[] { @"D:\nope", "a/b", "~\\x", "%NOPE%", ".\\x" }) { var s = Start(); s.Typed(t, t.Length, 0); Assert.AreEqual("Path not found: " + t, ((EditSession.Refused)s.Commit()).Message, t); }
    }

    [TestMethod] public void A_leading_dot_or_tilde_alone_is_searched_as_in_the_folder_box()
    {
        foreach (var t in new[] { ".pdf", "~x", "50%" }) { var s = Start(); s.Typed(t, t.Length, 0); Assert.AreEqual(t, ((EditSession.Search)s.Commit()).Text, t); }
    }

    [TestMethod] public void A_OneDrive_link_is_opened_as_typed_without_quotes()
    {
        var s = Start(); s.Typed("\"https://1drv.ms/f/abc\"", 23, 0); Assert.AreEqual("https://1drv.ms/f/abc", ((EditSession.OpenLink)s.Commit()).Link);
    }

    [TestMethod] public void An_address_offers_no_variables_and_uses_no_keys()
    {
        var s = Start(); s.Typed("a [", 3, 0); Assert.AreEqual(0, s.View.Vars.Count);
        Assert.IsFalse(s.Key(EditSession.EditKey.Down)); Assert.IsFalse(s.Key(EditSession.EditKey.Tab)); Assert.IsFalse(s.Key(EditSession.EditKey.Enter));
    }
}
