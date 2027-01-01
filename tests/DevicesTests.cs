using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace Twin.Tests;

// Cameras and phones as places, with a device made up here; the COM values are Windows' own.
[TestClass]
public class DevicesTests
{
    private static readonly DateTime Taken = new(2026, 5, 4, 10, 20, 30);

    // Folders by their path, each item's id is its path.
    private sealed class Fake : IDeviceLink
    {
        public List<(string Id, string Name)> Here = new() { (@"\\?\usb#1", "Canon") };
        public Dictionary<string, List<DeviceItem>> Folders = new(); public Dictionary<string, byte[]> Small = new();
        public int Listed, Dropped; public Exception? Fails; public bool Once; public string? Broken;
        public IReadOnlyList<(string Id, string Name)> Present() => Here;
        public IReadOnlyList<DeviceItem> Children(string device, string? parent)
        {
            Listed++;
            if (Fails is { } ex) { if (Once) Fails = null; throw ex; }
            if (parent != null && parent == Broken) throw new COMException("busy");
            return Folders.GetValueOrDefault(parent ?? "") ?? new();
        }
        public Stream Open(string device, DeviceItem file) => new MemoryStream(new byte[file.Size]);
        public byte[]? Thumbnail(string device, string id) => Small.GetValueOrDefault(id);
        public void Drop(string device) => Dropped++;
        public Fake Put(params string[] files)
        {
            foreach (var f in files)
            {
                var at = ""; var steps = f.Split('/');
                for (int i = 0; i < steps.Length; i++)
                {
                    var id = at.Length == 0 ? steps[i] : at + "/" + steps[i]; bool dir = i < steps.Length - 1 || steps[i].Length == 0;
                    if (!Folders.TryGetValue(at, out var l)) Folders[at] = l = new();
                    if (steps[i].Length > 0 && l.All(x => x.Id != id)) l.Add(new(id, steps[i], dir, dir ? -1 : 10, Taken, Taken));
                    at = id;
                }
            }
            return this;
        }
    }

    private static string[] Names(List<Entry> l) => l.Select(e => e.Name).ToArray();

    [TestMethod] public void A_device_is_a_place_below_This_PC()
    {
        var at = PaneLocation.Of(@"device:\Canon\SD\DCIM");
        Assert.AreEqual(LocationKind.Online, at.Kind); Assert.IsTrue(at.ReadOnly); Assert.IsFalse(at.TakesNewText); Assert.AreEqual(@"device:\Canon", at.Root); Assert.AreEqual(@"device:\Canon\SD", at.Parent);
        Assert.AreEqual("Canon > SD > DCIM", string.Join(" > ", at.Crumbs().Select(c => c.Label))); Assert.AreEqual(@"device:\Canon", at.Crumbs()[0].Path);
        Assert.AreEqual("", PaneLocation.ParentOf(@"device:\Canon")); Assert.AreEqual("Canon", PaneLocation.TitleOf(@"device:\Canon")); Assert.AreEqual("Not available in Canon", at.Refusal);
        Assert.AreEqual(@"device:\Canon\SD", OnlinePath.Parse("device:/Canon/x/../SD/")); Assert.AreEqual(@"onedrive:\a", OnlinePath.Parse("od:/a")); Assert.AreEqual(@"gdrive:\a", OnlinePath.Parse("gd:/a"));
        Assert.AreEqual(@"device:\Canon", OnlineServices.AccountOf(@"device:\Canon\SD")!.Value.Root); Assert.IsFalse(OnlineServices.All.Contains(OnlineServices.Of(@"device:\x")));
        Assert.AreEqual(@"Canon\SD", OnlineServices.Of(@"device:\x").DisplayName(@"device:\Canon\SD"));
    }

