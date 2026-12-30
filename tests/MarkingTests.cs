namespace Twin.Tests;

// Marking in a list: what the keys and the folder comparison mark, without a window.
[TestClass]
public class MarkingTests
{
    private static Entry F(string name, long size = 10, int day = 1) { var e = new Entry { Size = size, Time = new DateTime(2026, 1, day) }; e.Rename(name); return e; }
    private static Entry D(string name) { var e = new Entry { IsDir = true }; e.Rename(name); return e; }
    private static Entry Up() => new() { IsUp = true, IsDir = true, Name = "..", Stem = ".." };

    private static PaneList List(params Entry[] items) { var l = new PaneList(); l.Show(items.ToList(), null); return l; }
    private static string Marks(PaneList l) => string.Concat(l.Items.Select(e => e.Sel ? "x" : "."));

    [TestMethod] public void Shift_moves_mark_what_is_passed_over_and_unmark_when_starting_on_a_marked_item()
    {
        var l = List(Up(), F("a.txt"), F("b.txt"), F("c.txt"), F("d.txt"));
        l.Cursor = 1; l.ShiftMark(3, inclusive: false);
        Assert.AreEqual(".xx..", Marks(l)); Assert.AreEqual(3, l.Cursor);
        l.Cursor = 1; l.ShiftMark(4, inclusive: true);
        Assert.AreEqual(".....", Marks(l));      // (started on a marked item: unmarks)
        l.Cursor = 4; l.ShiftMark(0, inclusive: true);
        Assert.AreEqual(".xxxx", Marks(l));      // (".." is never marked)
        l.ShiftMark(99, true); Assert.AreEqual(4, l.Cursor);
    }

    [TestMethod] public void The_same_ending_or_name_marks_files_only()
    {
        var l = List(D("x.txt"), F("a.txt"), F("b.TXT"), F("a.md"));
        string Names() => string.Join(",", l.Marked.Select(e => e.Name).Order());
        l.Focus("a.txt"); l.MarkSame(true, nameOnly: false); Assert.AreEqual("a.txt,b.TXT", Names());
        l.MarkAll(false); l.MarkSame(true, nameOnly: true); Assert.AreEqual("a.md,a.txt", Names());
        l.Focus("x.txt"); l.MarkAll(false); l.MarkSame(true, false); Assert.AreEqual("....", Marks(l));      // (on a folder: nothing)
    }

    [TestMethod] public void A_mask_marks_and_unmarks_matching_files_and_leaves_the_rest()
    {
        var l = List(D("pics.jpg"), F("a.jpg"), F("b.png"), F("c.txt"));
        l.Items[3].Sel = true;
        l.MarkMatching(PaneList.MaskRegex("*.jpg; *.png"), true); Assert.AreEqual(".xxx", Marks(l));
        l.MarkMatching(PaneList.MaskRegex("*.png"), false); Assert.AreEqual(".x.x", Marks(l));
    }

    [TestMethod] public void Invert_and_all_skip_what_cannot_be_marked()
    {
        var l = List(Up(), D("d"), F("a"));
        l.Items[2].Sel = true; l.Invert(); Assert.AreEqual(".x.", Marks(l));
        l.MarkAll(true); Assert.AreEqual(".xx", Marks(l));
    }

    [TestMethod] public void Tiles_hide_the_rest_which_stays_part_of_the_place_and_comes_back()
    {
        var l = List(Up(), D("docs"), F("a.jpg"), F("b.txt"), F("c.mp4"));
        l.MarkAll(true); l.Focus("b.txt"); l.Pictures = true;
        string Shown() => string.Join(",", l.Items.Select(e => e.Name + (e.Sel ? "*" : "")));
        Assert.AreEqual("a.jpg*,c.mp4*", Shown());      // (nothing marked is worked on unseen)
        Assert.AreEqual("..,a.jpg,b.txt,c.mp4,docs", string.Join(",", l.All.Select(e => e.Name).Order(StringComparer.Ordinal)));
        l.Renew(new() { Up(), F("a.jpg"), F("new.png"), F("b.txt") });      // read again while the tiles are shown
        Assert.AreEqual("a.jpg*,new.png", Shown());
        l.Arrive(x => { x.Add(F("d.txt")); x.Add(F("0.jpg")); });      // hits of a search
        Assert.AreEqual("0.jpg,a.jpg*,new.png", Shown());
        l.Pictures = false; Assert.AreEqual("..,0.jpg,a.jpg*,b.txt,d.txt,new.png", Shown());
    }

