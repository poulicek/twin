namespace Twin.Tests;

[TestClass]
public class ListSectionsTests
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
        l.Sections = true;
        Assert.AreEqual("d2 d1 z-old.MD a-new.txt", Names(l));      // (the folders keep the chosen order)
        Assert.AreEqual("a-new.txt", l.Current!.Name);
        Assert.AreEqual(6, l.All.Count());
        l.Sections = false; l.SortDesc = false;
        l.Sort();
        Assert.AreEqual("d1 d2 a.png a-new.txt b.zip z-old.MD", Names(l));
    }

    [TestMethod] public void Where_a_text_can_be_made_it_is_offered_at_the_bottom()
    {
        var l = new PaneList { Adds = true, Sections = true };
        l.Show(new() { E("d", true), E("c.png") }, null);
        Assert.AreEqual(2, l.Items.Count);
        var add = l.Items[1];
        Assert.IsTrue(add.IsAdd);
        Assert.IsFalse(PaneList.Selectable(add));
        Assert.AreEqual((0L, 0, 1), l.Summary(false));
        Assert.AreEqual(2, l.Rows.Count);                            // right under the folders
        l.Cursor = 1;
        l.Renew(new() { E("d", true), E("n.txt") });
        Assert.AreEqual("n.txt", l.Items[1].Name);
        Assert.IsTrue(l.Current!.IsAdd);                             // the cursor stays on it
        l.Sections = false;
        Assert.AreEqual("d n.txt", Names(l));
    }

    [TestMethod] public void A_refresh_or_another_place_brings_nothing_back_from_before()
    {
        var l = new PaneList { Sections = true };
        l.Show(new() { E("a.png"), E("a.txt") }, null);
        l.Remove(l.All.Single(e => e.Name == "a.png"));
        Assert.AreEqual(1, l.All.Count(), "taken away while it was aside");
        l.Renew(new() { E("a.txt") });
        Assert.AreEqual(1, l.All.Count());
        l.Show(new() { E("b.png") }, null);
        l.Sections = false;
        Assert.AreEqual("b.png", Names(l));
    }

    [TestMethod] public void Search_results_keep_every_hit()
    {
        var l = new PaneList { Sections = true, Adds = true, Best = (a, b) => 0 };
        l.Show(new() { E("a.png"), E("a.txt") }, null);
        Assert.AreEqual("a.txt a.png", Names(l));
    }

    [TestMethod] public void An_empty_row_parts_the_rest_of_search_results_from_the_texts_and_nothing_parts_the_folders()
    {
        var map = new RowMap(new() { E("d", true), E("a.txt"), E("b.txt"), E("c.png") }, true);
        Assert.AreEqual(5, map.Count);
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 4 }, Enumerable.Range(0, 4).Select(map.RowOf).ToArray());
        CollectionAssert.AreEqual(new[] { 0, 1, 2, -1, 3, 4 }, Enumerable.Range(0, 6).Select(map.ItemAt).ToArray());
        Assert.AreEqual(2, new RowMap(new() { E("d", true), E("c.png") }, true).Count);
    }

    [TestMethod] public void Without_sections_or_with_one_rows_are_items()
    {
        Assert.AreEqual(2, new RowMap(new() { E("d", true), E("a.txt") }, false).Count);
        Assert.AreEqual(2, new RowMap(new() { E("a.txt"), E("b.md") }, true).Count);
    }
}
