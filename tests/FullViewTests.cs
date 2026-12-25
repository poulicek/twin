using System.Drawing;
using Twin;

namespace Twin.Tests;

// F3: what is shown large of an item, and where the view opens.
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
    private static FullKind Kind(Entry e, PaneLocation at) => FullView.KindOf(e, at, thumbnails: Thumbs);
    private static bool Opens(Entry e, PaneLocation at) => FullView.Opens(Kind(e, at));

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
    }

    [TestMethod] public void Is_it_a_text_is_the_same_answer_without_the_thumbnail_handlers()
    {
        foreach (var at in new[] { Folder, Online, PaneLocation.Of(""), PaneLocation.Of(@"C:\p\a.zip") })
            foreach (var e in new[] { E("a.txt"), E("a.md"), E("a.jpg"), E("a.docx"), E("a"), E("d.txt", dir: true), E("a.txt", attr: FileAttributes.Offline), new Entry { IsAdd = true, IsNew = true, Name = "a.txt" }, Up })
                Assert.AreEqual(Kind(e, at) == FullKind.Text, FullView.IsText(e, at), e.Name + " in " + at.Path);
        Assert.IsTrue(FullView.IsText(E("a.txt"), Folder));
    }

    [TestMethod] public void A_file_that_reading_would_fetch_from_slow_storage_is_not_shown_but_an_online_only_cloud_file_is()
    {
        Assert.IsFalse(Opens(E("a.jpg", attr: FileAttributes.Offline), Folder));
        Assert.IsTrue(Opens(E("a.jpg", attr: FileAttributes.Offline | (FileAttributes)0x400000), Folder));
    }

    private static readonly Entry Up = new() { IsUp = true, IsDir = true, Name = ".." };
    [TestMethod] public void A_new_text_file_is_offered_by_the_row_of_Notes_not_on_the_way_up()
    {
        var add = new Entry { IsAdd = true, IsNew = true, Name = "<new>" };
        Assert.AreEqual(FullKind.New, Kind(add, Folder));
        Assert.AreEqual(FullKind.New, Kind(add, Online));
        Assert.AreEqual(FullKind.Empty, Kind(Up, Folder));
    }

    [TestMethod] public void The_view_is_empty_on_folders_drives_and_files_with_nothing_to_show()
    {
        Assert.AreEqual(FullKind.Empty, Kind(E("a.exe"), Folder));
        Assert.AreEqual(FullKind.Empty, Kind(E("a.lnk"), Folder));
        Assert.AreEqual(FullKind.Empty, Kind(E("a.exe"), Online));
        Assert.AreEqual(FullKind.Empty, Kind(E("a.jpg", attr: FileAttributes.Offline), Folder));      // (reading would fetch it)
        Assert.AreEqual(FullKind.Empty, Kind(E("d", dir: true), Folder));
        Assert.AreEqual(FullKind.Empty, Kind(E("d.txt", dir: true), Folder));
        Assert.AreEqual(FullKind.Empty, Kind(Up, PaneLocation.Of("")));
        Assert.AreEqual(FullKind.Empty, Kind(new Entry { IsDrive = true, IsDir = true, Name = @"C:\" }, PaneLocation.Of("")));
        Assert.AreEqual(FullKind.Empty, Kind(new Entry { IsNew = true, Name = "a.jpg", Ext = "jpg" }, Folder));
        Assert.IsFalse(FullView.Opens(FullKind.Empty));
    }
}
