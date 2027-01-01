namespace Twin.Tests;

[TestClass]
public class PlainListTests
{
    private static Entry E(string name, bool dir = false, long size = 0)
    {
        var e = new Entry { IsDir = dir, Size = size }; e.Rename(name); return e;
    }

    private static string Names(PaneList l) => string.Join(" ", l.Items.Select(x => x.Name));

    private static Entry T(string name, int day) { var e = E(name); e.Created = new DateTime(2026, 1, day); e.Time = new DateTime(2026, 2, 30 - day > 28 ? 1 : 30 - day); return e; }

    [TestMethod] public void Folders_then_texts_by_creation_newest_last_and_the_rest_is_put_aside()
    {
        var l = new PaneList { SortKey = "name", SortDesc = true };
        l.Show(new() { E("a.png"), T("a-new.txt", 9), E("d1", true), T("z-old.MD", 2), E("d2", true), E("b.zip") }, "a-new.txt");
        l.Filter = PlainFilter.Text;
        Assert.AreEqual("d2 d1 z-old.MD a-new.txt", Names(l));      // (the folders keep the chosen order)
        Assert.AreEqual("a-new.txt", l.Current!.Name);
        Assert.AreEqual(6, l.All.Count());
        l.Filter = null; l.SortDesc = false;
        l.Sort();
        Assert.AreEqual("d1 d2 a.png a-new.txt b.zip z-old.MD", Names(l));
    }

    [TestMethod] public void The_filter_is_that_of_the_item_it_begins_on_and_gives_way_to_one_that_is_looked_for()
    {
        foreach (var (e, want) in new[] { (E("a.md"), PlainFilter.Text), (E("a.TXT"), PlainFilter.Text), (E("a.jpg"), PlainFilter.Media), (E("a.mp4"), PlainFilter.Media), (E("a.zip"), PlainFilter.All), (E("d.txt", true), PlainFilter.All), (new Entry { IsUp = true, IsDir = true, Name = ".." }, PlainFilter.All) })
            Assert.AreEqual(want, PlainList.For(e), e.Name);
        Assert.AreEqual(PlainFilter.All, PlainList.For(null));
        var l = new PaneList { SortKey = "name", Adds = true, Filter = PlainFilter.Media };
        l.Show(new() { T("a.png", 9), E("d", true), T("b.mp4", 2), T("c.txt", 3), E("z.zip") }, null);
        Assert.AreEqual("d b.mp4 a.png", Names(l), "by creation, no offer of a text"); Assert.AreEqual(4, l.Rows.Count);
        l.Filter = PlainFilter.All; Assert.AreEqual("d a.png b.mp4 c.txt z.zip", Names(l)); Assert.AreEqual(5, l.Rows.Count, "no months");
        l.Filter = PlainFilter.Media; Assert.IsTrue(l.Reveal("a.png")); Assert.AreEqual(PlainFilter.Media, l.Filter);
        Assert.IsTrue(l.Reveal("c.txt")); Assert.AreEqual(PlainFilter.Text, l.Filter); Assert.AreEqual("c.txt", l.Current!.Name);
        Assert.IsFalse(l.Reveal("none")); Assert.AreEqual(PlainFilter.Text, l.Filter);
    }

    [TestMethod] public void Tiles_by_date_go_by_the_day_taken_under_their_months_but_not_duplicates()
    {
        Entry M(string name, int taken, int changed) { var e = E(name); e.Taken = new DateTime(2020, taken, 5); e.Time = new DateTime(2021, changed, 1); return e; }
        var l = new PaneList { SortKey = "date" };
        l.Show(new() { M("a.jpg", 3, 1), M("b.jpg", 1, 2), M("c.jpg", 3, 3), M("t.txt", 1, 1) }, "b.jpg");
        Assert.AreEqual("a.jpg t.txt b.jpg c.jpg", Names(l), "a list: by the last change"); Assert.IsNull(l.Months);
        l.Pictures = true; Assert.AreEqual("b.jpg a.jpg c.jpg", Names(l)); Assert.AreEqual("b.jpg", l.Current!.Name);
        string Month(int m) => CreatedDate.Month(new DateTime(2020, m, 1), DateTime.Today);
        CollectionAssert.AreEqual(new[] { (0, Month(1)), (1, Month(3)) }, l.Months);
        l.SortDesc = true; l.Sort(); Assert.AreEqual("a.jpg c.jpg b.jpg", Names(l)); CollectionAssert.AreEqual(new[] { (0, Month(3)), (2, Month(1)) }, l.Months);
        l.SortKey = "name"; l.Sort(); Assert.IsNull(l.Months);
        foreach (var e in l.All) e.Group = 1;
        (l.SortKey, l.SortDesc) = ("date", false); l.Sort(); Assert.IsNull(l.Months); Assert.AreEqual("a.jpg t.txt b.jpg c.jpg", Names(l));
    }

