namespace Twin.Tests;

// The F5 / F6 field without a window: keys and text in, what the dialog shows and what OK comes to out.
[TestClass]
public class TransferSessionTests
{
    private static readonly DateTime Day = new(2026, 3, 5, 10, 0, 0);
    private static Entry F(string name) { var e = new Entry(); e.Rename(name); return e; }
    private static TransferSession Start(string[]? folders = null, string[]? files = null, params Entry[] items) =>
        new(new(items.Length > 0 ? items : new[] { F("a.txt") }, @"C:\Work", "Copy a.txt to:", "Trips", folders ?? Array.Empty<string>(), files ?? Array.Empty<string>(), () => Day));
    private static void Type(TransferSession s, string text, int? caret = null) => s.Typed(text, caret ?? text.Length, 0);
    private static bool Press(TransferSession s, EditSession.EditKey k) => s.Key(k);
    private const EditSession.EditKey Up = EditSession.EditKey.Up, Down = EditSession.EditKey.Down, Tab = EditSession.EditKey.Tab, Enter = EditSession.EditKey.Enter, Forget = EditSession.EditKey.Forget;

    [TestMethod] public void Starts_with_the_name_of_the_item_and_its_stem_selected()
    {
        var v = Start().View; Assert.AreEqual("a.txt", v.Text); Assert.AreEqual((0, 1), (v.SelStart, v.SelLen)); Assert.AreEqual("Copy a.txt to:", v.Label); Assert.IsTrue(v.Suggest);
        var m = Start(null, null, F("a.txt"), F("b.txt")).View; Assert.AreEqual("[Name].[E]", m.Text); Assert.AreEqual((0, 10), (m.SelStart, m.SelLen));
    }

    [TestMethod] public void An_open_bracket_offers_the_variables_that_start_with_what_is_typed()
    {
        var s = Start(); Type(s, "x[");
        CollectionAssert.AreEqual(RenameMask.Vars.ToList(), s.View.Vars.ToList());
        Type(s, "x[D"); Assert.IsTrue(s.View.Vars.Count > 0 && s.View.Vars.All(v => v.Token.StartsWith("[D", StringComparison.OrdinalIgnoreCase)));
        Type(s, "x[Name]"); Assert.AreEqual(0, s.View.Vars.Count);      // closed: text
        Type(s, "x[Name]y[", 9); Assert.IsTrue(s.View.Vars.Count > 0);
        Type(s, "x[Name]y[", 8); Assert.AreEqual(0, s.View.Vars.Count);      // the caret is not in an open one
    }

    [TestMethod] public void Up_Down_walk_the_variables_round_and_Enter_or_Tab_takes_one()
    {
        var s = Start(); Type(s, "x["); int n = s.View.Vars.Count;
        Assert.IsTrue(Press(s, Down)); Assert.AreEqual(0, s.View.VarSel);
        Press(s, Up); Assert.AreEqual(n - 1, s.View.VarSel);      // round
        Press(s, Down); Press(s, Down); Assert.AreEqual(1, s.View.VarSel);
        string token = s.View.Vars[1].Token;
        Assert.IsTrue(Press(s, Enter)); Assert.AreEqual("x" + token, s.Text); Assert.AreEqual(("x" + token).Length, s.View.SelStart); Assert.AreEqual(0, s.View.Vars.Count);
        Type(s, "y["); string first = s.View.Vars[0].Token;
        Assert.IsTrue(Press(s, Tab)); Assert.AreEqual("y" + first, s.Text);      // none highlighted: the first
    }

    [TestMethod] public void Enter_without_a_highlighted_variable_and_Tab_without_variables_are_left_to_the_dialog()
    {
        var s = Start(); Assert.IsFalse(Press(s, Tab)); Assert.IsFalse(Press(s, Enter));
        Type(s, "x["); Assert.IsFalse(Press(s, Enter));
    }

    [TestMethod] public void Clicking_a_variable_puts_it_in()
    {
        var s = Start(); Type(s, "x[D"); s.PickVar(0); Assert.AreEqual("x" + RenameMask.Vars.First(v => v.Token.StartsWith("[D")).Token, s.Text);
    }

    [TestMethod] public void Up_Down_pick_the_remembered_names_with_the_item_keeping_its_extension()
    {
        var s = Start(new[] { "Trip [D]" }, new[] { "[Name] [C].txt" });
        CollectionAssert.AreEqual(new[] { "Trip [D].[E]", "[Name] [C].[E]" }, s.View.Rows.ToArray());
        Assert.IsTrue(Press(s, Down)); var v = s.View; Assert.AreEqual("Trip [D].[E]", v.Text); Assert.AreEqual(0, v.RowSel); Assert.AreEqual((v.Text.Length, 0), (v.SelStart, v.SelLen));      // no [Name]: the caret goes to the end
        Press(s, Down); v = s.View; Assert.AreEqual("[Name] [C].[E]", v.Text); Assert.AreEqual((0, 6), (v.SelStart, v.SelLen));      // [Name] is selected to be typed over
        Press(s, Down); Assert.AreEqual(0, s.View.RowSel);      // round
        Press(s, Up); Assert.AreEqual(1, s.View.RowSel);
        Assert.IsFalse(Start().Key(Down));      // nothing remembered
    }

