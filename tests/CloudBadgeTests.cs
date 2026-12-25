namespace Twin.Tests;

[TestClass]
public class CloudBadgeTests
{
    private const int Open = CloudRule.RecallOnOpen, Data = CloudRule.RecallOnData, Pin = CloudRule.Pinned;
    private static Cloud Of(int attr, bool dir = false, bool online = false, bool synced = false, bool up = false, bool drive = false, Cloud folder = Cloud.None)
        => CloudRule.Of(up, drive, dir, attr, online, synced, () => folder);

    [TestMethod] public void Flags_decide_in_a_fixed_order()
    {
        Assert.AreEqual(Cloud.Online, Of(Open)); Assert.AreEqual(Cloud.Online, Of(Data)); Assert.AreEqual(Cloud.Online, Of(Open | Data | Pin));
        Assert.AreEqual(Cloud.Pinned, Of(Pin)); Assert.AreEqual(Cloud.None, Of(0)); Assert.AreEqual(Cloud.None, Of(0x20));
        Assert.AreEqual(Cloud.Online, Of(Pin | Open, synced: true));      // (online-only wins over pinned)
    }

    [TestMethod] public void An_online_service_is_all_online_except_the_up_item_and_drives()
    {
        Assert.AreEqual(Cloud.Online, Of(0, online: true)); Assert.AreEqual(Cloud.Online, Of(0, dir: true, online: true, synced: true));
        Assert.AreEqual(Cloud.None, Of(Open, up: true, online: true)); Assert.AreEqual(Cloud.None, Of(Pin, drive: true));
    }

    [TestMethod] public void In_a_synced_folder_files_are_local_and_folders_ask_the_scan()
    {
        Assert.AreEqual(Cloud.Local, Of(0, synced: true)); Assert.AreEqual(Cloud.None, Of(0, dir: true));
        Assert.AreEqual(Cloud.Online, Of(0, dir: true, synced: true, folder: Cloud.Online)); Assert.AreEqual(Cloud.None, Of(0, dir: true, synced: true));
        Assert.AreEqual(Cloud.Local, Of(0, dir: false, synced: true, folder: Cloud.Online));
        int asked = 0; CloudRule.Of(false, false, false, 0, false, true, () => { asked++; return Cloud.None; }); CloudRule.Of(false, false, true, Open, false, true, () => { asked++; return Cloud.None; });
        Assert.AreEqual(0, asked);      // (the scan is asked only for a folder that no flag has settled)
    }

    [TestMethod] public void Syncing_beats_local_and_pinned_only_inside_a_synced_folder()
    {
        Assert.AreEqual(Cloud.Syncing, CloudRule.Of(false, false, false, 0, false, true, () => Cloud.None, () => true));
        Assert.AreEqual(Cloud.Syncing, CloudRule.Of(false, false, true, 0, false, true, () => Cloud.Local, () => true));
        Assert.AreEqual(Cloud.Syncing, CloudRule.Of(false, false, false, Pin, false, true, () => Cloud.None, () => true));
        Assert.AreEqual(Cloud.None, CloudRule.Of(false, false, false, 0, false, false, () => Cloud.None, () => true));
        Assert.AreEqual(Cloud.Online, CloudRule.Of(false, false, false, Open, false, true, () => Cloud.None, () => true));
    }

    private sealed class Fake : IDirScan { public Dictionary<string, Cloud> Answers = new(); public List<string> Scans = new(); public Cloud Scan(string f) { Scans.Add(f); return Answers.GetValueOrDefault(f, Cloud.Local); } }

    private static (DirCloudCache C, Fake F, List<Action> Posted, int[] Changed) Make(bool hold = false)
    {
        var f = new Fake(); var posted = new List<Action>(); var changed = new int[1];
        return (new DirCloudCache(f, a => a(), a => { if (hold) posted.Add(a); else a(); }, () => changed[0]++), f, posted, changed);
    }

    [TestMethod] public void A_folder_is_scanned_once_per_generation_and_then_served_from_the_cache()
    {
        var (c, f, _, changed) = Make(); f.Answers["C:\\a"] = Cloud.Online;
        Assert.AreEqual(Cloud.None, c.Get("C:\\a", 1));      // (unknown until the scan answers)
        Assert.AreEqual(Cloud.Online, c.Get("c:\\A", 1));      // (case-insensitive)
        Assert.AreEqual(1, f.Scans.Count); Assert.AreEqual(1, changed[0]);
        f.Answers["C:\\a"] = Cloud.Local;
        Assert.AreEqual(Cloud.Online, c.Get("C:\\a", 2));      // (the old value stays on screen while it is scanned again)
        Assert.AreEqual(2, f.Scans.Count); Assert.AreEqual(Cloud.Local, c.Get("C:\\a", 2)); Assert.AreEqual(2, f.Scans.Count); Assert.AreEqual(2, changed[0]);
    }

