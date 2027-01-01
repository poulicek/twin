namespace Twin.Tests;

[TestClass]
public class MediaCardTests
{
    private string _dir = "";
    [TestInitialize] public void Before() => _dir = TestFiles.NewDir();
    [TestCleanup] public void After() => Directory.Delete(_dir, true);
    private void Put(string rel) { var p = Path.Combine(_dir, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, "x"); }

    [TestMethod]
    [DataRow(@"DCIM\100CANON\IMG_1.CR2", true, true)]
    [DataRow(@"PRIVATE\M4ROOT\CLIP\C1.MP4", true, true)]
    [DataRow(@"PRIVATE\AVCHD\BDMV\STREAM\1.MTS", true, true)]
    [DataRow(@"DCIM\100CANON\readme.txt", false, false)]
    [DataRow(@"holiday\a.jpg", true, false)]
    [DataRow(@"a.jpg", true, false)]
    [DataRow(@"backup\2024\web\a.jpg", false, false)]
    [DataRow(@"docs\a.pdf", false, false)]
    public void A_card_is_told_by_its_camera_folder_or_by_pictures_on_a_stick(string file, bool removable, bool fixedDisk)
    {
        Put(file);
        Assert.AreEqual(removable, MediaCard.Is(_dir, DriveType.Removable, false)); Assert.AreEqual(fixedDisk, MediaCard.Is(_dir, DriveType.Fixed, false));
        Assert.IsFalse(MediaCard.Is(_dir, DriveType.Network, false)); Assert.IsFalse(MediaCard.Is(_dir, DriveType.CDRom, false)); Assert.IsFalse(MediaCard.Is(_dir, DriveType.Removable, true), "the system's");
    }

    [TestMethod] public void It_stops_when_told() { Put(@"DCIM\a.txt"); Put(@"DCIM\b\c.jpg"); Assert.IsFalse(MediaCard.Is(_dir, DriveType.Fixed, false, () => true)); }

    [TestMethod] public void The_message_tells_which_drives()
    {
        CollectionAssert.AreEqual(new[] { @"E:\", @"G:\" }, MediaCard.Roots(0b1010000));
        (bool, List<string>)? Read(int msg, int what, int type, int flags)
        {
            var p = System.Runtime.InteropServices.Marshal.AllocHGlobal(20);
            try
            {
                int[] v = [20, type, 0, 0b10000, flags]; for (int i = 0; i < 5; i++) System.Runtime.InteropServices.Marshal.WriteInt32(p, i * 4, v[i]);
                return MediaCard.Read(new Message { Msg = msg, WParam = what, LParam = p });
            }
            finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(p); }
        }
        Assert.IsTrue(Read(0x219, 0x8000, 2, 0)!.Value.Item1); Assert.AreEqual(@"E:\", Read(0x219, 0x8000, 2, 1)!.Value.Item2.Single());
        Assert.IsFalse(Read(0x219, 0x8004, 2, 0)!.Value.Item1);
        Assert.IsNotNull(Read(0x219, 0x8000, 2, 2), "subst"); Assert.IsNull(Read(0x219, 0x8000, 5, 0), "no volume"); Assert.IsNull(Read(0x219, 7, 2, 0)); Assert.IsNull(Read(0x10, 0x8000, 2, 0));
        Assert.IsNull(MediaCard.Read(new Message { Msg = 0x219, WParam = 7 }));
    }
}
