using System.Drawing;
using Twin;

namespace Twin.Tests;

// F3: which items are shown large and where the arrows lead.
[TestClass]
public class FullViewTests
{
    private static Entry E(string name, bool dir = false, FileAttributes attr = FileAttributes.Normal) { var e = new Entry { IsDir = dir, Attr = attr }; e.Rename(name); return e; }
    private static readonly PaneLocation Folder = PaneLocation.Of(@"C:\p"), Online = PaneLocation.Of(@"onedrive:\p");

    private sealed class Kinds : IThumbnailSource
    {
        public Bitmap? Load(string path, int size, out bool pending) { pending = false; return null; }
        public Bitmap? Direct(string path, int size) => null;
        public bool Handles(string extension) => extension is ".docx" or ".lnk";
        public bool OnDisk(string path) => true;
        public (int W, int H, int Orient) Shape(string path) => default;
    }
    private static readonly Thumbnails Thumbs = new(new Kinds(), () => 0, _ => Task.CompletedTask);
    private static FullKind Kind(Entry? e, PaneLocation at) => FullView.KindOf(e, at, thumbnails: Thumbs);
    private static bool Opens(Entry? e, PaneLocation at) => FullView.Opens(Kind(e, at));

    [TestMethod] public void Pictures_videos_and_kinds_with_a_thumbnail_handler_but_not_other_files_folders_shortcuts_or_new_rows()
    {
        Assert.IsTrue(Opens(E("a.jpg"), Folder));
        Assert.IsTrue(Opens(E("a.HEIC"), Online));
        Assert.IsTrue(Opens(E("a.mp4"), Folder));
        Assert.IsTrue(Opens(E("a.docx"), Folder));
        Assert.IsTrue(Opens(E("a.pdf"), Online));      // the service has a picture of it
        Assert.IsTrue(Opens(E("a.txt"), Folder));      // shown as text
        Assert.AreEqual(FullKind.Text, Kind(E("a.txt"), Folder));
        Assert.AreEqual(FullKind.Picture, Kind(E("a.jpg"), Folder));
        Assert.IsTrue(Opens(E("a.md"), Folder));
        Assert.IsTrue(Opens(E("a.txt"), Online));
        Assert.IsFalse(Opens(E("a.exe"), Folder));
        Assert.IsFalse(Opens(E("a.lnk"), Folder));
        Assert.IsFalse(Opens(E("a.jpg", dir: true), Folder));
        Assert.IsFalse(Opens(new Entry { IsNew = true, Name = "a.jpg", Ext = "jpg" }, Folder));
        Assert.IsFalse(Opens(null, Folder));
    }

    [TestMethod] public void A_file_that_reading_would_fetch_from_slow_storage_is_not_shown_but_an_online_only_cloud_file_is()
    {
        Assert.IsFalse(Opens(E("a.jpg", attr: FileAttributes.Offline), Folder));
        Assert.IsTrue(Opens(E("a.jpg", attr: FileAttributes.Offline | (FileAttributes)0x400000), Folder));
    }

    [TestMethod] public void Once_open_the_view_is_empty_on_a_file_with_nothing_to_show_and_has_no_place_for_folders_and_archive_items()
    {
        Assert.AreEqual(FullKind.Empty, Kind(E("a.exe"), Folder));
        Assert.AreEqual(FullKind.Empty, Kind(E("a.lnk"), Folder));
        Assert.AreEqual(FullKind.Empty, Kind(E("a.exe"), Online));
        Assert.AreEqual(FullKind.Empty, Kind(E("a.jpg", attr: FileAttributes.Offline), Folder));      // (reading would fetch it)
        Assert.IsTrue(FullView.Takes(FullKind.Empty));
        Assert.AreEqual(FullKind.None, Kind(E("d", dir: true), Folder));
        Assert.AreEqual(FullKind.None, Kind(new Entry { IsNew = true, Name = "a.jpg", Ext = "jpg" }, Folder));
        Assert.AreEqual(FullKind.None, Kind(null, Folder));
        Assert.IsFalse(FullView.Takes(FullKind.None));
    }

    private static bool Fits(Entry e) => FullView.Takes(Kind(e, Folder));

    [TestMethod] public void The_arrows_go_from_file_to_file_over_folders_and_stay_at_the_last_one()
    {
        var items = new List<Entry> { E("d", dir: true), E("a.jpg"), E("b.png"), E("c.exe"), E("e", dir: true), E("d.jpg"), E("f", dir: true) };
        Assert.AreEqual(2, FullView.Step(items, 1, 1, Fits));
        Assert.AreEqual(3, FullView.Step(items, 2, 1, Fits));       // a program: the view is empty
        Assert.AreEqual(5, FullView.Step(items, 3, 1, Fits));       // over a folder
        Assert.AreEqual(3, FullView.Step(items, 5, -1, Fits));
        Assert.AreEqual(5, FullView.Step(items, 5, 1, Fits));       // nothing more towards the end: stay
        Assert.AreEqual(1, FullView.Step(items, 1, -1, Fits));      // nor towards the start
    }
}
