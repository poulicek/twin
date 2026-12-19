using System.IO.Compression;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Twin;

namespace Twin.Tests;

// Taking the originals away after a move or a delete: one rule for every kind of place, and the same outcome for the same fault (the item is
// kept with a reason, the others go on, nothing is thrown). The disk is a fake, so no Recycle Bin is touched.
[TestClass]
public sealed class OriginalsTests
{
    private string _dir = "";

    [TestInitialize] public void MakeFolder() { _dir = Path.Combine(Path.GetTempPath(), "Twin.Tests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(_dir); }
    [TestCleanup] public void DeleteFolder() => Directory.Delete(_dir, true);

    private sealed class Cloud : Transfer.ICloud
    {
        public List<string> Deleted = new(); public HashSet<string> Broken = new();
        public List<Entry> List(string dir) => new();
        public void Download(OnlineItem item, string localDir, string name) { }
        public void Upload(string local, string dir, string name) { }
        public void Copy(OnlineItem item, string dir, string name, bool move) { }
        public void Delete(string path) { if (Broken.Contains(path)) throw new OnlineException("no luck"); Deleted.Add(path); }
    }

    private sealed class Local : Originals.ILocal
    {
        public HashSet<string> Present = new(StringComparer.OrdinalIgnoreCase), Odd = new(), Stuck = new(StringComparer.OrdinalIgnoreCase); public List<string> Recycled = new(); public bool Throw, Stop;
        public string? Unusable(string path) => Odd.Contains(path) ? "bad name" : null;
        public bool Exists(string path) => Present.Contains(path);
        public bool Recycle(IReadOnlyList<string> paths)
        {
            if (Throw) throw new IOException("the bin said no");
            foreach (var p in paths) if (!Stuck.Contains(p)) { Recycled.Add(p); Present.Remove(p); }
            return !Stop && Stuck.Count == 0;
        }
    }

    private string Zip(params string[] names)
    {
        var z = Path.Combine(_dir, "a.zip"); using var za = ZipFile.Open(z, ZipArchiveMode.Create);
        foreach (var n in names) { using var w = new StreamWriter(za.CreateEntry(n).Open()); w.Write(n); }
        return z;
    }

    private static Originals.Item Net(string p, bool moved = false) => new(p, false, MovedAlready: moved);

    [TestMethod] public void An_online_item_is_deleted_and_reported_gone()
    {
        var c = new Cloud(); var r = Originals.Remove(new[] { Net(@"onedrive:\x\a.txt"), Net(@"gdrive:\y\b.txt") }, c, null, null);
        CollectionAssert.AreEqual(new[] { @"onedrive:\x\a.txt", @"gdrive:\y\b.txt" }, c.Deleted); Assert.HasCount(2, r.Gone); Assert.IsEmpty(r.Kept); Assert.IsEmpty(r.Failed);
    }

    [TestMethod] public void An_item_a_step_already_moved_is_gone_without_a_delete()
    {
        var c = new Cloud(); var r = Originals.Remove(new[] { Net(@"onedrive:\x\a.txt", moved: true) }, c, null, null);
        Assert.IsEmpty(c.Deleted); Assert.AreEqual(@"onedrive:\x\a.txt", r.Gone.Single());
    }

    [TestMethod] public void A_failing_online_delete_keeps_that_item_and_goes_on()
    {
        var c = new Cloud(); c.Broken.Add(@"onedrive:\x\a.txt");
        var r = Originals.Remove(new[] { Net(@"onedrive:\x\a.txt"), Net(@"onedrive:\x\b.txt") }, c, null, null);
        Assert.AreEqual(@"onedrive:\x\b.txt", r.Gone.Single()); Assert.AreEqual(@"onedrive:\x\a.txt", r.Kept.Single());
        Assert.AreEqual("a.txt", r.Failed.Single().Name); StringAssert.StartsWith(r.Failed.Single().Problem, "copied, but the original is still there: ");
    }

    [TestMethod] public void The_same_failure_when_deleting_has_its_own_wording()
    {
        var c = new Cloud(); c.Broken.Add(@"gdrive:\a.txt");
        var r = Originals.Remove(new[] { Net(@"gdrive:\a.txt") }, c, null, null, deleting: true);
        StringAssert.StartsWith(r.Failed.Single().Problem, "not deleted: ");
    }

    [TestMethod] public void Archive_entries_are_dropped_from_their_archive()
    {
        var z = Zip("a", "b", "c");
        var r = Originals.Remove(new[] { new Originals.Item(z + "\\a", false, Entry: (z, "a")), new Originals.Item(z + "\\b", false, Entry: (z, "b")) }, new Cloud(), null, null);
        Assert.IsEmpty(r.Kept); Assert.IsEmpty(r.Failed);
        using var za = ZipFile.OpenRead(z); CollectionAssert.AreEqual(new[] { "c" }, za.Entries.Select(e => e.FullName).ToArray());
    }

    [TestMethod] public void An_archive_that_cannot_be_changed_keeps_its_entries_and_does_not_throw()
    {
        var z = Zip("a", "b"); using var hold = new FileStream(z, FileMode.Open, FileAccess.Read, FileShare.Read);      // (locked for writing)
        var r = Originals.Remove(new[] { new Originals.Item(z + "\\a", false, Entry: (z, "a")) }, new Cloud(), null, null);
        Assert.AreEqual(z + "\\a", r.Kept.Single()); StringAssert.Contains(r.Failed.Single().Problem, "still in the archive");
    }

    [TestMethod] public void Local_items_go_to_the_bin_by_one_call()
    {
        var l = new Local(); l.Present.UnionWith(new[] { @"C:\a", @"C:\b" });
        var r = Originals.Remove(new[] { new Originals.Item(@"C:\a", false), new Originals.Item(@"C:\b", true) }, new Cloud(), l, null);
        CollectionAssert.AreEqual(new[] { @"C:\a", @"C:\b" }, l.Recycled); Assert.IsEmpty(r.Kept); Assert.IsEmpty(r.Failed); Assert.IsEmpty(r.Gone);
    }

    [TestMethod] public void Without_a_local_step_the_disk_items_are_handed_back()
    {
        var r = Originals.Remove(new[] { new Originals.Item(@"C:\a", false), Net(@"onedrive:\x") }, new Cloud(), null, null);
        Assert.AreEqual(@"C:\a", r.Pending.Single()); Assert.AreEqual(@"onedrive:\x", r.Gone.Single());
    }

    [TestMethod] public void A_name_Windows_cannot_use_stays_with_its_reason()
    {
        var l = new Local(); l.Present.UnionWith(new[] { @"C:\odd.", @"C:\b" }); l.Odd.Add(@"C:\odd.");
        var r = Originals.Remove(new[] { new Originals.Item(@"C:\odd.", false), new Originals.Item(@"C:\b", false) }, new Cloud(), l, null);
        CollectionAssert.AreEqual(new[] { @"C:\b" }, l.Recycled); Assert.AreEqual(@"C:\odd.", r.Kept.Single());
        Assert.AreEqual("odd.", r.Failed.Single().Name); StringAssert.EndsWith(r.Failed.Single().Problem, "bad name");
    }

    [TestMethod] public void An_original_that_is_already_gone_is_not_asked_about()
    {
        var l = new Local(); l.Present.Add(@"C:\b");
        var r = Originals.Remove(new[] { new Originals.Item(@"C:\vanished", false), new Originals.Item(@"C:\b", false) }, new Cloud(), l, null);
        CollectionAssert.AreEqual(new[] { @"C:\b" }, l.Recycled); Assert.IsEmpty(r.Kept); Assert.IsEmpty(r.Failed);
    }

    [TestMethod] public void A_bin_that_leaves_some_behind_says_how_many()
    {
        var l = new Local(); l.Present.UnionWith(new[] { @"C:\a", @"C:\b" }); l.Stuck.Add(@"C:\b");
        var r = Originals.Remove(new[] { new Originals.Item(@"C:\a", false), new Originals.Item(@"C:\b", false) }, new Cloud(), l, null);
        Assert.AreEqual(@"C:\b", r.Kept.Single()); StringAssert.Contains(r.Failed.Single().Problem, "1 of them could not be removed");
    }

    [TestMethod] public void A_stopped_bin_that_took_everything_is_no_failure()
    {
        var l = new Local { Stop = true }; l.Present.Add(@"C:\a");
        var r = Originals.Remove(new[] { new Originals.Item(@"C:\a", false) }, new Cloud(), l, null);
        Assert.IsEmpty(r.Kept); Assert.IsEmpty(r.Failed);
    }

    [TestMethod] public void A_bin_that_throws_is_a_reason_not_an_exception()
    {
        var l = new Local { Throw = true }; l.Present.Add(@"C:\a");
        var r = Originals.Remove(new[] { new Originals.Item(@"C:\a", false), Net(@"onedrive:\x") }, new Cloud(), l, null, deleting: true);
        Assert.AreEqual(@"C:\a", r.Kept.Single()); Assert.AreEqual("the bin said no", r.Failed.Single().Problem); Assert.AreEqual(@"onedrive:\x", r.Gone.Single());
    }

    [TestMethod] public void A_move_inside_one_transfer_takes_away_every_kind_at_once()
    {
        var z = Zip("p", "q"); var c = new Cloud(); c.Broken.Add(@"onedrive:\bad"); var l = new Local(); l.Present.Add(@"C:\d");
        var r = Originals.Remove(new[] { Net(@"onedrive:\ok"), Net(@"onedrive:\bad"), new Originals.Item(z + "\\p", false, Entry: (z, "p")), new Originals.Item(@"C:\d", false) }, c, l, null);
        CollectionAssert.AreEqual(new[] { @"onedrive:\ok" }, r.Gone); CollectionAssert.AreEqual(new[] { @"onedrive:\bad" }, r.Kept); Assert.HasCount(1, r.Failed);
        CollectionAssert.AreEqual(new[] { @"C:\d" }, l.Recycled); using var za = ZipFile.OpenRead(z); Assert.AreEqual("q", za.Entries.Single().FullName);
    }
}