    [TestMethod] public void An_unchanged_answer_does_not_ask_for_a_repaint_and_a_scan_under_way_is_not_started_twice()
    {
        var (c, f, posted, changed) = Make(hold: true);
        c.Get("C:\\a", 1); c.Get("C:\\a", 1); Assert.AreEqual(1, f.Scans.Count);
        posted.ForEach(a => a()); posted.Clear(); Assert.AreEqual(1, changed[0]);
        c.Get("C:\\a", 2); posted.ForEach(a => a()); Assert.AreEqual(1, changed[0]);      // (same answer again: no change)
    }

    [TestMethod] public void An_answer_of_an_older_generation_is_stored_as_old_and_asked_again()
    {
        var (c, f, posted, _) = Make(hold: true);
        c.Get("C:\\a", 1); c.Get("C:\\b", 2);      // (the panel moved on to generation 2 before the answer for 1 came)
        posted.ForEach(a => a()); posted.Clear();
        Assert.AreEqual(Cloud.Local, c.Get("C:\\a", 2)); Assert.AreEqual(3, f.Scans.Count);      // the stale value is still shown, a fresh scan starts
    }

    [TestMethod] public void Leaving_a_place_drops_the_scans_that_have_not_begun()
    {
        var f = new Fake(); var waiting = new List<Action>(); int changed = 0;
        var c = new DirCloudCache(f, waiting.Add, a => a(), () => changed++);
        c.Get("C:\\a", 1); c.Get("C:\\b", 1); waiting[0]();
        c.Left(2); waiting[1]();
        CollectionAssert.AreEqual(new[] { "C:\\a" }, f.Scans); Assert.AreEqual(1, changed);      // (b was never looked at)
        c.Get("C:\\b", 2); waiting[2]();      // back again: asked anew, the dropped scan does not stand in the way
        Assert.AreEqual(Cloud.Local, c.Get("C:\\b", 2)); Assert.AreEqual(2, f.Scans.Count);
    }

    [TestMethod] public void A_late_answer_for_a_place_that_was_left_does_not_replace_a_newer_one()
    {
        var (c, f, posted, _) = Make(hold: true); f.Answers["C:\\a"] = Cloud.Online;
        c.Get("C:\\a", 1); c.Left(2);
        f.Answers["C:\\a"] = Cloud.Local; c.Get("C:\\a", 2);
        posted[1](); posted[0]();
        Assert.AreEqual(Cloud.Local, c.Get("C:\\a", 2)); Assert.AreEqual(2, f.Scans.Count);
    }

    [TestMethod] public void A_refresh_of_the_same_place_keeps_the_scans_that_wait()
    {
        var f = new Fake(); var waiting = new List<Action>(); var c = new DirCloudCache(f, waiting.Add, a => a(), () => { });
        c.Get("C:\\a", 1); c.Get("C:\\a", 2); waiting[0]();
        Assert.AreEqual(1, f.Scans.Count); Assert.AreEqual(1, waiting.Count);      // (refreshes that come fast must not keep it from ever running)
    }

    [TestMethod] public void An_item_known_to_be_in_sync_is_not_asked_about()
    {
        int asked = 0; bool Ask() { asked++; return true; }
        Assert.AreEqual(Cloud.Local, CloudRule.Of(false, false, false, 0, false, true, () => Cloud.None, Ask, inSync: true));
        Assert.AreEqual(Cloud.Pinned, CloudRule.Of(false, false, false, Pin, false, true, () => Cloud.None, Ask, inSync: true));
        Assert.AreEqual(Cloud.Online, CloudRule.Of(false, false, true, 0, false, true, () => Cloud.Online, Ask, inSync: true));
        Assert.AreEqual(0, asked);
        Assert.AreEqual(Cloud.Syncing, CloudRule.Of(false, false, false, 0, false, true, () => Cloud.None, Ask)); Assert.AreEqual(1, asked);
    }

    [TestMethod] public void Items_that_OneDrive_does_not_keep_are_never_in_sync()
    {
        var dir = Directory.CreateTempSubdirectory("twin-sync").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.txt"), "x"); Directory.CreateDirectory(Path.Combine(dir, "sub"));
            Assert.AreEqual(0, SyncStates.InSync(dir).Count); Assert.AreEqual(0, SyncStates.InSync(Path.Combine(dir, "gone")).Count);
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod] public void Trimming_drops_only_old_generations_and_only_when_large()
    {
        var (c, _, _, _) = Make();
        c.Get("C:\\a", 1); c.Get("C:\\b", 5); c.Get("C:\\c", 6);
        c.Trim(6, 10); Assert.AreEqual(3, c.Count);
        c.Trim(6, 2); Assert.AreEqual(2, c.Count);      // (generation 1 gone; 5 and 6 stay)
    }
}
