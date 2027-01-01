using System.Runtime.InteropServices;

namespace Twin.Tests;

// Which files are the same, on real files of a temporary folder, through the search that finds them.
[TestClass]
public sealed class DuplicateFinderTests
{
    private string _dir = "";
    [TestInitialize] public void Before() => _dir = TestFiles.NewDir();
    [TestCleanup] public void After() => Directory.Delete(_dir, true);

    private string Put(string name, byte[] bytes) { var p = Path.Combine(_dir, name); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllBytes(p, bytes); return p; }
    private static byte[] Bytes(int n, int seed = 1, int change = -1) { var b = new byte[n]; new Random(seed).NextBytes(b); if (change >= 0) b[change] ^= 1; return b; }

    private static (List<Entry> Hits, Search Search) Run(SearchQuery q, bool hidden = true)
    {
        var s = Search.Start(q, hidden); var l = new List<Entry>(); var end = DateTime.UtcNow.AddSeconds(30);
        while (s.Running) { Assert.IsTrue(DateTime.UtcNow < end, "the search does not end"); s.Take(l); Thread.Sleep(2); }
        return (l, s);
    }

    // "a.jpg=sub\b.jpg | …": the groups, as they were found
    private string Groups(string text = Duplicates.Query, bool sub = true, bool hidden = true) =>
        string.Join(" | ", Run(new(_dir, text, sub), hidden).Hits.GroupBy(e => e.Group).Select(g => string.Join("=", g.Select(PaneList.Key).Order(StringComparer.Ordinal))));

    [TestMethod] public void Files_with_the_same_contents_are_a_group_whatever_their_names_and_folders()
    {
        Put("a.jpg", Bytes(500)); Put(@"sub\b.bin", Bytes(500)); Put("c.jpg", Bytes(500, seed: 2)); Put("a.txt", Bytes(501));
        Put("x1", Bytes(300_000, 3)); Put("x2", Bytes(300_000, 3)); Put(@"sub\x3", Bytes(300_000, 3));
        Assert.AreEqual(@"sub\x3=x1=x2 | a.jpg=sub\b.bin", Groups(), "the most to free first");
    }

    [TestMethod] public void One_byte_anywhere_makes_another_file()
    {
        const int n = 400_000;
        Put("a", Bytes(n)); Put("first", Bytes(n, change: 0)); Put("middle", Bytes(n, change: n / 2)); Put("last", Bytes(n, change: n - 1));
        Assert.AreEqual("", Groups());
        foreach (int size in new[] { 1, DuplicateFinder.Edge, DuplicateFinder.Edge + 1, 2 * DuplicateFinder.Edge, 2 * DuplicateFinder.Edge + 1 })      // (around what the two ends cover)
        {
            foreach (var f in Directory.GetFiles(_dir)) File.Delete(f);
            Put("a", Bytes(size)); Put("b", Bytes(size)); Put("c", Bytes(size, change: size / 2)); Put("d", Bytes(size, change: size - 1));
            if (size == 1) File.Delete(Path.Combine(_dir, "d"));
            Assert.AreEqual("a=b", Groups(), size.ToString());
        }
    }

    [TestMethod] public void Two_different_pairs_with_the_same_ends_stay_two_groups()
    {
        const int n = 400_000;
        Put("a1", Bytes(n)); Put("a2", Bytes(n)); Put("b1", Bytes(n, change: n / 2)); Put("b2", Bytes(n, change: n / 2));
        CollectionAssert.AreEquivalent(new[] { "a1=a2", "b1=b2" }, Groups().Split(" | "));
    }

    [TestMethod] public void Empty_files_are_no_duplicates() { Put("a", []); Put("b", []); Assert.AreEqual("", Groups()); }

    [TestMethod] public void What_follows_the_word_limits_the_files_by_name_and_the_options_count()
    {
        foreach (var f in new[] { "a.jpg", "b.jpg", "c.txt", @"sub\d.jpg" }) Put(f, Bytes(50));
        Assert.AreEqual(@"a.jpg=b.jpg=sub\d.jpg", Groups("duplicates: *.jpg")); Assert.AreEqual("a.jpg=b.jpg=c.txt", Groups(sub: false));
        File.SetAttributes(Path.Combine(_dir, "a.jpg"), FileAttributes.Hidden);
        Assert.AreEqual("b.jpg=c.txt", Groups(sub: false, hidden: false));
    }

    [TestMethod] public void A_file_that_is_not_on_this_device_is_counted_and_never_read()
    {
        Put("a", Bytes(900)); Put("b", Bytes(900)); var online = Put("online", Bytes(900));
        File.SetAttributes(online, FileAttributes.Offline);      // (the mark of files that are slow or remote: the one a test can set)
        var (hits, s) = Run(new(_dir, Duplicates.Query));
        Assert.AreEqual("a b", string.Join(" ", hits.Select(e => e.Name).Order())); Assert.AreEqual(1, s.Skipped);
    }

    [TestMethod] public void A_file_that_cannot_be_read_is_counted()
    {
        Put("a", Bytes(900)); Put("b", Bytes(900));
        using var held = new FileStream(Put("c", Bytes(900)), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var (hits, s) = Run(new(_dir, Duplicates.Query));
        Assert.HasCount(2, hits); Assert.AreEqual(1, s.Unread);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool CreateHardLink(string link, string file, nint none);
    [TestMethod] public void Two_names_of_one_file_are_no_copies()
    {
        var a = Put("a", Bytes(900)); Assert.IsTrue(CreateHardLink(Path.Combine(_dir, "b"), a, 0));
        Assert.AreEqual("", Groups());
        Put("c", Bytes(900)); Assert.HasCount(2, Run(new(_dir, Duplicates.Query)).Hits);
    }

    // The limit of a search is one of hits: everything is compared.
    [TestMethod] public void More_files_than_a_search_shows_are_compared()
    {
        IEnumerable<Entry> Files()
        {
            for (int i = 0; i < Search.MaxHits + 5000; i++) yield return new Entry { Name = "n" + i, Size = 1_000_000 + i };
            foreach (var n in new[] { "a", "b" }) yield return new Entry { Name = n, Size = 900 };
        }
        Put("a", Bytes(900)); Put("b", Bytes(900));
        var found = new List<Entry>();
        new DuplicateFinder(e => Path.Combine(_dir, e.Name), default).Find(Files(), found.AddRange);
        Assert.AreEqual("a b", string.Join(" ", found.Select(e => e.Name)));
    }

    [TestMethod] public void It_can_be_stopped_while_it_reads()
    {
        Put("a", Bytes(30_000_000)); Put("b", Bytes(30_000_000));
        using var stop = new CancellationTokenSource(); var found = new List<Entry>();
        var finder = new DuplicateFinder(e => { if (e.Number++ == 1) stop.Cancel(); return Path.Combine(_dir, e.Name); }, stop.Token);      // (asked the second time = for the contents)
        Assert.Throws<OperationCanceledException>(() => finder.Find([new Entry { Name = "a", Size = 30_000_000 }, new Entry { Name = "b", Size = 30_000_000 }], found.AddRange));
        Assert.HasCount(0, found); Assert.StartsWith("Comparing contents", finder.Progress);
    }

    [TestMethod] public void Only_a_folder_on_a_disk_is_searched()
    {
        foreach (var root in new[] { "", @"onedrive:\x", TestFiles.Zip(Path.Combine(_dir, "a.zip"), "a=1", "b=1") })
        {
            var (hits, s) = Run(new(root, Duplicates.Query));
            Assert.HasCount(0, hits); Assert.AreEqual(Duplicates.Refusal, s.Error, root);
        }
    }
}