    [TestMethod] public void Folders_are_read_by_name_and_remembered()
    {
        var link = new Fake().Put("SD/DCIM/100/a.jpg", "SD/DCIM/100/b.mp4"); var d = new Devices(link, () => 0);
        Assert.AreEqual(@"device:\Canon", d.Roots().Single());
        CollectionAssert.AreEqual(new[] { "a.jpg", "b.mp4" }, Names(d.Read(@"device:\Canon\SD\DCIM\100", null)));
        int n = link.Listed; var e = d.Read(@"device:\canon\sd\dcim\100", null)[0];
        Assert.AreEqual(n + 1, link.Listed, "only the folder itself again"); Assert.AreEqual(10, e.Size); Assert.AreEqual(Taken, e.Created); Assert.AreEqual(Taken, d.TimeOf(@"device:\Canon\SD\DCIM\100\a.jpg"));
        Assert.AreEqual(404, Assert.ThrowsExactly<OnlineException>(() => d.Read(@"device:\Canon\SD\no", null)).Data["status"]);
    }

    [TestMethod] public void Names_can_stand_in_a_path_and_are_told_apart()
    {
        var link = new Fake { Here = { (@"\\?\usb#2", "Canon"), (@"\\?\usb#3", "") } }; link.Folders[""] = new() { new("s", "SD/1", true) };
        link.Folders["s"] = new() { new("1", "a.jpg", false), new("2", "A.jpg", false), new("3", "what?.jpg", false), new("4", "..", true) };
        var d = new Devices(link, () => 0);
        CollectionAssert.AreEqual(new[] { @"device:\Canon", @"device:\Canon (2)", @"device:\Device" }, d.Roots());
        CollectionAssert.AreEqual(new[] { "a.jpg", "A (2).jpg", "what_.jpg", "Unnamed" }, Names(d.Read(@"device:\Canon\SD_1", null)));
    }

    [TestMethod] public void What_goes_wrong_is_said()
    {
        var link = new Fake().Put("SD/a.jpg"); var d = new Devices(link, () => 0);
        link.Fails = new COMException("busy"); link.Once = true; Assert.HasCount(1, d.Read(@"device:\Canon\SD", null), "a stale connection is made again"); Assert.AreEqual(1, link.Dropped);
        link.Once = false; link.Fails = new COMException("busy"); var ex = Assert.ThrowsExactly<OnlineException>(() => d.Read(@"device:\Canon", null)); Assert.IsFalse(ex.Offline); StringAssert.Contains(ex.Message, "busy");
        link.Fails = new UnauthorizedAccessException(); StringAssert.Contains(Assert.ThrowsExactly<OnlineException>(() => d.Read(@"device:\Canon", null)).Message, "Unlock");
        link.Fails = null; link.Folders.Clear(); StringAssert.Contains(Assert.ThrowsExactly<OnlineException>(() => d.Read(@"device:\Canon", null)).Message, "unlocked");
        link.Fails = new COMException("gone"); link.Here.Clear(); ex = Assert.ThrowsExactly<OnlineException>(() => d.Read(@"device:\Canon", null)); Assert.IsTrue(ex.Offline); Assert.AreEqual("Canon is not connected", ex.Message);
    }

    // An import that left it out would say that all photos are there.
    [TestMethod] public void A_folder_that_does_not_answer_ends_the_search_for_photos()
    {
        var d = new Devices(new Fake { Broken = "SD/DCIM/101" }.Put("SD/DCIM/100/a.jpg", "SD/DCIM/101/b.jpg"), () => 0);
        StringAssert.Contains(Assert.ThrowsExactly<IOException>(() => Search.Files(new(@"device:\Canon\SD\DCIM", "*.jpg"), false, default, p => d.Read(p, null))).Message, "did not answer");
    }

    [TestMethod] public void A_device_that_came_or_went_is_known_by_its_place()
    {
        var link = new Fake(); var d = new Devices(link, () => 0); link.Here.Clear(); Assert.IsEmpty(d.Roots());
        link.Here.Add((@"\\?\usb#9", "Phone")); Assert.AreEqual(@"device:\Phone", d.Changed(@"\\?\USB#9")); Assert.IsTrue(d.Connected(@"device:\Phone\x"));
        link.Here.Clear(); Assert.AreEqual(@"device:\Phone", d.Changed(@"\\?\usb#9")); Assert.IsFalse(d.Connected(@"device:\Phone")); Assert.IsNull(d.Changed(@"\\?\usb#9"));
    }