    [TestMethod] public void Where_a_text_can_be_made_it_is_offered_at_the_bottom()
    {
        var l = new PaneList { Adds = true, Filter = PlainFilter.Text };
        l.Show(new() { E("d", true), E("c.png") }, null);
        Assert.AreEqual(2, l.Items.Count);
        var add = l.Items[1];
        Assert.IsTrue(add.IsAdd);
        Assert.IsFalse(PaneList.Selectable(add));
        Assert.AreEqual((0L, 0, 1), l.Summary(false));
        Assert.IsTrue(l.Offers); Assert.AreEqual(1, l.Rows.Count);   // a button, no row
        l.Cursor = 1;
        l.Renew(new() { E("d", true), E("n.txt") });
        Assert.AreEqual("n.txt", l.Items[1].Name);
        Assert.IsTrue(l.Current!.IsAdd);                             // the cursor stays on it
        l.Filter = null;
        Assert.AreEqual("d n.txt", Names(l));
    }

    [TestMethod] public void A_refresh_or_another_place_brings_nothing_back_from_before()
    {
        var l = new PaneList { Filter = PlainFilter.Text };
        l.Show(new() { E("a.png"), E("a.txt") }, null);
        l.Remove(l.All.Single(e => e.Name == "a.png"));
        Assert.AreEqual(1, l.All.Count(), "taken away while it was aside");
        l.Renew(new() { E("a.txt") });
        Assert.AreEqual(1, l.All.Count());
        l.Show(new() { E("b.png") }, null);
        l.Filter = null;
        Assert.AreEqual("b.png", Names(l));
    }

    [TestMethod] public void Search_results_are_shown_as_a_folder_is_without_the_offer_and_come_back_whole()
    {
        var l = new PaneList { Filter = PlainFilter.Text, Adds = true, Best = (a, b) => string.CompareOrdinal(a.Name, b.Name) };
        l.Show(new(), null);
        l.Arrive(hits => hits.AddRange([E("p.png"), T("b.txt", 9)]));
        l.Arrive(hits => hits.AddRange([T("c.txt", 2), T("a.txt", 5), E("d", true)]));
        Assert.AreEqual("d c.txt a.txt b.txt", Names(l));
        Assert.AreEqual(5, l.Rows.Count, "one month above its texts");
        Assert.AreEqual(0, l.Cursor, "nobody has moved it"); l.FocusBest(); Assert.AreEqual("a.txt", l.Current!.Name);
        l.Arrive(hits => hits.Add(T("0.txt", 1))); Assert.AreEqual("a.txt", l.Current!.Name, "it stays on its text");
        l.Drop(hits => hits.RemoveAll(e => e.Name is "p.png" or "0.txt")); Assert.AreEqual(4, l.All.Count());
        l.Arrive(hits => hits.Add(E("p.png")));
        l.Filter = null;
        Assert.AreEqual("a.txt b.txt c.txt d p.png", Names(l));
        l.FocusBest(); Assert.AreEqual(0, l.Cursor);
    }

