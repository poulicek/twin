using System.IO.Compression;

namespace Twin.Tests;

// Changing an archive in place: what is in it afterwards, also when the change is stopped or fails on the way.
[TestClass]
public class ZipTests
{
    private string _dir = "", _zip = "";
    [TestInitialize] public void Before() { _dir = Directory.CreateTempSubdirectory("twin-zip").FullName; _zip = Path.Combine(_dir, "a.zip"); }
    [TestCleanup] public void After() => Directory.Delete(_dir, true);

    private sealed class StopAt(long at) : IWorkProgress { public long Done, Total; public bool Cancelled => Done >= at; public void Report(long done, long total) { Done = done; Total = total; } }

    private static byte[] Noise(int seed, int size) { var b = new byte[size]; new Random(seed).NextBytes(b); return b; }
    private string FileOf(string name, byte[] data) { var p = Path.Combine(_dir, name); File.WriteAllBytes(p, data); return p; }
    private void Make(params (string Name, byte[] Data)[] files) { using var za = ZipFile.Open(_zip, ZipArchiveMode.Create); foreach (var (n, d) in files) { using var s = za.CreateEntry(n).Open(); s.Write(d); } }
    private Dictionary<string, byte[]> Content()
    {
        using var za = ZipFile.OpenRead(_zip);
        return za.Entries.ToDictionary(e => e.FullName, e => { using var m = new MemoryStream(); using var s = e.Open(); s.CopyTo(m); Assert.AreEqual(e.Length, m.Length); return m.ToArray(); });
    }
    private void Holds(params (string Name, byte[] Data)[] files)
    {
        var c = Content();
        CollectionAssert.AreEquivalent(files.Select(f => f.Name).ToList(), c.Keys.ToList());
        foreach (var (n, d) in files) CollectionAssert.AreEqual(d, c[n], n);
    }

    private static readonly byte[] A = Noise(1, 300_000), B = Noise(2, 3_000_000), C = Noise(3, 700_000), D = Noise(4, 5_000_000);

    [TestMethod] public void Adding_keeps_what_was_there()
    {
        Make(("a", A), ("b", B)); long before = new FileInfo(_zip).Length;
        ZipOps.Add(_zip, new[] { (FileOf("d", D), "x/d", false) });
        Holds(("a", A), ("b", B), ("x/d", D));
        Assert.IsTrue(new FileInfo(_zip).Length < before + D.Length + 10_000);
    }

