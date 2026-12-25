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

    // (CollectionAssert takes a tenth of a second for 5 MB)
    private static void Same(byte[] expected, byte[] now, string what = "") =>
        Assert.IsTrue(now.AsSpan().SequenceEqual(expected), $"{what}: {expected.Length} bytes expected, {now.Length} are there, the first {now.AsSpan().CommonPrefixLength(expected)} are the same");

    private static byte[] Noise(int seed, int size) { var b = new byte[size]; new Random(seed).NextBytes(b); return b; }
    private string FileOf(string name, byte[] data) { var p = Path.Combine(_dir, name); File.WriteAllBytes(p, data); return p; }
    private void Make(params (string Name, byte[] Data)[] files) { using var za = ZipFile.Open(_zip, ZipArchiveMode.Create); foreach (var (n, d) in files) { using var s = za.CreateEntry(n, d.Length > 100_000 ? CompressionLevel.NoCompression : CompressionLevel.Optimal).Open(); s.Write(d); } }      // (noise does not get smaller, it only takes long)
    private Dictionary<string, byte[]> Content()
    {
        using var za = ZipFile.OpenRead(_zip);
        return za.Entries.ToDictionary(e => e.FullName, e => { using var m = new MemoryStream(); using var s = e.Open(); s.CopyTo(m); Assert.AreEqual(e.Length, m.Length); return m.ToArray(); });
    }
    private void Holds(params (string Name, byte[] Data)[] files)
    {
        var c = Content();
        CollectionAssert.AreEquivalent(files.Select(f => f.Name).ToList(), c.Keys.ToList());
        foreach (var (n, d) in files) Same(d, c[n], n);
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
        Same(before, File.ReadAllBytes(_zip));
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
            Same(B, c["b"]); Same(D, c["d"]); Same(B, c["f"]);
            if (c.TryGetValue("e", out var e)) Same(A, e);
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
        Same(bad, File.ReadAllBytes(_zip));
    }

    [TestMethod] public void A_stopped_new_archive_is_gone()
    {
        Assert.ThrowsExactly<OperationCanceledException>(() => ZipOps.CreateAt(_zip, new[] { FileOf("d", D) }, new StopAt(1_000_000)));
        Assert.IsFalse(File.Exists(_zip));
    }

    [TestMethod] public void Stopped_while_extracting_there_is_no_half_file()
    {
        Make(("a", A), ("d", D), ("b", B)); var to = Path.Combine(_dir, "out"); Directory.CreateDirectory(to);
        var plan = Transfer.Plan(new[] { "a", "d", "b" }.Select(n => new OnlineItem(_zip + "\\" + n, false, default)), to, true);
        var r = plan.Run(true, null, new StopAt(2_000_000));
        Assert.IsTrue(r.Cancelled); Assert.HasCount(2, r.Left);
        CollectionAssert.AreEqual(new[] { "a" }, Directory.GetFiles(to).Select(Path.GetFileName).ToArray());
        Assert.IsTrue(Content().ContainsKey("d"));
    }

    // A full disk: writes behind some point are refused, at whatever moment that comes. (Opened like Twin does it, only shared, so that the test can lock the rest.)
    [TestMethod] public void A_refused_write_leaves_the_archive_byte_for_byte_the_same()
    {
        foreach (int size in new[] { 500, 8_000, 120_000 })
            for (int room = 10; room < size * 4; room += Math.Max(97, size * 4 / 23))
            {
                File.Delete(_zip); Make(("a", Noise(5, 3000)), ("b", Noise(6, 2000))); var before = File.ReadAllBytes(_zip);
                var files = Enumerable.Range(0, 6).Select(i => (FileOf("n" + i, Noise(10 + i, size)), "n" + i, false)).ToArray();
                using (var hold = new FileStream(_zip, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    Assert.ThrowsExactly<IOException>(() => ZipOps.Add(_zip, files, null, z => { hold.Lock(before.Length + room, 1L << 40); return ZipOps.OpenToChange(z, FileShare.ReadWrite); }), $"{size} {room}");
                }
                Same(before, File.ReadAllBytes(_zip), $"{size} {room}");
            }
    }

    // A move out of an archive that is stopped while the originals are taken out: they were copied, not moved.
    private sealed class StopWhen(Func<bool> now) : IWorkProgress { public bool Cancelled => now(); public void Report(long done, long total) { } }

    [TestMethod] public void Stopped_after_the_copy_it_says_copied_not_moved()
    {
        Make(("a", A), ("b", B), ("c", C)); var to = Path.Combine(_dir, "out"); Directory.CreateDirectory(to);
        var plan = Transfer.Plan(new[] { "a", "b" }.Select(n => new OnlineItem(_zip + "\\" + n, false, default)), to, true);
        var r = plan.Run(true, null, new StopWhen(() => File.Exists(to + "\\b")));
        Assert.IsTrue(r.Cancelled); Assert.IsEmpty(r.Left); Assert.HasCount(2, r.Kept); Assert.AreEqual("Cancelled: 2 item(s) copied, the originals are still there", r.Summary(true));
        Holds(("a", A), ("b", B), ("c", C));
    }

    [TestMethod] public void The_nearest_folder_of_one_that_is_gone_in_an_archive()
    {
        Make(("p/q/x", A), ("r", A)); Assert.AreEqual(_zip + @"\p", PaneLocation.Nearest(_zip + @"\p\z\y"));
        ZipOps.Delete(_zip, new[] { ("p/q/x", false) }); Assert.AreEqual(_zip, PaneLocation.Nearest(_zip + @"\p\q"));
        File.Delete(_zip); Assert.AreEqual(_dir, PaneLocation.Nearest(_zip + @"\p\q"));
    }

    // Twin or the computer stops dead while adding: whatever had been written by then, the archive opens again with everything it held.

    private const int Parts = 8;      // (many cuts: the parts run beside each other)
    [TestMethod] [DataRow(0)] [DataRow(1)] [DataRow(2)] [DataRow(3)] [DataRow(4)] [DataRow(5)] [DataRow(6)] [DataRow(7)]
    public void Cut_off_while_adding_the_archive_comes_back(int part)
    {
        byte[] A = ZipTests.A[..9_000], C = ZipTests.C[..7_000];
        Make(("a", A), ("b/c", C)); var before = File.ReadAllBytes(_zip); Directory.CreateDirectory(Path.Combine(_dir, "folder"));
        var inner = Path.Combine(_dir, "inner.zip"); using (var za = ZipFile.Open(inner, ZipArchiveMode.Create)) { using var s = za.CreateEntry("z", CompressionLevel.NoCompression).Open(); s.Write(Noise(9, 70_000)); }      // has an end mark of its own
        ZipOps.Add(_zip, new[] { (Path.Combine(_dir, "folder"), "folder", false), (inner, "inner.zip", false), (FileOf("d", D[..90_000]), "d", false) }, null, z => ZipOps.OpenToChange(z, FileShare.ReadWrite)); var after = File.ReadAllBytes(_zip);
        int mark = before.Length - 22; Same(new byte[4], after[mark..(mark + 4)]); before.AsSpan(mark, 4).CopyTo(after.AsSpan(mark));      // the old end mark is wiped at the very end; it was there when the power went
        Assert.IsTrue(after.AsSpan(0, before.Length).SequenceEqual(before));      // nothing else of it was touched
        var cuts = Enumerable.Range(0, 60).Select(i => before.Length + (int)((after.Length - before.Length - 1L) * i / 59)).Concat(Enumerable.Range(1, 120).Select(i => after.Length - i)).Concat(Enumerable.Range(0, 60).Select(i => before.Length + i)).Distinct();
        foreach (int cut in cuts.Where((_, i) => i % Parts == part))
            foreach (bool zeros in new[] { false, true })      // zeros: the length reached the disk, the contents did not
            {
                if (zeros && cut % 7 != 0) continue;
                var now = after[..cut]; if (zeros) { Array.Resize(ref now, after.Length); if (now.AsSpan().SequenceEqual(after)) continue; }      // (the last bytes are zeros anyway)
                Make2(now);
                CollectionAssert.AreEqual(new[] { "a", "b" }, ZipOps.Read(_zip, "", null).Select(e => e.Name).Order().ToArray(), cut + " " + zeros);
                ZipOps.Add(_zip, new[] { (FileOf("e", A), "e", false) }); Holds(("a", A), ("b/c", C), ("e", A));
            }
    }
    private void Make2(byte[] zip) => File.WriteAllBytes(_zip, zip);

    [TestMethod] public void An_archive_damaged_in_another_way_is_not_touched()
    {
        Make(("a", A), ("c", C)); var whole = File.ReadAllBytes(_zip);
        foreach (var bad in new[] { whole[..(whole.Length - 30)], whole[..200_000], whole.Concat(Noise(8, 100_000)).ToArray(), Noise(7, 50_000), Array.Empty<byte>() })
        {
            Make2(bad); Assert.ThrowsExactly<InvalidDataException>(() => ZipOps.Read(_zip, "", null)); Same(bad, File.ReadAllBytes(_zip));
        }
    }

    // An archive whose names are in an old code page, without saying so
    private void Old(int page, params (string Name, byte[] Data)[] files)
    {
        File.Delete(_zip); using var fs = new FileStream(_zip, FileMode.CreateNew); var enc = System.Text.CodePagesEncodingProvider.Instance.GetEncoding(page)!;
        using (var za = new ZipArchive(fs, ZipArchiveMode.Create, true)) for (int i = 0; i < files.Length; i++) { using var s = za.CreateEntry(new string((char)('A' + i), enc.GetByteCount(files[i].Name)), CompressionLevel.NoCompression).Open(); s.Write(files[i].Data); }
        fs.Position = 0; var b = new byte[fs.Length]; fs.ReadExactly(b);
        for (int i = 0; i < files.Length; i++) { var name = enc.GetBytes(files[i].Name); var mark = Enumerable.Repeat((byte)('A' + i), name.Length).ToArray(); int at = b.AsSpan().IndexOf(mark); name.CopyTo(b, at); at = b.AsSpan().LastIndexOf(mark); name.CopyTo(b, at); }
        fs.Position = 0; fs.Write(b);
    }

    [TestMethod] public void Old_names_are_readable_and_never_the_same()
    {
        var names = new ZipNames(852); string Read(string s, System.Text.Encoding e) => names.GetString(e.GetBytes(s));
        Assert.AreEqual("Příliš žluťoučký kůň.txt", Read("Příliš žluťoučký kůň.txt", System.Text.CodePagesEncodingProvider.Instance.GetEncoding(852)!)); Assert.AreEqual("Příliš žluťoučký kůň.txt", Read("Příliš žluťoučký kůň.txt", System.Text.Encoding.UTF8));
        foreach (int page in new[] { 437, 850, 852, 866, 932, 936, 1250, 65001, 12345 }) { var n = new ZipNames(page); Assert.AreEqual(128, Enumerable.Range(128, 128).Select(i => n.GetString(new[] { (byte)'x', (byte)i, (byte)'.' })).Distinct().Count(), page.ToString()); }
    }

    [TestMethod] public void Files_with_old_names_all_arrive()
    {
        const string one = "á-old.txt", two = "é-old.txt"; Old(852, (one, A), (two, C)); var to = Path.Combine(_dir, "out"); Directory.CreateDirectory(to);
        var items = ZipOps.Read(_zip, "", null); Assert.HasCount(2, items);
        var r = Transfer.Plan(items.Select(i => new OnlineItem(_zip + "\\" + i.Name, false, default)), to, true).Run(true);
        Assert.AreEqual(2, r.Done); Assert.IsEmpty(r.Failed); Assert.HasCount(2, Directory.GetFiles(to)); CollectionAssert.AreEquivalent(new[] { A.Length, C.Length }, Directory.GetFiles(to).Select(f => (int)new FileInfo(f).Length).ToArray()); Assert.IsEmpty(ZipOps.Read(_zip, "", null));
        Old(852, (one, A), (two, C)); ZipOps.Delete(_zip, new[] { (ZipOps.Read(_zip, "", null)[0].Name, false) }); Assert.HasCount(1, ZipOps.Read(_zip, "", null));
    }

    [TestMethod] public void Somebodys_part_file_is_left_alone()
    {
        Make(("film.part", A), ("film", C)); var to = Path.Combine(_dir, "out"); Directory.CreateDirectory(to);
        Assert.IsTrue(ZipOps.Extract(_zip, new[] { ("film.part", false, to, "film.part"), ("film", false, to, "film") }).All(x => x == null));
        Same(A, File.ReadAllBytes(to + "\\film.part")); Same(C, File.ReadAllBytes(to + "\\film")); Assert.HasCount(2, Directory.GetFiles(to));
    }

    [TestMethod] public void A_name_with_a_dot_at_the_end_does_not_replace_another_file()
    {
        Make(("note.", A)); var to = Path.Combine(_dir, "out"); Directory.CreateDirectory(to); File.WriteAllText(to + "\\note", "mine");
        var plan = Transfer.Plan(new[] { new OnlineItem(_zip + "\\note.", false, default) }, to, false); Assert.HasCount(1, plan.Clashes); plan.Run(false); Assert.AreEqual("mine", File.ReadAllText(to + "\\note"));
    }

    [TestMethod] public void An_empty_archive_that_gets_files_begins_with_a_file()
    {
        Make(); var empty = File.ReadAllBytes(_zip); ZipOps.Add(_zip, new[] { (FileOf("a1", A), "a", false) }); Holds(("a", A)); Same("PK\x3\x4"u8.ToArray(), File.ReadAllBytes(_zip)[..4]);      // 7-Zip takes one that begins with an end mark for empty
        Make2(empty); Assert.ThrowsExactly<OperationCanceledException>(() => ZipOps.Add(_zip, new[] { (FileOf("d", D), "d", false) }, new StopAt(1))); Same(empty, File.ReadAllBytes(_zip));
        Make2(empty); ZipOps.Add(_zip, new[] { (FileOf("a1", A), "a", false) }); ZipOps.Delete(_zip, new[] { ("a", false) }); ZipOps.Add(_zip, new[] { (FileOf("c1", C), "c", false) }); Holds(("c", C)); Same("PK\x3\x4"u8.ToArray(), File.ReadAllBytes(_zip)[..4]);
    }

    [TestMethod] public void A_finished_archive_that_is_damaged_later_is_not_cut()
    {
        Make(("a", A)); ZipOps.Add(_zip, new[] { (FileOf("c1", C), "c", false) }); ZipOps.Add(_zip, new[] { (FileOf("b1", A), "b", false) }); var whole = File.ReadAllBytes(_zip);
        var wrong = (byte[])whole.Clone(); wrong[^60] ^= 0xFF; wrong[^100] ^= 0xFF; wrong[^130] ^= 0xFF;
        foreach (var bad in new[] { whole[..^10], whole[..^25], whole[..(whole.Length / 2)], whole[..(A.Length + 2000)], wrong })
        {
            Make2(bad); try { ZipOps.Read(_zip, "", null); } catch (InvalidDataException) { }
            Assert.IsFalse(PaneLocation.Exists(_zip + "\\nothing")); Same(bad, File.ReadAllBytes(_zip));
        }
    }

    [TestMethod] public void Names_that_begin_with_a_dot_folder()
    {
        Make(("./a", A), ("./d/c", C)); CollectionAssert.AreEquivalent(new[] { "a", "d" }, ZipOps.Read(_zip, "", null).Select(e => e.Name).ToArray()); var to = Path.Combine(_dir, "out"); Directory.CreateDirectory(to);
        Assert.IsTrue(ZipOps.Extract(_zip, new[] { ("a", false, to, "a"), ("d", true, to, "d") }).All(x => x == null)); Assert.IsTrue(File.Exists(to + "\\d\\c")); ZipOps.Delete(_zip, new[] { ("a", false) }); Holds(("./d/c", C));
    }

    [TestMethod] public void A_folder_with_a_dot_in_its_name_gives_it_to_the_archive() { Directory.CreateDirectory(_dir + "\\v1.2.3"); Assert.AreEqual("v1.2.3.zip", Path.GetFileName(ZipOps.Compress(new[] { _dir + "\\v1.2.3" }))); Assert.AreEqual("f.zip", Path.GetFileName(ZipOps.Compress(new[] { FileOf("f.txt", A) }))); }

    [TestMethod] public void An_archive_that_only_looks_empty_is_not_wiped()
    {
        Make(("a", A)); var b = File.ReadAllBytes(_zip); Array.Clear(b, b.Length - 14, 14); Make2(b); try { ZipOps.Add(_zip, new[] { (FileOf("c1", C), "c", false) }); } catch (Exception ex) when (ex is IOException or InvalidDataException) { }
        Same(b[..(b.Length - 22)], File.ReadAllBytes(_zip)[..(b.Length - 22)]);
    }
}
