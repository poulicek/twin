namespace Twin.Tests;

[TestClass]
public class MediaBrowseTests
{
    private static Entry E(string name, bool dir = false) { var e = new Entry { IsDir = dir }; e.Rename(name); return e; }
    private static string Names(PaneList l) => string.Join(" ", l.Items.Select(x => x.Name));
    private static List<Entry> Some() => new() { E("b.png"), E("d2", true), E("a.txt"), E("v.mp4"), E("d1", true) };

    [TestMethod] public void The_list_beside_tiles_shows_folders_and_beside_a_picture_the_pictures_and_videos_too()
    {
        var l = new PaneList(); l.Show(Some(), null);
        l.Beside = Beside.Folders; Assert.AreEqual("d1 d2", Names(l)); Assert.AreEqual(5, l.All.Count());
        l.Beside = Beside.Media; Assert.AreEqual("d1 d2 b.png v.mp4", Names(l));
        l.Renew(Some()); Assert.AreEqual("d1 d2 b.png v.mp4", Names(l), "read again");
        l.Beside = Beside.All; Assert.AreEqual("d1 d2 a.txt b.png v.mp4", Names(l));
        Assert.IsFalse(MediaBrowse.PutAside(new Entry { IsNew = true, Name = "x" }, Beside.Folders), "being named");
    }

    [TestMethod] public void Files_keep_their_marks_from_one_list_to_the_other()
    {
        var tiles = new PaneList { Pictures = true }; tiles.Show(Some(), null); tiles.Items[1].Sel = true;      // v.mp4
        var list = new PaneList { Beside = Beside.Media }; list.Show(Some(), null); list.Items[0].Sel = true;      // a folder
        list.TakeMarks(tiles);
        Assert.AreEqual("d1 v.mp4", string.Join(" ", list.Marked.Select(x => x.Name)));
        list.Items[3].Sel = false; list.Items[2].Sel = true;
        tiles.TakeMarks(list);
        Assert.AreEqual("b.png", string.Join(" ", tiles.Marked.Select(x => x.Name)));
    }

    [TestMethod]
    [DataRow("Commanded", false, true, true, true)]
    [DataRow("Unenlarged", true, true, false, false)]
    [DataRow("Resized", false, true, false, true)]      // dragged until the list is narrow
    [DataRow("Resized", true, false, false, false)]     // and wide again
    [DataRow("Resized", true, true, false, true)]
    [DataRow("Resized", false, true, true, false)]      // ended while the list was narrow: it does not come back by itself
    [DataRow("Selected", true, true, false, true)]
    public void When_it_is_Media(string cause, bool on, bool narrow, bool ended, bool then)
        => Assert.AreEqual(then, MediaBrowse.After(Enum.Parse<NotesCause>(cause), on, narrow, ended));

    [TestMethod] public void Nothing_is_copied_to_a_covered_panel_and_enlarged_tiles_have_no_search()
    {
        var at = PaneLocation.Of(@"C:\a"); var s = new Situation(at, false, new[] { E("b.png") }, null, new Situation(PaneLocation.Of(@"C:\b"), false, Array.Empty<Entry>(), null));
        foreach (var c in new[] { Cmd.Copy, Cmd.Move }) { Assert.IsTrue(Commands.For(c, s).Ok); Assert.IsFalse(Commands.For(c, s with { Simplified = true }).Ok); }
        Assert.IsTrue(Commands.For(Cmd.Search, s with { Simplified = true }).Ok); Assert.IsFalse(Commands.For(Cmd.Search, s with { TilesLarge = true }).Ok);
    }

    [TestMethod] public void An_archive_ends_it() { Assert.IsFalse(MediaBrowse.Goes(LocationKind.Zip)); Assert.IsTrue(MediaBrowse.Goes(LocationKind.ThisPc)); Assert.IsTrue(MediaBrowse.Goes(LocationKind.Online)); }
}