    [TestMethod] public void Files_are_inverted_and_a_rubber_band_adds_to_what_was_marked_before()
    {
        var l = List(Up(), D("d"), F("a"), F("b"), F("c"));
        l.Items[2].Sel = true; l.InvertFiles(); Assert.AreEqual("...xx", Marks(l));
        l.MarkBand(new HashSet<string> { "c" }, i => i < 3); Assert.AreEqual(".xx.x", Marks(l));      // (".." never)
    }

    [TestMethod] public void The_next_marked_item_in_each_direction()
    {
        var l = List(F("a"), F("b"), F("c"), F("d"), F("e"));
        l.Items[1].Sel = l.Items[3].Sel = true; l.Cursor = 2;
        Assert.AreEqual(3, l.NextMarked(1, false)); Assert.AreEqual(1, l.NextMarked(-1, false));
        l.Cursor = 3; Assert.AreEqual(-1, l.NextMarked(1, false));
        Assert.AreEqual(3, l.NextMarked(1, true)); Assert.AreEqual(1, l.NextMarked(-1, true));
    }

    [TestMethod] public void The_summary_counts_files_and_folders_with_known_sizes()
    {
        var d = D("d"); d.DirSize = 100; var u = D("u");
        var l = List(Up(), d, u, F("a", 5), F("b", 7));
        Assert.AreEqual((112L, 2, 2), l.Summary(false));
        l.Items[3].Sel = true; Assert.AreEqual((5L, 1, 0), l.Summary(true));
    }

    [TestMethod] public void Comparing_folders_marks_files_missing_newer_or_of_another_size_in_the_other()
    {
        var left = List(F("same.txt"), F("newer.txt", day: 5), F("bigger.txt", 20), F("only.txt"), F("OLDER.txt", day: 1), D("dir"));
        var right = List(F("same.txt"), F("newer.txt", day: 1), F("bigger.txt", 10), F("older.txt", day: 5), D("dir"));
        left.MarkFiles(PaneList.DiffersFrom(right.Items));
        CollectionAssert.AreEquivalent(new[] { "bigger.txt", "newer.txt", "only.txt" }, left.Marked.Select(e => e.Name).ToList());      // (older there: not marked; folders: never)
    }

    [TestMethod] public void A_renamed_item_keeps_its_mark_takes_its_hits_along_and_the_list_says_that_it_changed()
    {
        var dir = D("old"); dir.Folder = @"C:\x"; var inside = F("a.txt"); inside.Folder = @"C:\x\OLD\deep"; var beside = F("b.txt"); beside.Folder = @"C:\x\older";
        var l = List(Up(), dir, inside, beside); dir.Sel = true;
        int said = 0; l.Changed += () => said++;
        l.Rename(dir, "new");
        Assert.AreEqual(@"C:\x\new\deep", inside.Folder); Assert.AreEqual(@"C:\x\older", beside.Folder); Assert.IsTrue(dir.Sel); Assert.AreEqual(1, said);
        CollectionAssert.AreEquivalent(new[] { "new", "b.txt" }, l.Names(but: inside).ToList());
        l.Keep(_ => { }); Assert.AreEqual(1, said, "nothing came, nothing went");
        l.Keep(x => x.Remove(beside)); l.Renew([dir, inside]); l.Sort(); l.Clear(); Assert.AreEqual(5, said);
    }
}
