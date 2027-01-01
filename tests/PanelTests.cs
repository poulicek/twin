namespace Twin.Tests;

// What a place is called where only its own name is shown (the title, the header of the view of "..").
[TestClass]
public class PlaceTitleTests
{
    [TestMethod] public void The_way_up_is_named_by_where_it_leads()
    {
        static string Up(string path) => PaneLocation.TitleOf(PaneLocation.ParentOf(path)!);
        Assert.AreEqual("a", Up(@"C:\a\b")); Assert.AreEqual(@"C:\", Up(@"C:\a")); Assert.AreEqual("This PC", Up(@"C:\"));
        Assert.AreEqual("OneDrive", Up(@"onedrive:\a")); Assert.AreEqual("a", Up(@"onedrive:\a\b"));
    }
}

// Where a panel goes and what its list keeps: overlapping requests, Back / Forward, cursor and marks.
[TestClass]
public class NavigationTests
{
    private readonly Dictionary<string, Queue<TaskCompletionSource<(List<Entry>, long)>>> _asked = new();
    private readonly List<Navigation.Arrival> _seen = new(); private readonly List<string> _failed = new(); private readonly List<string?> _waiting = new();
    private string? _nearest; private Navigation _nav = null!;

    [TestInitialize] public void Before()
    {
        _nav = new(p => { var t = new TaskCompletionSource<(List<Entry>, long)>(); if (!_asked.TryGetValue(p, out var q)) _asked[p] = q = new(); q.Enqueue(t); return t.Task; }, _ => Task.FromResult(_nearest));
        _nav.Arrived += _seen.Add; _nav.Failed += _failed.Add; _nav.Waiting += _waiting.Add;
    }

    private int Asked(string p) => _asked.TryGetValue(p, out var q) ? q.Count : 0;
    private void Answer(string p) => _asked[p].Dequeue().SetResult((new(), 1));
    private void Fail(string p, Exception? ex = null) => _asked[p].Dequeue().SetException(ex ?? new DirectoryNotFoundException());
    private void Open(string p) { _nav.Go(p, null, new(_nav.Path)); Answer(p); }

    [TestMethod] public void A_refresh_never_cancels_where_the_user_is_going()
    {
        Open(@"C:\a"); _nav.Go(@"C:\slow"); _nav.Refresh(); _nav.Refresh();
        Assert.AreEqual(0, Asked(@"C:\a"));
        Answer(@"C:\slow"); Assert.AreEqual(@"C:\slow", _nav.Path);
    }

    [TestMethod] public void The_refresh_comes_when_going_failed() { Open(@"C:\a"); _nav.Go(@"C:\b"); _nav.Refresh(); Fail(@"C:\b"); Assert.AreEqual(1, Asked(@"C:\a")); Assert.HasCount(1, _failed); Assert.AreEqual(@"C:\a", _nav.Path); }

    [TestMethod] public void Going_somewhere_drops_a_running_refresh() { Open(@"C:\a"); _nav.Refresh(); _nav.Go(@"C:\b"); Answer(@"C:\a"); Assert.HasCount(1, _seen); Answer(@"C:\b"); _nav.Refresh(); Assert.AreEqual(1, Asked(@"C:\b")); }

    [TestMethod] public void The_later_wish_counts() { Open(@"C:\a"); _nav.Go(@"C:\b"); _nav.Go(@"C:\c"); Answer(@"C:\c"); Answer(@"C:\b"); Assert.AreEqual(@"C:\c", _nav.Path); Assert.HasCount(2, _seen); }

    [TestMethod] public void Refreshes_do_not_pile_up()
    {
        Open(@"C:\a"); for (int i = 0; i < 5; i++) _nav.Refresh();
        Assert.AreEqual(1, Asked(@"C:\a")); Answer(@"C:\a"); Assert.AreEqual(1, Asked(@"C:\a")); Answer(@"C:\a"); Assert.AreEqual(0, Asked(@"C:\a")); Assert.HasCount(3, _seen);
    }

    [TestMethod] public void While_a_name_is_typed_the_list_stays()
    {
        Open(@"C:\a"); _nav.Refresh(); _nav.Hold(); Answer(@"C:\a"); _nav.Refresh(); Assert.HasCount(1, _seen);
        _nav.Release(); Assert.AreEqual(1, Asked(@"C:\a")); Answer(@"C:\a"); Assert.HasCount(2, _seen);
    }

    [TestMethod] public void The_new_item_gets_the_cursor_even_when_a_refresh_was_running()
    {
        Open(@"C:\a"); _nav.Refresh(); _nav.Refresh("new.txt", true);
        Answer(@"C:\a"); if (Asked(@"C:\a") > 0) Answer(@"C:\a");
        var a = _seen.Last(s => s.Focus != null); Assert.AreEqual("new.txt", a.Focus); Assert.IsTrue(a.Rename); Assert.AreEqual(1, _seen.Count(s => s.Focus != null && s == _seen[^1]));
    }

    [TestMethod] public void A_list_from_before_a_rename_is_not_shown()
    {
        Open(@"C:\a"); _nav.Refresh(); _nav.Refresh(renamed: true); Answer(@"C:\a"); Assert.HasCount(1, _seen);
        Answer(@"C:\a"); Assert.HasCount(2, _seen); Assert.AreEqual(0, Asked(@"C:\a"));
    }