    [TestMethod] public void Each_month_has_its_name_above_its_texts_and_the_offer_has_no_row()
    {
        Entry M(string name, int year, int month, int day) { var e = E(name); e.Created = new DateTime(year, month, day); return e; }
        var l = new PaneList { Filter = PlainFilter.Text, Adds = true };
        l.Show(new() { M("d.txt", 2026, 12, 1), E("dir", true), M("b.txt", 2026, 11, 2), M("a.txt", 2025, 11, 30), M("c.txt", 2026, 11, 30) }, null);
        var today = new DateTime(2026, 12, 29); var map = new RowMap(l.Items, today);
        var rows = Enumerable.Range(0, map.Count).Select(r => map.ItemAt(r) is var i and >= 0 ? l.Items[i].Name : map.HeadingAt(r));
        var month = (int y, int m) => CreatedDate.Month(new DateTime(y, m, 1), today);
        CollectionAssert.AreEqual(new[] { "dir", month(2025, 11), "a.txt", month(2026, 11), "b.txt", "c.txt", month(2026, 12), "d.txt" }, rows.ToArray(), "the offer has no row");
        Assert.IsTrue(l.Offers); Assert.AreEqual(map.Count, map.RowOf(5)); Assert.AreEqual(6, map.ItemAt(map.Count), "below the last one there is nothing");
        for (int i = 0; i < l.Items.Count - 1; i++) Assert.AreEqual(i, map.ItemAt(map.RowOf(i)));
        // a page is counted in rows; from a heading to the item on the near side of it, always at least one on
        Assert.AreEqual(3, map.Paged(1, 3)); Assert.AreEqual(3, map.Paged(1, 4)); Assert.AreEqual(2, map.Paged(1, 1));
        Assert.AreEqual(4, map.Paged(5, -2)); Assert.AreEqual(2, map.Paged(4, -4)); Assert.AreEqual(0, map.Paged(1, -9));
        Assert.IsTrue(map.Paged(4, 9) >= 5);
    }

    [TestMethod] public void A_month_has_its_year_only_from_12_months_back()
    {
        var today = new DateTime(2026, 12, 29); string Of(int y, int m) => CreatedDate.Month(new DateTime(y, m, 31), today);
        Assert.AreEqual(new DateTime(2026, 12, 1).ToString("MMMM"), Of(2026, 12)); Assert.AreEqual(new DateTime(2026, 1, 1).ToString("MMMM"), Of(2026, 1));
        Assert.AreEqual(new DateTime(2025, 12, 1).ToString("MMMM yyyy"), Of(2025, 12));
        Assert.AreEqual(new DateTime(2027, 1, 1).ToString("MMMM yyyy"), Of(2027, 1), "a date to come");
    }

    [TestMethod] public void The_view_going_up_to_the_first_text_of_a_month_shows_the_month()
    {
        int cursor = 9; var v = new Viewport(() => 20, () => 5, () => cursor, () => cursor == 4 ? 1 : 0);
        v.Follow(); cursor = 4; v.Follow();
        Assert.AreEqual(3, v.Top);
        v.ScrollTo(2); v.Follow(); Assert.AreEqual(2, v.Top, "a row that is seen stays where it is");
        v.ScrollTo(4); v.Keep(); Assert.AreEqual(4, v.Top, "scrolled under the month: a refresh leaves the view alone");
        v.Follow(); Assert.AreEqual(3, v.Top, "under the month it is not seen");
    }

    [TestMethod] public void The_month_of_the_first_row_stays_on_top_when_its_own_row_is_out_of_sight()
    {
        var l = new PaneList { Filter = PlainFilter.Text, Adds = true };
        Entry M(string name, int month, int day) { var e = E(name); e.Created = new DateTime(2026, month, day); return e; }
        l.Show(new() { E("dir", true), M("a.txt", 11, 1), M("b.txt", 11, 2), M("c.txt", 12, 1) }, null);
        var today = new DateTime(2026, 12, 29); var map = new RowMap(l.Items, today);
        string nov = CreatedDate.Month(new DateTime(2026, 11, 1), today), dec = CreatedDate.Month(today, today);
        // dir, November, a, b, December, c
        CollectionAssert.AreEqual(new[] { "", "", nov, nov, "", dec }, Enumerable.Range(0, map.Count).Select(map.PinnedAt).ToArray());
        CollectionAssert.AreEqual(new[] { 0, 1, 1, 1, 1 }, Enumerable.Range(0, l.Items.Count).Select(map.Above).ToArray());
        Assert.AreEqual("", new RowMap(l.Items, null).PinnedAt(3));
    }

    [TestMethod] public void In_another_list_or_with_folders_only_rows_are_items()
    {
        Assert.AreEqual(2, new RowMap(new() { E("d", true), E("a.txt") }, null).Count);
        Assert.AreEqual(2, new RowMap(new() { E("d", true), E("e", true) }, DateTime.Today).Count);
    }
}
