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
