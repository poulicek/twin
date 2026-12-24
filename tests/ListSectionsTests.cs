namespace Twin.Tests;

[TestClass]
public class ListSectionsTests
{
    private static Entry E(string name, bool dir = false, long size = 0)
    {
        var e = new Entry { IsDir = dir, Size = size }; e.Rename(name); return e;
    }

    private static string Names(PaneList l) => string.Join(" ", l.Items.Select(x => x.Name));

    [TestMethod] public void Folders_then_texts_then_the_rest_each_in_the_chosen_order()
    {
        var l = new PaneList { SortKey = "size" };
        l.Show(new() { E("a.png", size: 1), E("big.txt", size: 9), E("z", true), E("note.MD", size: 2), E("b.zip", size: 0) }, "a.png");
        l.Sections = true;
        Assert.AreEqual("z note.MD big.txt b.zip a.png", Names(l));
        Assert.AreEqual("a.png", l.Current!.Name);
        l.SortDesc = true; l.Sort();
        Assert.AreEqual("z big.txt note.MD a.png b.zip", Names(l));
        l.SortDesc = false; l.Sections = false;
        Assert.AreEqual("z b.zip a.png note.MD big.txt", Names(l));
    }

    [TestMethod] public void An_empty_row_parts_two_sections()
    {
        var map = new RowMap(new() { E("d", true), E("a.txt"), E("b.txt"), E("c.png") }, true);
        Assert.AreEqual(6, map.Count);
        CollectionAssert.AreEqual(new[] { 0, 2, 3, 5 }, Enumerable.Range(0, 4).Select(map.RowOf).ToArray());
        CollectionAssert.AreEqual(new[] { 0, -1, 1, 2, -1, 3, 4 }, Enumerable.Range(0, 7).Select(map.ItemAt).ToArray());
    }

    [TestMethod] public void Without_sections_or_with_one_rows_are_items()
    {
        Assert.AreEqual(2, new RowMap(new() { E("d", true), E("a.txt") }, false).Count);
        Assert.AreEqual(2, new RowMap(new() { E("a.txt"), E("b.md") }, true).Count);
    }
}