    [TestMethod] public void A_folder_part_is_offered_the_folders_as_they_are_and_only_the_part_the_caret_is_in_changes()
    {
        var s = Start(new[] { "Trip [D]" }, new[] { "[Name] [C].txt" });
        Type(s, @"x\a.txt", 1); CollectionAssert.AreEqual(new[] { "Trip [D]" }, s.View.Rows.ToArray());
        s.PickRow(0); Assert.AreEqual(@"Trip [D]\a.txt", s.Text); Assert.AreEqual((8, 0), (s.View.SelStart, s.View.SelLen));
    }

    [TestMethod] public void Typing_over_a_picked_row_lets_go_of_it()
    {
        var s = Start(new[] { "Trip [D]" }); Press(s, Down); Assert.AreEqual(0, s.View.RowSel);
        Type(s, "Trip [D].[E]", 5); Assert.AreEqual(0, s.View.RowSel);      // moving the caret changes nothing
        Type(s, "Trap [D].[E]"); Assert.AreEqual(-1, s.View.RowSel);
        Assert.IsFalse(Press(s, Forget));      // nothing picked: nothing to forget
    }

    [TestMethod] public void Shift_Del_forgets_the_picked_row_and_hands_it_back_while_what_is_typed_stays()
    {
        var s = Start(new[] { "Trip [D]" }, new[] { "[Name] [C].txt" }); Press(s, Down);
        Assert.IsTrue(Press(s, Forget));
        CollectionAssert.AreEqual(new[] { ("Trip [D]", true) }, s.TakeForgotten());
        Assert.AreEqual(0, s.TakeForgotten().Count);
        Assert.AreEqual("Trip [D].[E]", s.Text); Assert.AreEqual(-1, s.View.RowSel);
        CollectionAssert.AreEqual(new[] { "[Name] [C].[E]" }, s.View.Rows.ToArray());
        Type(s, "z"); CollectionAssert.AreEqual(new[] { "[Name] [C].[E]" }, s.View.Rows.ToArray());      // it does not come back
        s.Forget(0); CollectionAssert.AreEqual(new[] { ("[Name] [C].txt", false) }, s.TakeForgotten());
    }

    [TestMethod] public void The_same_name_for_folders_and_files_is_one_row_and_forgets_both()
    {
        var s = Start(new[] { "[Name] [D]" }, new[] { "[Name] [D].txt" });
        Assert.AreEqual(1, s.View.Rows.Count); s.Forget(0);
        CollectionAssert.AreEquivalent(new[] { ("[Name] [D]", true), ("[Name] [D].txt", false) }, s.TakeForgotten());
    }

    [TestMethod] public void The_line_below_says_what_is_wrong_or_gives_the_hint()
    {
        var s = Start(); Assert.AreEqual(TransferSession.Hint, s.View.Hint);
        Type(s, "a?b"); Assert.AreEqual("Invalid characters in name", s.View.Hint);
    }

    [TestMethod] public void OK_remembers_names_with_variables_the_folders_as_typed_and_the_name_without_its_ending()
    {
        var s = Start(); Type(s, @"Pics\[D:yyyy]\[Name] [C].txt");
        var o = s.Commit(); Assert.IsNotNull(o.Result);
        CollectionAssert.AreEqual(new[] { ("[D:yyyy]", true), ("[Name] [C]", false) }, o.Remember.ToList());
    }

    [TestMethod] public void The_name_alone_and_plain_text_are_never_remembered()
    {
        foreach (var t in new[] { "[Name]", "[Name].[E]", "[N].txt", "plain.txt", @"Pics\[Name]" })
        {
            var s = Start(); Type(s, t); var o = s.Commit(); Assert.IsNotNull(o.Result, t); Assert.AreEqual(0, o.Remember.Count, t);
        }
        var d = Start(); Assert.AreEqual(0, d.Commit().Remember.Count);      // untouched
    }

    [TestMethod] public void An_own_name_typed_over_the_picked_pattern_still_counts_as_that_pattern()
    {
        var s = Start(null, new[] { "[Name] [C].txt" }); Press(s, Down);
        Type(s, "Photo [C].[E]");
        Assert.AreEqual(-1, s.View.RowSel);
        CollectionAssert.AreEqual(new[] { ("[Name] [C]", false) }, s.Commit().Remember.ToList());
    }

    [TestMethod] public void A_name_that_cannot_be_used_is_refused_and_nothing_is_remembered()
    {
        var s = Start(); Type(s, @"[D]\a?b");
        var o = s.Commit(); Assert.IsNull(o.Result); Assert.AreEqual("Invalid characters in name", o.Problem); Assert.AreEqual(0, o.Remember.Count);
    }

