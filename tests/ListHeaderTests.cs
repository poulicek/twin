namespace Twin.Tests;

// The row with the column titles or the sorting of the tiles: only where there is something to choose from and room for it.
[TestClass]
public class ListHeaderTests
{
    [TestMethod] public void A_list_with_only_names_has_no_header()
    {
        Assert.IsFalse(ListHeader.Shown(tiles: false, nameOnly: true, width: 300, sorting: 260));
        Assert.IsTrue(ListHeader.Shown(tiles: false, nameOnly: false, width: 400, sorting: 260));
    }

    [TestMethod] public void The_tiles_have_it_while_the_whole_sorting_fits()      // (whatever a list would do at that width)
    {
        Assert.IsTrue(ListHeader.Shown(tiles: true, nameOnly: true, width: 260, sorting: 260));
        Assert.IsFalse(ListHeader.Shown(tiles: true, nameOnly: true, width: 259, sorting: 260));
    }
}