    [TestMethod] public void Back_and_forward_change_only_when_the_place_opened()
    {
        Open(@"C:\a"); Open(@"C:\b"); Open(@"C:\c");
        _nav.Jump(true, 0, new(_nav.Path)); Assert.HasCount(2, _nav.Back); Fail(@"C:\b", new UnauthorizedAccessException());
        Assert.HasCount(2, _nav.Back); Assert.IsEmpty(_nav.Forward);
        _nav.Jump(true, 1, new(_nav.Path)); Answer(@"C:\a");
        Assert.IsEmpty(_nav.Back); CollectionAssert.AreEqual(new[] { @"C:\b", @"C:\c" }, _nav.Forward.Select(v => v.Path).ToArray());
    }

    [TestMethod] public void Back_gets_past_a_folder_that_is_gone()
    {
        Open(@"C:\a"); Open(@"C:\b"); Open(@"C:\c"); _nav.Jump(true, 0, new(_nav.Path)); Fail(@"C:\b");
        _nav.Jump(true, 0, new(_nav.Path)); Answer(@"C:\a"); Assert.AreEqual(@"C:\a", _nav.Path); Assert.HasCount(1, _nav.Forward);
    }

    [TestMethod] public void A_deleted_folder_leads_to_the_one_above_a_missing_drive_does_not()
    {
        Open(@"C:\a\b"); _nearest = @"C:\a"; _nav.Refresh(); Fail(@"C:\a\b"); Answer(@"C:\a"); Assert.AreEqual(@"C:\a", _nav.Path);
        Open(@"E:\x"); _nearest = null; _nav.Refresh(); Fail(@"E:\x"); Assert.AreEqual(@"E:\x", _nav.Path);
    }

    [TestMethod] public void A_saved_place_that_is_gone_opens_nearby_or_at_home()
    {
        _nearest = @"C:\a"; _nav.Start(@"C:\a\b", @"C:\home"); Fail(@"C:\a\b"); Answer(@"C:\a"); Assert.AreEqual(@"C:\a", _nav.Path);
        _nearest = null; _nav.Start(@"E:\x", @"C:\home"); Fail(@"E:\x"); Fail(@"C:\home"); Answer(""); Assert.AreEqual("", _nav.Path);
        Assert.IsEmpty(_nav.Back);
    }

    [TestMethod] public void The_first_place_belongs_to_the_panel_while_it_is_on_its_way()
    {
        _nav.Start("onedrive:\\x", @"C:\home", shown: true); _nav.Cancel();      // a search took over
        _nav.Refresh(); Assert.AreEqual(2, Asked("onedrive:\\x")); Answer("onedrive:\\x"); Assert.IsEmpty(_seen); Answer("onedrive:\\x"); Assert.HasCount(1, _seen);
    }

    [TestMethod] public void The_folder_above_may_be_gone_too()
    {
        Open(@"C:\a\b\c"); _nearest = @"C:\a\b"; _nav.Refresh(); Fail(@"C:\a\b\c"); _nearest = @"C:\a"; Fail(@"C:\a\b"); Answer(@"C:\a"); Assert.AreEqual(@"C:\a", _nav.Path);
    }

    [TestMethod] public void What_changed_while_a_place_was_opening_is_shown_there() { Open(@"C:\a"); _nav.Go(@"C:\b"); _nav.Refresh("new", true); Answer(@"C:\b"); Assert.AreEqual(1, Asked(@"C:\b")); Answer(@"C:\b"); Assert.IsNull(_seen[^1].Focus); Assert.IsFalse(_seen[^1].Rename); }

    [TestMethod] public void This_PC_that_cannot_be_read_is_not_tried_for_ever() { _nav.Start("", ""); Fail(""); Assert.AreEqual(0, Asked("")); Assert.HasCount(1, _failed); }

    [TestMethod] public void The_indicator_always_ends()
    {
        _nav.Go(@"C:\a"); _nav.Cancel(); Assert.IsNull(_waiting[^1]); Answer(@"C:\a"); Assert.IsEmpty(_seen);
        Open(@"C:\a"); _nav.Refresh(); _nav.Cancel(); Assert.IsNull(_waiting[^1]); _nav.Go(@"C:\b"); Fail(@"C:\b"); Assert.IsNull(_waiting[^1]);
    }
}

[TestClass]
public class PaneListTests
{
    private static Entry F(string name, string? folder = null, long size = 1) { var e = new Entry { Folder = folder, Size = size }; e.Rename(name); return e; }
    private static PaneList Of(params Entry[] e) { var l = new PaneList(); l.Show(e.ToList(), null); return l; }

    [TestMethod] public void Sorting_keeps_the_cursor_on_the_item_not_on_its_namesake()
    {
        var l = Of(F("a", "x", 1), F("a", "y", 9), F("b", "z", 5)); l.Focus(@"y\a");
        l.SortKey = "size"; l.SortDesc = true; l.Sort(); Assert.AreEqual("y", l.Current!.Folder);
        l.SortDesc = false; l.Sort(); Assert.AreEqual("y", l.Current!.Folder);
    }

