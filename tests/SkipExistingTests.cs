namespace Twin.Tests;

// "Skip existing": what is there already, and the name of what is not.
[TestClass]
public class SkipExistingTests
{
    private string _dir = "";
    [TestInitialize] public void Before() => _dir = TestFiles.NewDir();
    [TestCleanup] public void After() => Directory.Delete(_dir, true);

    // There: names with their contents; the file has the content "x".
    private static string Of(string name, params string[] there)
    {
        var d = there.Select(t => t.Split('=')).ToDictionary(t => t[0], t => t[1], StringComparer.OrdinalIgnoreCase);
        var f = SkipExisting.Of(name, d.ContainsKey, n => d[n] == "x");
        return (f.Skip ? "skip " : f.Renamed ? "as " : "") + f.Name;
    }

    [TestMethod] public void The_same_content_is_skipped_and_another_one_gets_a_free_number()
    {
        Assert.AreEqual("a.jpg", Of("a.jpg"));
        Assert.AreEqual("skip a.jpg", Of("a.jpg", "A.JPG=x"));
        Assert.AreEqual("as a (2).jpg", Of("a.jpg", "a.jpg=y"));
        Assert.AreEqual("as a (3).jpg", Of("a.jpg", "a.jpg=y", "a (2).jpg=z"));
        Assert.AreEqual("as noext (2)", Of("noext", "noext=y")); Assert.AreEqual("as .ignore (2)", Of(".ignore", ".ignore=y"));
    }

    [TestMethod] public void What_arrived_under_a_number_before_is_found_again()
    {
        Assert.AreEqual("skip a (3).jpg", Of("a.jpg", "a.jpg=y", "a (2).jpg=z", "a (3).jpg=x"));
        Assert.AreEqual("skip a_2.jpg", Of("a.jpg", "a.jpg=y", "a_1.jpg=z", "a_2.jpg=x"));      // (numbered by another program)
    }

    private string Make(string name, byte[] bytes) { var p = Path.Combine(_dir, name); File.WriteAllBytes(p, bytes); return p; }

    [TestMethod] public void Files_are_compared_by_size_and_samples()
    {
        var big = new byte[200_000]; new Random(1).NextBytes(big); var end = big.ToArray(); end[^1] ^= 1; var start = big.ToArray(); start[0] ^= 1;
        var small = new byte[30_000]; var middle = small.ToArray(); middle[17_001] = 1;
        string a = Make("a", big), s = Make("s", small);
        Assert.IsTrue(SkipExisting.Same(a, Make("b", big))); Assert.IsFalse(SkipExisting.Same(a, Make("c", end))); Assert.IsFalse(SkipExisting.Same(a, Make("d", start)));
        Assert.IsFalse(SkipExisting.Same(a, Make("e", big[..^1]))); Assert.IsFalse(SkipExisting.Same(s, Make("f", middle)), "all of a small file is compared");
        Assert.IsTrue(SkipExisting.Same(Make("g", []), Make("h", []))); Assert.IsFalse(SkipExisting.Same(a, Path.Combine(_dir, "none")));
    }

    [TestMethod] public void A_file_that_is_not_on_this_device_is_told_by_its_size_and_never_read()
    {
        string a = Make("a", [1, 2, 3]), b = Make("b", [4, 5, 6]);
        File.SetAttributes(b, FileAttributes.Offline);      // (the recall flags cannot be set by a program; slow storage is the same rule)
        using (new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.None)) Assert.IsTrue(SkipExisting.Same(a, b), "reading it would fail here");
        Assert.IsFalse(SkipExisting.Same(Make("c", [1]), b));
    }

    [TestMethod] public void How_many_are_new_is_told_by_name_and_size()
    {
        var there = new Dictionary<string, Dictionary<string, long>> { ["2024"] = new() { ["a.jpg"] = 5, ["b.jpg"] = 5 }, ["2023"] = new() };
        int? New(params (string, string, long)[] files) => SkipExisting.CountNew(files, d => there[d], () => false);
        Assert.AreEqual(0, New(("2024", "a.jpg", 5))); Assert.AreEqual(1, New(("2024", "a.jpg", 6))); Assert.AreEqual(1, New(("2023", "a.jpg", 5)));
        Assert.AreEqual(2, New(("2023", "a.jpg", 5), ("2023", "a.jpg", 5)), "two of one name from two folders");
        Assert.IsNull(SkipExisting.CountNew([("2024", "a.jpg", 5)], d => there[d], () => true));
    }
}