    [TestMethod]
    [DataRow(@"device:\Canon\SD\DCIM", "SD/DCIM/100/a.cr3")]
    [DataRow(@"device:\Canon\Internal\DCIM|device:\Canon\Card\DCIM", "Internal/DCIM/Camera/a.jpg", "Card/DCIM/Camera/b.jpg", "Internal/WhatsApp/c.jpg")]
    [DataRow(@"device:\Canon\Internal Storage", "Internal Storage/202605_a/a.heic")]
    [DataRow("", "SD/DCIM/100/a.txt", "SD/Pictures/b.jpg")]
    [DataRow("", "SD/DCIM/.thumbnails/a.jpg")]
    [DataRow("", "SD/a/b/c.jpg")]
    public void The_photos_of_a_device_are_found(string want, params string[] files)
    {
        var d = new Devices(new Fake().Put(files), () => 0);
        Assert.AreEqual(want, string.Join("|", DeviceMedia.Find(d)));
    }

    [TestMethod] public async Task A_phone_is_offered_once_it_is_unlocked()
    {
        var link = new Fake(); var d = new Devices(link, () => 0);
        Assert.IsNull(await DeviceMedia.Arrived(d, @"device:\Canon", 2, 1));
        var waits = DeviceMedia.Arrived(d, @"device:\Canon", 500, 10); await Task.Delay(30); link.Put("SD/DCIM/1/a.jpg");
        Assert.AreEqual(@"device:\Canon\SD\DCIM", await waits);
        link.Here.Clear(); d.Changed(@"\\?\usb#1"); Assert.IsNull(await DeviceMedia.Arrived(d, @"device:\Canon", 500, 10));
    }

    // The steps of an import: the files are found, and arrive in the folder, those that are there already are left out.
    private sealed class Cloud(DeviceService s) : Transfer.ICloud
    {
        public List<Entry> List(string dir) => s.Read(dir, null);
        public void Download(OnlineItem item, string localDir, string name) => s.Download(item, localDir, name);
        public void Upload(string local, string dir, string name) => s.Upload(local, dir, name);
        public void Copy(OnlineItem item, string dir, string name, bool move) => s.CopyWithin(item, dir, name, move);
        public void Delete(string path) => s.Delete(path);
    }