    [TestMethod] public void Marks_come_back_only_where_they_were()
    {
        var l = Of(F("a", "x"), F("a", "y")); l.Items[1].Sel = true; l.Unmark(); l.Remark();
        Assert.AreEqual(@"y\a", PaneList.Key(l.Marked.Single()));
    }

    [TestMethod] public void Reading_again_keeps_cursor_marks_and_folder_sizes()
    {
        var d = new Entry { Name = "d", Stem = "d", IsDir = true, DirSize = 77 }; var l = Of(d, F("a"), F("b"), F("c")); l.Focus("b"); l.Items[l.Find("c")].Sel = true;
        l.Renew(new() { F("0"), F("a"), F("b"), F("c"), new Entry { Name = "d", Stem = "d", IsDir = true } });
        Assert.AreEqual("b", l.Current!.Name); Assert.AreEqual("c", l.Marked.Single().Name); Assert.AreEqual(77, l.Items[l.Find("d")].DirSize);
        int row = l.Cursor; l.Renew(new() { F("0"), F("a"), F("c") }); Assert.AreEqual(Math.Min(row, 2), l.Cursor);
    }

    [TestMethod] public void Names_that_differ_in_case_are_two_items() { var l = Of(F("a"), F("A")); l.Focus("A"); Assert.AreEqual("A", l.Current!.Name); l.Focus("a"); Assert.AreEqual("a", l.Current!.Name); }

