namespace Twin.Tests;

// The groups of duplicate files: how they are asked for, ordered, marked, and when they drop out.
[TestClass]
public sealed class DuplicatesTests
{
    private static readonly DateTime Day = new(2020, 1, 1);
    private static Entry E(string name, int group, long size = 10, int created = 0, int changed = 0, string folder = "")
    { var e = new Entry { Group = group, Size = size, Created = Day.AddDays(created), Time = Day.AddDays(changed), Folder = folder }; e.Rename(name); return e; }
    private static string Names(IEnumerable<Entry> l) => string.Join(" ", l.Select(e => e.Name));

    [TestMethod] public void The_word_asks_for_them_unless_the_contents_are_searched()
    {
        Assert.IsTrue(new SearchQuery("x", "duplicates:").Duplicates); Assert.IsTrue(new SearchQuery("x", "Duplicates: *.jpg").Duplicates); Assert.IsFalse(new SearchQuery("x", "duplicates").Duplicates);
        Assert.IsFalse(new SearchQuery("x", "duplicates:", Content: true).Duplicates); Assert.IsTrue(new SearchQuery("x", "duplicates:", Content: true, Names: true).Duplicates, "a narrow panel looks for both");
        Assert.AreEqual("*.jpg", Duplicates.Names("Duplicates: *.jpg ")); Assert.IsFalse(AddressText.IsPath("duplicates: *.jpg")); Assert.IsTrue(AddressText.IsPath("c:"));
        Assert.AreEqual(@"Duplicate files in C:\x", new SearchQuery(@"C:\x", "duplicates:").Title);
    }

    [TestMethod] public void The_most_to_free_comes_first_and_the_oldest_of_a_group()
    {
        var l = new List<Entry> { E("s1", 1, 10), E("s2", 1, 10), E("b2", 2, 60, 5, 5), E("b1", 2, 60, 9, 1), E("t1", 3, 40), E("t2", 3, 40), E("t3", 3, 40) };
        Duplicates.Arrange(l, own: true);
        Assert.AreEqual("t1 t2 t3 b1 b2 s1 s2", Names(l), "3 x 40 leaves 80, 2 x 60 leaves 60");
    }

    [TestMethod] public void Groups_stay_together_in_every_order_of_the_list()
    {
        var list = new PaneList { Best = (_, _) => 0 };
        list.Show([E("a.jpg", 1, 10, changed: 3), E("z.png", 1, 10, changed: 1), E("m.txt", 2, 99, changed: 2), E("b.txt", 2, 99, changed: 4)], null);
        foreach (var key in new[] { "name", "ext", "date", "size" })
            foreach (bool down in new[] { false, true })
            {
                (list.SortKey, list.SortDesc) = (key, down); list.Sort();
                Assert.AreEqual(1, Enumerable.Range(1, 3).Count(i => list.Items[i].Group != list.Items[i - 1].Group), key + down);
            }
        (list.SortKey, list.SortDesc) = ("date", false); list.Sort(); Assert.AreEqual("z.png a.jpg m.txt b.txt", Names(list.Items));
        list.Pictures = true; Assert.HasCount(4, list.Items, "tiles show duplicates of every kind");
    }

    [TestMethod] public void All_but_the_oldest_are_extra()
    {
        // (the earlier of created and changed: "old" was copied lately, but keeps the time of its change)
        Entry old = E("old", 1, created: 9, changed: 1), mid = E("mid", 1, created: 5, changed: 5), late = E("late", 1, created: 7, changed: 8), p = E("photo.jpg", 2), p1 = E("photo (1).jpg", 2);
        Assert.AreEqual("late mid photo (1).jpg", string.Join(" ", Duplicates.Extra([late, p1, old, mid, p], _ => true).Select(e => e.Name).Order()));
    }

    [TestMethod] public void An_existing_copy_of_each_group_always_stays_unmarked()
    {
        var files = Enumerable.Range(0, 4).Select(i => E("f" + i, 1, created: i, changed: i)).ToList();
        for (int there = 0; there < 16; there++)      // every combination of files that are still there
        {
            bool There(Entry e) => (there >> files.IndexOf(e) & 1) != 0;
            var extra = Duplicates.Extra(files, There); int left = files.Count(There);
            Assert.IsTrue(extra.All(There), "one that is gone or has changed is not marked"); Assert.HasCount(Math.Max(0, left - 1), extra);
        }
    }

    [TestMethod] public void Marking_the_extra_copies_replaces_the_marks_and_spares_a_group_that_would_lose_all()
    {
        Entry a = E("a", 1), b = E("b", 1), c = E("c", 2), d = E("d", 2);
        var list = new PaneList(); list.Show([a, b, c, d], null); a.Sel = true;
        list.MarkExtra([b, c, d]);      // (the copy of c and d that was to stay has gone meanwhile)
        Assert.AreEqual("b", Names(list.Marked));
    }

    [TestMethod] public void Of_the_same_age_the_shorter_name_stays_then_the_shorter_path()
    {
        var l = new List<Entry> { E("ab", 1), E("a", 1, folder: "a long one"), E("a", 1, folder: "short") };
        Duplicates.Arrange(l, own: true); Assert.AreEqual(@"short\a|a long one\a|ab", string.Join("|", l.Select(PaneList.Key)));
    }

    [TestMethod] public void A_copy_of_what_is_deleted_always_stays_on_the_disk()
    {
        Entry a = E("a", 1), b = E("b", 1), c = E("c", 2), d = E("d", 2), x = E("x", 3), y = E("y", 3), z = E("z", 3);
        Entry[] all = [a, b, c, d, x, y, z];
        Assert.AreEqual("", Names(Duplicates.Deletable(all, all, _ => true)), "everything marked by hand");
        Assert.AreEqual("b x", Names(Duplicates.Deletable(all, [b, c, d, x, y], e => e != y)), "all of a group; one that has changed");
        Assert.AreEqual("", Names(Duplicates.Deletable(all, [b], e => e != a)), "the one to stay has gone");
    }

    [TestMethod] public void A_file_without_a_copy_drops_out()
    {
        Entry a = E("a", 1), c = E("c", 2), d = E("d", 2);
        Assert.AreEqual("a", Names(Duplicates.Lone([a, c, d])));
    }

    [TestMethod] public void The_status_line_counts_groups_and_says_what_was_left_out()
    {
        Entry a = E("a", 1, 1024), b = E("b", 1, 1024), c = E("c", 1, 1024); Entry[] l = [a, b, c];
        string kb2 = Native.FormatSize(2048);
        Assert.AreEqual($"1 group of 3 files · {kb2} in extra copies · Ctrl+Shift+D marks them", Duplicates.Status(l, null, 0, 0));
        Assert.AreEqual("No duplicate files · 1 online-only file skipped · 2 files could not be read", Duplicates.Status([], null, 1, 2));
        Assert.AreEqual("Comparing… 5 %", Duplicates.Status([], "Comparing… 5 %", 0, 0));
        b.Sel = c.Sel = true; Assert.AreEqual($"2 of 3 files marked · {kb2} · 1 group", Duplicates.Status(l, null, 0, 0));
    }
}
