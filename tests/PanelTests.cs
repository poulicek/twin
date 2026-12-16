namespace Twin.Tests;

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
}