    [TestMethod] public void Stopped_while_adding_the_archive_is_byte_for_byte_the_same()
    {
        Make(("a", A), ("b", B)); var before = File.ReadAllBytes(_zip); var stop = new StopAt(2_000_000);
        Assert.ThrowsExactly<OperationCanceledException>(() => ZipOps.Add(_zip, new[] { (FileOf("d", D), "d", false), (FileOf("a2", C), "a", true) }, stop));
        Assert.IsTrue(stop.Done < stop.Total);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(_zip));
    }

    [TestMethod] public void Replacing_gives_the_room_of_the_old_file_back()
    {
        Make(("a", A), ("b", B), ("c", C));
        ZipOps.Add(_zip, new[] { (FileOf("n", A), "b", true) });
        Holds(("a", A), ("b", A), ("c", C));
        Assert.IsTrue(new FileInfo(_zip).Length < 2 * A.Length + C.Length + 10_000);
    }

    [TestMethod] public void Stopped_while_giving_room_back_the_new_file_counts()
    {
        Make(("a", A), ("b", C), ("c", B), ("e", B));
        ZipOps.Add(_zip, new[] { (FileOf("n", A), "b", true) }, new StopAt(A.Length + 100_000));
        Holds(("a", A), ("b", A), ("c", B), ("e", B));
    }

    [TestMethod] public void Deleting_moves_the_rest_down()
    {
        Make(("a", A), ("b", B), ("d/c", C), ("d/d", D), ("e", A));
        ZipOps.Delete(_zip, new[] { ("a", false), ("d", true) });
        Holds(("b", B), ("e", A));
        Assert.IsTrue(new FileInfo(_zip).Length < A.Length + B.Length + 10_000);
    }

    [TestMethod] public void Stopped_while_deleting_nothing_that_stays_is_damaged()
    {
        for (long at = 0; at < 12_000_000; at += 900_000)
        {
            File.Delete(_zip); Make(("a", A), ("b", B), ("c", C), ("d", D), ("e", A), ("f", B));
            try { ZipOps.Delete(_zip, new[] { ("a", false), ("c", false), ("e", false) }, new StopAt(at)); } catch (OperationCanceledException) { }
            var c = Content();
            CollectionAssert.AreEqual(B, c["b"]); CollectionAssert.AreEqual(D, c["d"]); CollectionAssert.AreEqual(B, c["f"]);
            if (c.TryGetValue("e", out var e)) CollectionAssert.AreEqual(A, e);
            if (at == 0) Assert.HasCount(6, c);
        }
    }

    [TestMethod] public void The_last_file_can_go_and_others_can_come()
    {
        Make(("a", A)); ZipOps.Delete(_zip, new[] { ("a", false) }); Holds();
        ZipOps.Add(_zip, new[] { (FileOf("b", B), "b", false) }); Holds(("b", B));
    }

    [TestMethod] public void A_comment_stays()
    {
        Make(("a", A), ("b", B)); using (var za = ZipFile.Open(_zip, ZipArchiveMode.Update)) za.Comment = "hello";
        ZipOps.Add(_zip, new[] { (FileOf("c", C), "c", false) }); ZipOps.Delete(_zip, new[] { ("a", false) });
        Holds(("b", B), ("c", C)); using var z = ZipFile.OpenRead(_zip); Assert.AreEqual("hello", z.Comment);
    }

    [TestMethod] public void More_files_than_the_old_format_counts()
    {
        using (var za = ZipFile.Open(_zip, ZipArchiveMode.Create)) for (int i = 0; i < 70_000; i++) za.CreateEntry("f" + i);
        ZipOps.Add(_zip, new[] { (FileOf("c", C), "c", false) }); ZipOps.Delete(_zip, new[] { ("f0", false), ("f69999", false) });
        using var z = ZipFile.OpenRead(_zip); Assert.HasCount(69_999, z.Entries); Assert.IsNotNull(z.GetEntry("c"));
    }

    [TestMethod] public void A_damaged_archive_is_not_touched()
    {
        Make(("a", A), ("b", B)); var bad = File.ReadAllBytes(_zip)[..^40]; File.WriteAllBytes(_zip, bad);
        Assert.Throws<Exception>(() => ZipOps.Add(_zip, new[] { (FileOf("c", C), "c", false) })); Assert.Throws<Exception>(() => ZipOps.Delete(_zip, new[] { ("a", false) }));
        CollectionAssert.AreEqual(bad, File.ReadAllBytes(_zip));
    }

    [TestMethod] public void A_stopped_new_archive_is_gone()
    {
        Assert.ThrowsExactly<OperationCanceledException>(() => ZipOps.CreateAt(_zip, new[] { FileOf("d", D) }, new StopAt(1_000_000)));
        Assert.IsFalse(File.Exists(_zip));
    }

    [TestMethod] public void Stopped_while_extracting_there_is_no_half_file()
    {
        Make(("a", A), ("d", D), ("b", B)); var to = Path.Combine(_dir, "out"); Directory.CreateDirectory(to);
        var plan = Transfer.Plan(new[] { "a", "d", "b" }.Select(n => new OnlineDrive.Item(_zip + "\\" + n, false, default)), to, true);
        var r = plan.Run(true, null, new StopAt(2_000_000));
        Assert.IsTrue(r.Cancelled); Assert.HasCount(2, r.Left);
        CollectionAssert.AreEqual(new[] { "a" }, Directory.GetFiles(to).Select(Path.GetFileName).ToArray());
        Assert.IsTrue(Content().ContainsKey("d"));
    }
}
