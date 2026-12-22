using Twin;

namespace Twin.Tests;

// F3 over a picture: which items the full-pane view shows and where the arrows lead.
[TestClass]
public class FullViewTests
{
    private static Entry E(string name, bool dir = false, FileAttributes attr = FileAttributes.Normal) { var e = new Entry { IsDir = dir, Attr = attr }; e.Rename(name); return e; }
    private static readonly PaneLocation Folder = PaneLocation.Of(@"C:\p"), Online = PaneLocation.Of(@"onedrive:\p");

    [TestMethod] public void Pictures_only_also_online_but_not_videos_folders_or_new_rows()
    {
        Assert.IsTrue(FullView.Takes(E("a.jpg"), Folder));
        Assert.IsTrue(FullView.Takes(E("a.HEIC"), Online));
        Assert.IsFalse(FullView.Takes(E("a.mp4"), Folder));
        Assert.IsFalse(FullView.Takes(E("a.txt"), Folder));
        Assert.IsFalse(FullView.Takes(E("a.jpg", dir: true), Folder));
        Assert.IsFalse(FullView.Takes(new Entry { IsNew = true, Name = "a.jpg", Ext = "jpg" }, Folder));
        Assert.IsFalse(FullView.Takes(null, Folder));
    }

    [TestMethod] public void A_file_that_reading_would_fetch_from_slow_storage_is_not_shown_but_an_online_only_cloud_file_is()
    {
        Assert.IsFalse(FullView.Takes(E("a.jpg", attr: FileAttributes.Offline), Folder));
        Assert.IsTrue(FullView.Takes(E("a.jpg", attr: FileAttributes.Offline | (FileAttributes)0x400000), Folder));
    }

    [TestMethod] public void The_arrows_go_to_the_neighbour_and_stop_before_anything_else()
    {
        var items = new List<Entry> { E("d", dir: true), E("a.jpg"), E("b.png"), E("c.txt"), E("d.jpg") };
        bool Takes(Entry e) => FullView.Takes(e, Folder);
        Assert.AreEqual(2, FullView.Step(items, 1, 1, Takes));
        Assert.AreEqual(1, FullView.Step(items, 2, -1, Takes));
        Assert.AreEqual(2, FullView.Step(items, 2, 1, Takes));      // a text file follows: stay
        Assert.AreEqual(1, FullView.Step(items, 1, -1, Takes));     // a folder precedes
        Assert.AreEqual(4, FullView.Step(items, 4, 1, Takes));      // the end of the list
    }
}