    [TestMethod] public void OK_gives_the_names_of_the_items_worked_out_with_the_clock_it_was_given()
    {
        var s = Start(null, null, F("a.txt"), F("b.txt")); Type(s, "n[C].[E]");
        CollectionAssert.AreEqual(new[] { "n1.txt", "n2.txt" }, s.Commit().Result!.Names);
    }

    [TestMethod] public void The_ZIP_choice_names_the_archive_selects_its_stem_and_suggests_nothing()
    {
        var s = Start(new[] { "Trip [D]" }, null, F("report.docx"));
        s.SetZip(true); var v = s.View;
        Assert.IsTrue(s.AsZip); Assert.AreEqual("report.zip", v.Text); Assert.AreEqual((0, 6), (v.SelStart, v.SelLen)); Assert.AreEqual(TransferSession.ZipQuestion, v.Label); Assert.IsFalse(v.Suggest);
        Type(s, "x["); Assert.AreEqual(0, s.View.Vars.Count); Assert.AreEqual(0, s.View.Rows.Count);
        Assert.IsFalse(Press(s, Tab)); Assert.IsFalse(Press(s, Down)); Assert.IsFalse(Press(s, Enter)); Assert.IsFalse(Press(s, Forget));
        Assert.AreEqual("Trips.zip", ZipDefault(F("a.txt"), F("b.txt")));
    }
    private static string ZipDefault(params Entry[] items) { var s = Start(null, null, items); s.SetZip(true); return s.Text; }

    [TestMethod] public void Each_mode_keeps_its_own_text_through_the_toggle()
    {
        var s = Start(null, null, F("report.docx"));
        Type(s, @"Out\[Name] copy.docx"); s.SetZip(true); Assert.AreEqual("report.zip", s.Text);
        Type(s, "mine.zip", 4); s.SetZip(false); Assert.AreEqual(@"Out\[Name] copy.docx", s.Text); Assert.AreEqual("Copy a.txt to:".Length > 0, s.View.Suggest);
        s.SetZip(true); Assert.AreEqual("mine.zip", s.Text); Assert.AreEqual((0, 4), (s.View.SelStart, s.View.SelLen));
        s.SetZip(true); Assert.AreEqual("mine.zip", s.Text);      // already on: nothing happens
    }

    [TestMethod] public void Switching_back_to_an_untouched_field_selects_the_stem_again_and_suggestions_return()
    {
        var s = Start(new[] { "Trip [D]" }, null, F("report.docx"));
        s.SetZip(true); s.SetZip(false);
        var v = s.View; Assert.AreEqual("report.docx", v.Text); Assert.AreEqual((0, 6), (v.SelStart, v.SelLen)); Assert.AreEqual("Copy a.txt to:", v.Label);
        CollectionAssert.AreEqual(new[] { "Trip [D].[E]" }, v.Rows.ToArray());
    }

    [TestMethod] public void OK_in_ZIP_mode_gives_the_archives_path_and_remembers_nothing()
    {
        var s = Start(new[] { "Trip [D]" }, null, F("a.txt"), F("b.txt")); s.SetZip(true);
        var o = s.Commit(); Assert.AreEqual("Trips.zip", o.Result!.Zip); Assert.AreEqual(0, o.Result.Names.Count); Assert.AreEqual(0, o.Remember.Count);
        Type(s, @"Out\[C] [Name]"); o = s.Commit(); Assert.AreEqual(@"Out\1 a.zip", o.Result!.Zip); Assert.AreEqual(0, o.Remember.Count);
        Type(s, "a?b"); o = s.Commit(); Assert.IsNull(o.Result); Assert.AreEqual("Invalid characters in name", o.Problem);
    }

    // A pair of places that cannot take a plain copy (archive to archive, archive <-> OneDrive): the dialog starts as an archive and stays one.
    [TestMethod] public void When_only_a_ZIP_is_possible_the_session_starts_as_one_and_stays_one()
    {
        var s = new TransferSession(new(new[] { F("a.txt") }, @"C:\Work", "Copy a.txt to:", "Trips", Array.Empty<string>(), Array.Empty<string>(), () => Day, ZipOnly: "Copying between archives is not supported"));
        Assert.IsTrue(s.AsZip); Assert.IsFalse(s.View.Suggest); Assert.AreEqual("a.zip", s.Text);
        Assert.AreEqual("Copying between archives is not supported. Pack the items into a ZIP archive instead:", s.View.Label);
        s.SetZip(false); Assert.IsTrue(s.AsZip); Assert.AreEqual("a.zip", s.Text);      // (there is no other choice)
        Assert.AreEqual("a.zip", s.Commit().Result!.Zip);
    }

    [TestMethod] public void Without_a_reason_the_ZIP_is_a_choice()
    {
        var s = Start(); Assert.IsFalse(s.AsZip); s.SetZip(true); s.SetZip(false); Assert.IsFalse(s.AsZip);
    }
}