    [TestMethod] public void An_import_brings_what_is_not_there_yet()
    {
        var dir = TestFiles.NewDir();
        try
        {
            var d = new Devices(new Fake().Put("SD/DCIM/100/a.jpg", "SD/DCIM/100/b.jpg", "SD/DCIM/100/c.txt", "SD/DCIM/.thumbnails/t.jpg"), () => 0); var service = new DeviceService(d);
            var found = Search.Files(new SearchQuery(@"device:\Canon\SD\DCIM", TransferFilter.Query(SearchSuggestions.MediaLabel)), true, default, p => d.Read(p, null));
            CollectionAssert.AreEquivalent(new[] { @"device:\Canon\SD\DCIM\100\a.jpg", @"device:\Canon\SD\DCIM\100\b.jpg" }, found.Select(f => f.Path).ToArray());
            File.WriteAllBytes(Path.Combine(dir, "a.jpg"), new byte[10]);
            var r = Transfer.Plan(found.Select(f => new OnlineItem(f.Path, false, f.File.Time)), dir, false, new Cloud(service), sizes: found.ToDictionary(f => f.Path, f => f.File.Size)).Run(false);
            Assert.AreEqual(1, r.Done); Assert.AreEqual(1, r.Skipped); Assert.IsEmpty(r.Failed);
            var b = new FileInfo(Path.Combine(dir, "b.jpg")); Assert.AreEqual(10, b.Length); Assert.AreEqual(Taken, b.LastWriteTime); Assert.HasCount(2, Directory.GetFiles(dir));
            Assert.ThrowsExactly<OnlineException>(() => service.Delete(@"device:\Canon\SD\DCIM\100\a.jpg"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod] public void The_small_picture_is_the_device_s_own_and_a_large_one_the_file()
    {
        var link = new Fake().Put("SD/a.jpg", "SD/b.cr3", "SD/c.png"); link.Small["SD/a.jpg"] = new byte[3]; var d = new Devices(link, () => 0);
        Assert.HasCount(3, d.Thumbnail(@"device:\Canon\SD\a.jpg", 256)!); Assert.HasCount(10, d.Thumbnail(@"device:\Canon\SD\a.jpg", 1280)!);
        Assert.HasCount(10, d.Thumbnail(@"device:\Canon\SD\c.png", 256)!); Assert.IsNull(d.Thumbnail(@"device:\Canon\SD\b.cr3", 1280));
    }

    [TestMethod] public void Nothing_is_changed_on_a_device()
    {
        var file = new Entry(); file.Rename("a.jpg"); var there = new Situation(PaneLocation.Of(@"C:\x"), false, [file], file);
        var on = new Situation(PaneLocation.Of(@"device:\Canon\SD"), false, [file], file, there);
        foreach (var c in new[] { Cmd.Delete, Cmd.DeleteForever, Cmd.Paste, Cmd.Move, Cmd.Cut, Cmd.New, Cmd.Rename }) Assert.AreEqual(new Answer(Can.Never, Devices.ReadOnlyText), Commands.For(c, on), c.ToString());
        foreach (var c in new[] { Cmd.Copy, Cmd.ClipCopy, Cmd.View, Cmd.Search, Cmd.ToggleFavorite }) Assert.IsTrue(Commands.For(c, on).Ok, c.ToString());
        Assert.AreEqual(Can.Never, Commands.For(Cmd.Copy, on with { Other = null }).Can); Assert.AreEqual(new Answer(Can.NotNow, Devices.ReadOnlyText), Commands.For(Cmd.Copy, there with { Other = on }));
        var row = new Entry { IsDir = true, IsDrive = true, Name = @"device:\Canon", Stem = "Canon" };
        Assert.AreEqual(Can.Never, Commands.For(Cmd.Properties, new(PaneLocation.ThisPc, false, [row], row)).Can);

        Assert.IsNull(DropRules.PlaceAt(new(@"device:\Canon\SD", @"device:\Canon", false, false, true, false, true), null).Dir);
        Assert.IsNull(DropRules.PlaceAt(new("", null, false, false, false, false), new(DropRules.RowKind.Folder, @"device:\Canon")).Dir);
        foreach (bool shift in new[] { false, true }) Assert.AreEqual(DragDropEffects.Copy, FileRoute.OnlineDrop([(@"device:\Canon\SD\a.jpg", false)], false, @"C:\x", false, shift, DragDropEffects.Copy | DragDropEffects.Move));

        string Show(Situation at, bool drive = false) => string.Join(" | ", QuickMenu.For(new QuickContext(at, drive, false, null, [], Device: drive)).Where(r => r.Act != QuickAct.Separator).Select(r => r.Text.Split('\t')[0]));
        Assert.AreEqual("Open | Copy | Copy to the other panel | Import photos and videos… | Refresh", Show(on)); Assert.AreEqual("Open | Import photos and videos…", Show(new(PaneLocation.ThisPc, false, [row], row), true));
    }

    // ---- Windows' side ----------------------------------------------------------------------------------------------
    [TestMethod] public void Windows_answers_which_devices_there_are() { foreach (var (id, _) in new PortableDevices().Present()) Assert.IsTrue(DeviceNotice.IsDevice(id)); }

    [TestMethod] public void The_properties_of_an_object_are_read()
    {
        var v = PortableDevices.Values();
        void Id(PortableDevices.Key k, Guid g) => Assert.AreEqual(0, v.SetGuidValue(ref k, ref g));
        void Text(PortableDevices.Key k, string s) => Assert.AreEqual(0, v.SetStringValue(ref k, s));
        void Date(PortableDevices.Key k, DateTime t) { var p = new PortableDevices.Variant { Kind = 7, Number = t.ToOADate() }; Assert.AreEqual(0, v.SetValue(ref k, ref p)); }
        Text(PortableDevices.Name, "IMG_1"); Text(PortableDevices.FileName, "IMG_1.JPG"); Date(PortableDevices.DateModified, Taken.AddDays(1)); Date(PortableDevices.DateCreated, Taken);
        var size = PortableDevices.Size; Assert.AreEqual(0, v.SetUnsignedLargeIntegerValue(ref size, 5L << 32 | 7)); var hidden = PortableDevices.IsHidden; Assert.AreEqual(0, v.SetBoolValue(ref hidden, 1));
        Assert.AreEqual(new DeviceItem("o1", "IMG_1.JPG", false, 5L << 32 | 7, Taken.AddDays(1), Taken, true), PortableDevices.Item("o1", v, false));
        Assert.AreEqual(0, v.SetUnsignedLargeIntegerValue(ref size, uint.MaxValue)); Assert.AreEqual(-1, PortableDevices.Item("o1", v, false)!.Size, "an old device does not know it");
        Assert.IsNull(PortableDevices.Item("o1", v, true), "no storage");
        v = PortableDevices.Values(); Text(PortableDevices.Name, "SD"); Id(PortableDevices.ContentType, PortableDevices.Functional); Id(PortableDevices.Category, PortableDevices.Storage);
        Assert.AreEqual(new DeviceItem("s1", "SD", true), PortableDevices.Item("s1", v, true));
        var keys = PortableDevices.Keys(PortableDevices.Name, PortableDevices.Size); Assert.AreEqual(0, keys.GetCount(out var n)); Assert.AreEqual(2u, n); Assert.AreEqual(0, keys.GetAt(1, out var k1)); Assert.AreEqual(PortableDevices.Size, k1);
    }

    [DllImport("shlwapi.dll")] private static extern IStream SHCreateMemStream(byte[] bytes, int count);
    [TestMethod] public void A_file_is_read_to_its_end_and_half_of_one_is_an_error()
    {
        byte[] all = Enumerable.Range(0, 1000).Select(i => (byte)i).ToArray(); var to = new MemoryStream();
        using (var s = new DeviceStream(SHCreateMemStream(all, 1000), 1000)) { var start = new byte[10]; Assert.AreEqual(5, s.Read(start, 5, 5)); Assert.AreEqual(4, start[9]); s.CopyTo(to, 64); }
        CollectionAssert.AreEqual(all[5..], to.ToArray());
        using (var s = new DeviceStream(SHCreateMemStream(all, 1000), 1001)) Assert.ThrowsExactly<OnlineException>(() => s.CopyTo(Stream.Null));
        using (var s = new DeviceStream(SHCreateMemStream(all, 1000), -1)) s.CopyTo(Stream.Null);
    }

    [TestMethod] public void The_message_tells_which_device_came_or_went()
    {
        static (bool Came, string Id)? Read(int what, string id, string kind = "6ac27878-a6fa-4155-ba85-f98f491d4f33")
        {
            var p = Marshal.AllocHGlobal(28 + id.Length * 2 + 2);
            try { Marshal.WriteInt32(p, 0, 28); Marshal.WriteInt32(p, 4, 5); Marshal.StructureToPtr(new Guid(kind), p + 12, false); Marshal.Copy((id + "\0").ToCharArray(), 0, p + 28, id.Length + 1); return DeviceNotice.Read(new Message { Msg = 0x219, WParam = what, LParam = p }); }
            finally { Marshal.FreeHGlobal(p); }
        }
        Assert.AreEqual((true, @"\\?\usb#1"), Read(0x8000, @"\\?\usb#1")); Assert.AreEqual((false, @"\\?\usb#1"), Read(0x8004, @"\\?\usb#1"));
        Assert.IsNull(Read(0x8000, @"\\?\SWD#WPDBUSENUM#x"), "a stick with a letter"); Assert.IsNull(Read(0x8000, @"\\?\usb#1", "00000000-0000-0000-0000-000000000001")); Assert.IsNull(DeviceNotice.Read(new Message { Msg = 0x219, WParam = 7 }));
    }

    [TestMethod] public void A_device_has_an_icon_of_its_own() => Assert.IsNotNull(ShellIcons.Get(new Entry { IsDir = true, IsDrive = true, Name = @"device:\Canon" }, @"device:\Canon"));

    [TestMethod] public void A_picture_of_a_device_is_turned_upright()
    {
        using var b = new Bitmap(4, 2); var p = (System.Drawing.Imaging.PropertyItem)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(System.Drawing.Imaging.PropertyItem));
        ShellThumbnail.Upright(b); Assert.AreEqual(4, b.Width); (p.Id, p.Type, p.Len, p.Value) = (0x112, 3, 2, [6, 0]); b.SetPropertyItem(p); ShellThumbnail.Upright(b); Assert.AreEqual(2, b.Width);
    }
}