    [TestMethod]
    public void Properties_are_of_the_marked_items_else_of_the_one_under_the_cursor()
    {
        var l = Of(F("a"), F("b"), F("c"));
        l.Cursor = 2; CollectionAssert.AreEqual(new[] { l.Items[2] }, l.Inspected());
        l.Items[0].Sel = l.Items[1].Sel = true; CollectionAssert.AreEqual(new[] { l.Items[0], l.Items[1] }, l.Inspected());
        var drives = Of(new Entry { Name = @"C:\", IsDir = true, IsDrive = true }); CollectionAssert.AreEqual(new[] { drives.Items[0] }, drives.Inspected(), "a drive has properties, though it cannot be marked");
    }

    [TestMethod] public void An_empty_list_has_no_current_item() { var l = Of(); l.Cursor = 5; Assert.IsNull(l.Current); Assert.IsEmpty(l.Targets()); }
}

[TestClass]
public class NewNameTests
{
    private static readonly NewChoice Folder = new() { IsFolder = true }, Txt = new() { Ext = "txt" }, Md = new() { Ext = "md" }, Zip = new() { Ext = "zip", Pack = _ => { } };
    private static readonly List<NewChoice> All = new() { Folder, Txt, Md };
    private static (NewChoice, string) D(string t, NewChoice p) => NewName.Decide(t, p, All.Append(Zip).ToList());

    [TestMethod] public void A_folder_unless_the_ending_is_a_known_type()
    {
        foreach (var n in new[] { "Twin.Tests", "My.Models", "v1.Release", "notes.t", ".git", "plain", "a.txt.b" }) Assert.AreEqual((Folder, n), D(n, Folder));
        Assert.AreEqual((Txt, "notes.TXT"), D("notes.TXT", Folder)); Assert.AreEqual((Md, "a.b.md"), D("a.b.md", Folder));
    }

    [TestMethod] public void A_picked_type_adds_its_ending() { Assert.AreEqual((Txt, "x.txt"), D("x", Txt)); Assert.AreEqual((Txt, "x.log"), D("x.log", Txt)); Assert.AreEqual((Zip, "v1.Release.zip"), D("v1.Release", Zip)); Assert.AreEqual((Md, "x.md"), D("x.md", Zip)); }

    [TestMethod] public void Picking_replaces_the_ending() { Assert.AreEqual("notes.txt", NewName.As(Txt, "notes.t", Folder)); Assert.AreEqual("a.b.txt", NewName.As(Txt, "a.b", Folder)); Assert.AreEqual("notes.md", NewName.As(Md, "notes.txt", Txt)); Assert.AreEqual("notes", NewName.As(Folder, "notes.txt", Txt)); }

    [TestMethod] public void Suggestions_narrow() { CollectionAssert.AreEqual(new[] { Folder, Txt }, NewName.Suggest("a.t", Folder, All)); CollectionAssert.AreEqual(All, NewName.Suggest("a.txt", Txt, All)); CollectionAssert.AreEqual(All, NewName.Suggest("a.q", Folder, All)); }

    private static string V(string t, NewChoice p, string suggested = "New folder", params string[] taken) => NewName.Resolve(t, p, All.Append(Zip).ToList(), suggested, @"C:\work\Trips", n => taken.Contains(n, StringComparer.OrdinalIgnoreCase)).Name;

    [TestMethod] public void Variables_are_filled_in()
    {
        var day = DateTime.Now.ToString("yyyy-MM-dd");
        Assert.AreEqual(day + " notes", V("[D] notes", Folder)); Assert.AreEqual(day + ".txt", V("[D]", Txt)); Assert.AreEqual($"Trips {DateTime.Now:yyyyMMdd}.md", V("[F] [D:yyyyMMdd].md", Folder));
        Assert.AreEqual("photos " + day + ".zip", V("[Name] [D]", Zip, "photos")); Assert.AreEqual("New Text.txt", V("[Name].[E]", Txt, "New Text")); Assert.AreEqual("New folder", V("[N].[E]", Folder));
        Assert.AreEqual("x [live].txt", V("x [live]", Txt));
    }

    [TestMethod] public void The_counter_takes_the_first_free_number()
    {
        Assert.AreEqual("a 001.txt", V("a [C:3]", Txt)); Assert.AreEqual("a 002.txt", V("a [C:3]", Txt, "", "A 001.TXT", "a 003.txt", "a 002")); Assert.AreEqual("10", V("[C:2:10]", Folder)); Assert.AreEqual("12", V("[C:2:10]", Folder, "", "10", "11"));
        Assert.AreEqual("same", V("same", Folder, "", "same"));      // without a counter it stays, "already exists" is said
    }

    [TestMethod] public void The_type_is_that_of_the_name_that_comes_out() => Assert.AreEqual(Md, NewName.Resolve("[D].md", Txt, All, "", @"C:\w", _ => false).Choice);

    [TestMethod] public void A_plain_file_name_is_filled_in_too()
    {
        var d = Directory.CreateTempSubdirectory("twin").FullName;
        try { File.WriteAllText(Path.Combine(d, "a 1.txt"), ""); Assert.AreEqual("a 2.txt", NewName.Plain("a [C].txt", "New file", d)); Assert.AreEqual("a 1.txt", NewName.Plain("a 1.txt", "New file", d)); }
        finally { Directory.Delete(d, true); }
    }

    [TestMethod] public void Name_and_N_are_the_same_variable() => Assert.AreEqual(V("[N:U] x", Folder, "photos"), V("[Name:U] x", Folder, "photos"));

    [TestMethod] public void The_most_used_patterns_come_first()
    {
        var l = new List<NamePattern>(); var t = new DateTime(2026, 1, 1);
        NamePatterns.Record(l, "a [D]", t); NamePatterns.Record(l, "b [C]", t.AddDays(1)); NamePatterns.Record(l, "A [D]", t.AddDays(2)); NamePatterns.Record(l, "c [D]", t.AddDays(3)); NamePatterns.Record(l, "d [D]", t.AddDays(4));
        CollectionAssert.AreEqual(new[] { "A [D]", "d [D]", "c [D]" }, NamePatterns.Top(l));
        for (int i = 0; i < 30; i++) NamePatterns.Record(l, "x" + i + " [C]", t.AddDays(10 + i));
        Assert.AreEqual(NamePatterns.Kept, l.Count); Assert.IsTrue(l.Any(p => p.Text == "A [D]"));      // the most used one stays
    }

    [TestMethod] public void What_is_remembered_as_a_pattern()
    {
        Assert.AreEqual("[Name] [D].txt", NamePatterns.Of("Meeting [D].txt", "[Name] [D].txt"));      // an own name typed over [Name]
        Assert.AreEqual("[Name] [D].txt", NamePatterns.Of("[Name] [D].txt", "[Name] [D].txt"));
        Assert.AreEqual("Meeting [C]", NamePatterns.Of("Meeting [C]", "[Name] [D]"));                 // changed: what was typed
        Assert.IsNull(NamePatterns.Of("Meeting", "[Name] [D]")); Assert.IsNull(NamePatterns.Of("x [live]", null)); Assert.IsNull(NamePatterns.Of("plain", null));
        Assert.AreEqual("[Name] [D].txt", NamePatterns.ForFile("[Name] [D]", Txt, All)); Assert.AreEqual("[Name].txt", NamePatterns.ForFile("[Name].[E]", Txt, All)); Assert.AreEqual("a [D].md", NamePatterns.ForFile("a [D].md", Md, All));
    }

    [TestMethod] public void Spaces_count_in_a_pattern()
    {
        Assert.AreEqual(" a [D] ", NamePatterns.Of(" a [D] ", null)); Assert.AreEqual("a  [D]", NamePatterns.Of("a  [D]", "a [D]"));
        Assert.AreEqual("[Name] [D] .txt", NamePatterns.ForFile("[Name] [D] ", Txt, All)); Assert.AreEqual(" x [D].txt", NamePatterns.ForFile(" x [D].txt", Txt, All));
        var l = new List<NamePattern>(); var t = DateTime.Now;
        NamePatterns.Record(l, "a [D]", t); NamePatterns.Record(l, "a  [D]", t); NamePatterns.Record(l, "a [D] ", t);
        Assert.AreEqual(3, l.Count);
    }

    [TestMethod] public void Patterns_read_for_renaming_keep_the_items_extension()
    {
        Assert.AreEqual("[Name] [D].[E]", NamePatterns.ForRename("[Name] [D].txt")); Assert.AreEqual("[D] [Name].[E]", NamePatterns.ForRename("[D] [Name]")); Assert.AreEqual("a [C:2].[E:L]", NamePatterns.ForRename("a [C:2].[E:L]"));
        Assert.AreEqual("v1.5 [D].[E]", NamePatterns.ForRename("v1.5 [D]")); Assert.AreEqual("v1.5 x", NamePatterns.Strip("v1.5 x")); Assert.AreEqual("[Name] [D]", NamePatterns.Strip("[Name] [D].[E]")); Assert.AreEqual("a", NamePatterns.Strip("a.docx"));
    }

    [TestMethod] public void A_pattern_can_be_forgotten()
    {
        var l = new List<NamePattern>(); var t = DateTime.Now;
        NamePatterns.Record(l, "a [D]", t); NamePatterns.Record(l, "a  [D]", t); NamePatterns.Forget(l, "A [D]");
        CollectionAssert.AreEqual(new[] { "a  [D]" }, l.Select(p => p.Text).ToList());
    }

    [TestMethod] public void Picking_a_pattern_selects_its_name()
    {
        Assert.AreEqual((4, 6), NamePatterns.Selection("[D] [Name] x.txt", false)); Assert.AreEqual((7, 0), NamePatterns.Selection("a [C:3].txt", false)); Assert.AreEqual((7, 0), NamePatterns.Selection("a.b [D]", true)); Assert.AreEqual((5, 0), NamePatterns.Selection("a.[E]", false));
    }

    [TestMethod] public void Problems_with_a_new_name()
    {
        Assert.IsNull(NewName.Problem(@"a\[D]", @"a\2026-01-02")); Assert.IsNull(NewName.Problem("a/b", "a/b"));
        Assert.IsNotNull(NewName.Problem("[D:dd/MM]", "02/01")); Assert.IsNotNull(NewName.Problem("a?", "a?")); Assert.IsNotNull(NewName.Problem("[E]", ""));
    }
}

[TestClass]
public class TransferNameTests
{
    private static Entry E(string name, bool dir = false) { var e = new Entry { IsDir = dir, Time = new DateTime(2026, 3, 5) }; e.Rename(name); return e; }
    private static (TransferName.Result? R, string? P) R(string text, params Entry[] items) => TransferName.Resolve(text, items, @"C:\work\Trips");

    [TestMethod] public void Defaults_to_the_names()
    {
        Assert.AreEqual("a.txt", TransferName.Default(new[] { E("a.txt") })); Assert.AreEqual("[Name].[E]", TransferName.Default(new[] { E("a.txt"), E("b") }));
        Assert.AreEqual((0, 1), TransferName.Selection(new[] { E("a.txt") })); Assert.AreEqual((0, 4), TransferName.Selection(new[] { E("Docs", true) }));
    }

    [TestMethod] public void The_last_part_is_the_name_the_rest_are_folders()
    {
        var (r, _) = R(@"Photos\2026\x.txt", E("a.txt")); CollectionAssert.AreEqual(new[] { @"Photos\2026" }, r!.Dirs); CollectionAssert.AreEqual(new[] { "x.txt" }, r.Names); Assert.AreEqual(@"Photos\2026\x.txt", r.Path(0));
        Assert.IsTrue(R("a.txt", E("a.txt")).R!.IsPlain(new[] { E("a.txt") })); Assert.IsFalse(R("b.txt", E("a.txt")).R!.IsPlain(new[] { E("a.txt") })); Assert.IsFalse(R(@"d\a.txt", E("a.txt")).R!.IsPlain(new[] { E("a.txt") }));
        CollectionAssert.AreEqual(new[] { "a.txt", "b" }, R(@"sub\", E("a.txt"), E("b")).R!.Names);      // nothing typed after the "\": the names stay
    }

    [TestMethod] public void Variables_make_names_per_item_and_folders_once()
    {
        CollectionAssert.AreEqual(new[] { "a 01.txt", "b 02" }, R("[Name] [C:2].[E]", E("a.txt"), E("b")).R!.Names);
        var (r, _) = R("Trips [D:yyyy]\\[Name].[E]", E("a.txt"), E("b.md")); CollectionAssert.AreEqual(new[] { "Trips 2026", "Trips 2026" }, r!.Dirs); CollectionAssert.AreEqual(new[] { "a.txt", "b.md" }, r.Names);
        CollectionAssert.AreEqual(new[] { "Trips" }, R("[F]\\x", E("a.txt")).R!.Dirs);      // the fixed folder's name
        Assert.AreEqual("2026-03-05", R("[D]", E("a.txt")).R!.Names[0]);      // the date of the item, as when renaming
    }

    [TestMethod] public void Every_item_is_the_reference_of_its_own_folder_and_name()
    {
        Entry D(string name, int day) { var e = E(name); e.Time = new DateTime(2026, 3, day); return e; }
        var (r, _) = R(@"[D:yyyyMMdd]\[Name] [C:2].[E]", D("a.txt", 5), D("b.txt", 7), D("c.txt", 5));
        CollectionAssert.AreEqual(new[] { "20260305", "20260307", "20260305" }, r!.Dirs); CollectionAssert.AreEqual(new[] { "a 01.txt", "b 02.txt", "c 03.txt" }, r.Names);
        Assert.AreEqual(@"20260307\b 02.txt", r.Path(1));
        Assert.AreEqual("\"2026-03-05\\x\" would be used twice", R(@"[D]\x", D("a.txt", 5), D("b.txt", 5)).P); Assert.IsNull(R(@"[D]\x", D("a.txt", 5), D("b.txt", 6)).P);      // the same name in other folders is fine
    }

    [TestMethod] public void Nothing_leads_out_of_the_fixed_folder()
    {
        foreach (var t in new[] { @"..\x", @"a\..\..\x", @"C:\x", "a?", "[D:dd/MM]", "", ".", @"a\." }) if (t.Length > 0) Assert.IsNotNull(R(t, E("a.txt")).P, t);
        Assert.AreEqual("Empty name", R("[E]", E("a")).P); Assert.AreEqual("\"x\" would be used twice", R("x", E("a.txt"), E("b.txt")).P);
    }

    [TestMethod] public void The_part_the_caret_is_in()
    {
        Assert.AreEqual((0, 3, false), TransferName.Segment(@"abc\def", 1)); Assert.AreEqual((4, 7, true), TransferName.Segment(@"abc\def", 5)); Assert.AreEqual((4, 4, true), TransferName.Segment(@"abc\", 4)); Assert.AreEqual((0, 0, true), TransferName.Segment("", 0));
        Assert.AreEqual((0, 3, false), TransferName.Segment(@"abc\def", 3)); Assert.AreEqual((4, 7, true), TransferName.Segment(@"abc\def", 4));
    }
}

[TestClass]
public class ViewportTests
{
    private int _count = 200, _rows = 20, _cursor; private readonly Viewport _v;
    public ViewportTests() => _v = new(() => _count, () => _rows, () => _cursor);

    [TestMethod]
    [DataRow(0, 0)] [DataRow(1000, 100)] [DataRow(1980, 197)] [DataRow(2000, 197)]
    public void A_place_is_marked_within_the_track(int pos, int y) => Assert.AreEqual(y, ScrollThumb.Mark(pos, 2000, 200, 3));

    [TestMethod] public void It_follows_the_cursor() { _cursor = 25; _v.Follow(); Assert.AreEqual(6, _v.Top); _cursor = 3; _v.Follow(); Assert.AreEqual(3, _v.Top); }

    [TestMethod] public void A_refresh_does_not_bring_back_a_cursor_that_was_scrolled_away()
    {
        _v.Scroll(50); _count = 201; _v.Keep(); Assert.AreEqual(50, _v.Top);
        _count = 40; _v.Keep(); Assert.AreEqual(20, _v.Top);
        _cursor = 21; _v.Follow(); _rows = 5; _v.Keep(); Assert.IsTrue(_v.Shows(21));      // in sight it stays in sight
    }

    [TestMethod] public void Small_turns_of_the_wheel_add_up()
    {
        for (int i = 0; i < 12; i++) _v.Wheel(-10, 3); Assert.AreEqual(3, _v.Top);
        _v.Wheel(-120, 3); Assert.AreEqual(6, _v.Top); _v.Wheel(120, 1); Assert.AreEqual(5, _v.Top); _v.Wheel(-120, -1); Assert.AreEqual(25, _v.Top); _v.Wheel(240, 3); Assert.AreEqual(19, _v.Top);
        _v.Wheel(-30, 3); _v.Wheel(120, 3); Assert.AreEqual(16, _v.Top);
    }

    [TestMethod] public void The_thumb_goes_from_end_to_end()
    {
        Assert.AreEqual((0, 40), _v.Thumb(400, 30)); _v.ScrollTo(999); Assert.AreEqual((360, 40), _v.Thumb(400, 30)); Assert.AreEqual(180, _v.Top);
        _v.Drag(180, -180, 400, 30); Assert.AreEqual(90, _v.Top); _count = 20; Assert.AreEqual((0, 0), _v.Thumb(400, 30)); _count = 0; Assert.AreEqual(0, _v.Top); _v.Wheel(-120, 3); Assert.AreEqual(0, _v.Top);
    }
}

[TestClass]
public class DiskTests
{
    private string _dir = "";
    [TestInitialize] public void Before() => _dir = Directory.CreateTempSubdirectory("twin-disk").FullName;
    [TestCleanup] public void After() => Directory.Delete(_dir, true);

    [TestMethod] public void A_folder_above_a_watched_one_can_be_renamed_when_the_watch_lets_go()
    {
        Directory.CreateDirectory(_dir + @"\a\b"); Directory.CreateDirectory(_dir + @"\other"); int told = 0;
        using var below = new FolderWatch(() => Interlocked.Increment(ref told)); using var other = new FolderWatch(() => { });
        below.Show(_dir + @"\a\b"); other.Show(_dir + @"\other");
        Assert.Throws<IOException>(() => Directory.Move(_dir + @"\a", _dir + @"\a2"));      // why this exists
        using (FolderWatch.LetGo(new[] { _dir + @"\a" })) { Assert.IsFalse(below.On); Assert.IsTrue(other.On); Directory.Move(_dir + @"\a", _dir + @"\a2"); }
        Assert.IsTrue(told > 0); Assert.IsFalse(below.On);      // its folder is gone
        below.Show(_dir + @"\a2\b"); using (FolderWatch.LetGo(new[] { _dir + @"\a" })) Assert.IsTrue(below.On);      // "a" is not above "a2"
        told = 0; using (FolderWatch.LetGo(new[] { _dir + @"\a2" })) using (FolderWatch.LetGo(new[] { _dir + @"\a2\b" })) { } Assert.IsTrue(below.On);
        File.WriteAllText(_dir + @"\a2\b\x", ""); for (int i = 0; i < 100 && told < 2; i++) Thread.Sleep(20); Assert.IsTrue(told >= 2);
    }

    [TestMethod] public void A_paused_watch_that_moves_on_starts_when_the_work_is_done()
    {
        Directory.CreateDirectory(_dir + @"\a"); Directory.CreateDirectory(_dir + @"\c"); using var w = new FolderWatch(() => { }); w.Show(_dir + @"\a");
        using (FolderWatch.LetGo(new[] { _dir })) { w.Show(_dir + @"\c"); Assert.IsFalse(w.On); } Assert.IsTrue(w.On);
        using (FolderWatch.LetGo(new[] { _dir })) w.Show(null); Assert.IsFalse(w.On);
    }

    [TestMethod] public void The_size_of_a_folder_does_not_follow_links()
    {
        Directory.CreateDirectory(_dir + @"\a\b"); File.WriteAllBytes(_dir + @"\a\b\x", new byte[1000]); File.WriteAllBytes(_dir + @"\a\y", new byte[10]);
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /j \"{_dir}\\a\\b\\back\" \"{_dir}\\a\"") { CreateNoWindow = true })!) p.WaitForExit();
        Assert.IsTrue(Directory.Exists(_dir + @"\a\b\back\b")); Assert.AreEqual(1010, FolderSize.Of(_dir + @"\a"));
        Directory.Delete(_dir + @"\a\b\back"); Assert.Throws<OperationCanceledException>(() => FolderSize.Of(_dir, new CancellationToken(true)));
    }

    [TestMethod] public void The_recycle_bin_takes_only_what_fits()
    {
        Directory.CreateDirectory(_dir + @"\d\e"); File.WriteAllBytes(_dir + @"\d\e\x", new byte[600]); File.WriteAllBytes(_dir + @"\y", new byte[500]);
        bool Takes(long room, params string[] names) => RecycleBin.Takes(names.Select(n => _dir + "\\" + n).ToList(), _ => room);
        Assert.IsTrue(Takes(600, "d")); Assert.IsFalse(Takes(599, "d")); Assert.IsFalse(Takes(1000, "d", "y")); Assert.IsTrue(Takes(1100, "d", "y")); Assert.IsFalse(Takes(0, "y")); Assert.IsFalse(Takes(1000, new string('n', 250)));
        Assert.IsFalse(RecycleBin.Takes(new[] { @"\\server\share\a.txt" }));
    }

    [TestMethod] public void A_drive_that_does_not_answer_does_not_hold_the_window()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        CollectionAssert.AreEqual(new[] { 2, -1, -2 }, Promptly.Ask(new[] { 1, 0, 5 }, i => { if (i == 5) Thread.Sleep(3000); return 2 / i; }, late: -2, failed: -1)); Assert.IsTrue(clock.ElapsedMilliseconds < 1500);
    }

    [TestMethod] public void A_failure_is_remembered_until_it_was_told()
    {
        var w = new RunningWork(); using (var t = w.Start("copying")) { Assert.IsTrue(w.Any); t.Failed("no"); t.Failed("later"); } Assert.IsFalse(w.Any); Assert.AreEqual("no", w.Problem); w.Forget(); Assert.IsNull(w.Problem);
    }

    [TestMethod] public void A_name_with_a_dot_at_the_end_is_not_the_one_without()
    {
        File.WriteAllText(_dir + @"\note", "good"); File.WriteAllText(@"\\?\" + _dir + @"\note.", "odd"); var odd = Native.Exact(_dir + @"\note.");
        Assert.AreEqual("odd", File.ReadAllText(odd)); Assert.AreEqual(_dir + @"\a.b\c d", Native.Exact(_dir + @"\a.b\c d")); Assert.AreEqual(@"\\?\UNC\s\x\a \b", Native.Exact(@"\\s\x\a \b"));
        foreach (int what in new[] { Native.FO_COPY, Native.FO_MOVE, Native.FO_DELETE }) Assert.ThrowsExactly<IOException>(() => Native.FileOp(0, what, new[] { _dir + @"\note", odd }, _dir + @"\x", recycle: what == Native.FO_DELETE));
        Assert.ThrowsExactly<IOException>(() => Native.FileOp(0, Native.FO_COPY, new[] { _dir + @"\note" }, Native.Exact(_dir + @"\d.")));
        Assert.AreEqual(0, ShellItems.Bind(new[] { odd }, ShellItems.Data, new Guid("0000010E-0000-0000-C000-000000000046")));
        PlaceOperations.Rename(new DiskPlace(), odd, false, "fine"); Assert.AreEqual("odd", File.ReadAllText(_dir + @"\fine")); Assert.AreEqual("good", File.ReadAllText(_dir + @"\note"));
        File.Move(_dir + @"\fine", odd); Assert.IsTrue(Native.FileOp(0, Native.FO_DELETE, new[] { odd }, null)); CollectionAssert.AreEqual(new[] { "note" }, Directory.GetFiles(_dir).Select(Path.GetFileName).ToArray());
    }

    [TestMethod] public void What_is_inside_a_chosen_folder_goes_with_it() =>
        CollectionAssert.AreEqual(new[] { @"C:\a", @"C:\ab\x", @"D:\a\b" }, CopyPlan.Outermost(new[] { @"C:\a", @"C:\a\b\c", @"C:\ab\x", @"c:\A\z\", @"D:\a\b" }));

    [TestMethod] public void Leaving_a_folder_with_an_odd_name_leads_back_to_normal_paths()
    {
        var odd = Native.Exact(@"C:\work\x."); Assert.AreEqual(@"\\?\C:\work\x.", PaneLocation.Of(odd).Path); Assert.AreEqual(@"C:\work", PaneLocation.Of(PaneLocation.ParentOf(odd)!).Path); Assert.AreEqual(@"C:\work\a.txt", Native.Exact(@"\\?\C:\work\a.txt")); Assert.AreEqual(@"\\srv\s\a", Native.Exact(@"\\?\UNC\srv\s\a"));
        CollectionAssert.AreEqual(new[] { "C:|C:\\", "work|C:\\work", "x.|\\\\?\\C:\\work\\x." }, PaneLocation.Of(odd).Crumbs().Select(c => c.Label + "|" + c.Path).ToArray());
        Assert.IsFalse(Native.Unusable(@"\\?\C:\work\a.txt")); StringAssert.Contains(Native.WhyUnusable(odd + @"\a.txt"), "\"x.\"");
    }

    [TestMethod] public void A_mask_may_hold_a_space()
    {
        var rx = PaneList.MaskRegex("my file*.txt; *.jpg,*.png"); Assert.IsTrue(rx.IsMatch("my file 1.txt")); Assert.IsFalse(rx.IsMatch("file9.txt")); Assert.IsTrue(rx.IsMatch("a.jpg")); Assert.IsTrue(rx.IsMatch("b c.PNG")); Assert.IsTrue(PaneList.MaskRegex("*.*").IsMatch("none"));
    }

    [TestMethod] public void A_program_blocked_by_Smart_App_Control_is_started_again_with_the_window_of_Windows()
    {
        List<bool> Starts(int error) { var tries = new List<bool>(); try { Native.AskWindowsWhenBlocked(ui => { tries.Add(ui); if (error != 0) throw new System.ComponentModel.Win32Exception(error); }); } catch (System.ComponentModel.Win32Exception ex) { Assert.AreEqual(error, ex.NativeErrorCode); } return tries; }
        foreach (var blocked in new[] { 4551, 4556, 4559, 4581 }) CollectionAssert.AreEqual(new[] { false, true }, Starts(blocked), blocked.ToString());
        foreach (var other in new[] { 0, 2, 1155, 1223, 4560 }) CollectionAssert.AreEqual(new[] { false }, Starts(other), other.ToString());      // (1223: cancelled by the user, never asked twice)
    }
    [TestMethod] public void Programs_and_scripts_are_not_opened_for_editing() { foreach (var f in new[] { "a.exe", "a.PY", "a.ps1", "a.bat", "a.msi" }) Assert.IsTrue(Native.Runs(f), f); foreach (var f in new[] { "a.txt", "a.docx", "a.png", "a" }) Assert.IsFalse(Native.Runs(f), f); }

    [TestMethod] public void A_web_page_and_its_folder_are_two_items()
    {
        void Page() { File.WriteAllText(_dir + @"\page.htm", "x"); Directory.CreateDirectory(_dir + @"\page_files"); File.WriteAllText(_dir + @"\page_files\i.png", "x"); } Directory.CreateDirectory(_dir + @"\to");
        Page(); Assert.IsTrue(Native.FileOp(0, Native.FO_DELETE, new[] { _dir + @"\page.htm" }, null, noConfirm: true)); Assert.IsTrue(File.Exists(_dir + @"\page_files\i.png")); Assert.IsFalse(File.Exists(_dir + @"\page.htm"));
        Page(); Assert.IsTrue(Native.FileOp(0, Native.FO_DELETE, new[] { _dir + @"\page_files" }, null, noConfirm: true)); Assert.IsTrue(File.Exists(_dir + @"\page.htm"));
        Page(); Assert.IsTrue(Native.FileOp(0, Native.FO_MOVE, new[] { _dir + @"\page.htm" }, _dir + @"\to", noConfirm: true)); Assert.IsTrue(Directory.Exists(_dir + @"\page_files"));
    }

    [TestMethod] public void One_that_is_gone_does_not_stop_the_others()
    {
        foreach (var n in new[] { "a", "b" }) File.WriteAllText(_dir + "\\" + n, n); Directory.CreateDirectory(_dir + @"\to"); var all = new[] { "a", "gone", "b" }.Select(n => _dir + "\\" + n).ToArray();
        StringAssert.Contains(Assert.ThrowsExactly<FileNotFoundException>(() => Native.FileOp(0, Native.FO_COPY, all, _dir + @"\to")).Message, "gone"); Assert.HasCount(2, Directory.GetFiles(_dir + @"\to"));
        Assert.ThrowsExactly<FileNotFoundException>(() => Native.FileOp(0, Native.FO_DELETE, all, null, noConfirm: true)); Assert.IsEmpty(Directory.GetFiles(_dir));
    }

    [TestMethod] public void A_whole_drive_is_never_deleted_or_moved() { foreach (var d in new[] { @"Q:\", "Q:", @"\\nobody\share" }) foreach (int f in new[] { Native.FO_DELETE, Native.FO_MOVE }) StringAssert.Contains(Assert.ThrowsExactly<IOException>(() => Native.FileOp(0, f, new[] { d }, _dir)).Message, "whole drive"); }
}
