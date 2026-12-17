using Microsoft.VisualStudio.TestTools.UnitTesting;
using Twin;

namespace Twin.Tests;

// Renaming several items at once, on real files in a temporary folder. The contents say which file it was.
[TestClass]
public sealed class RenamingTests
{
    private string _dir = "";

    [TestInitialize]
    public void MakeFolder() { _dir = Path.Combine(Path.GetTempPath(), "Twin.Tests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(_dir); }

    [TestCleanup]
    public void DeleteFolder() => Directory.Delete(_dir, true);

    private void Make(params string[] files) { foreach (var f in files) { var p = Path.Combine(_dir, f); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, f); } }
    private string Show() => string.Join(" ", Directory.GetFiles(_dir, "*", SearchOption.AllDirectories).Select(f => f[(_dir.Length + 1)..] + "=" + File.ReadAllText(f)).OrderBy(x => x, StringComparer.Ordinal));
    private List<Renaming.Item> Items(params (string Path, string New)[] items) => items.Select(i => new Renaming.Item(Path.Combine(_dir, i.Path), Directory.Exists(Path.Combine(_dir, i.Path)), i.New)).ToList();
    private void Run(params (string, string)[] items) { var l = Items(items); Assert.IsNull(Renaming.Problem(l)); Renaming.Run(l); }

    [TestMethod]
    public void NamesCanMoveUp() { Make("1", "2", "3"); Run(("1", "2"), ("2", "3"), ("3", "4")); Assert.AreEqual("2=1 3=2 4=3", Show()); }

    [TestMethod]
    public void NamesCanBeSwappedAndChangeCase() { Make("a", "b", "c"); Run(("a", "b"), ("b", "a"), ("c", "C")); Assert.AreEqual("C=c a=b b=a", Show()); }

    [TestMethod]
    public void AFileInUseUndoesEverything()
    {
        Make("1", "2", "3"); var before = Show();
        foreach (var plan in new[] { new[] { ("1", "2"), ("2", "3"), ("3", "4") }, new[] { ("1", "x"), ("2", "y"), ("3", "z") } })
        {
            string problem;
            using (new FileStream(Path.Combine(_dir, "3"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) problem = Assert.ThrowsExactly<IOException>(() => Run(plan)).Message;
            StringAssert.StartsWith(problem, "Nothing was renamed - 3: "); Assert.AreEqual(before, Show());
        }
    }

    [TestMethod]
    public void AFolderAndWhatIsInIt() { Make("d\\a", "d\\b"); Run(("d", "e"), ("d\\a", "b"), ("d\\b", "a")); Assert.AreEqual("e\\a=d\\b e\\b=d\\a", Show()); }

    [TestMethod]
    public void AFolderInUseUndoesWhatIsInIt()
    {
        Make("d\\a", "d\\k"); using (new FileStream(Path.Combine(_dir, "d\\k"), FileMode.Open, FileAccess.Read, FileShare.Read)) Assert.ThrowsExactly<IOException>(() => Run(("d", "e"), ("d\\a", "b")));
        Assert.AreEqual("d\\a=d\\a d\\k=d\\k", Show());
    }

    [TestMethod]
    public void Problems()
    {
        Make("x\\a", "y\\a", "x\\b");
        Assert.IsNull(Renaming.Problem(Items(("x\\a", "n"), ("y\\a", "n"))));      // the same name in two folders is fine
        Assert.AreEqual("\"n\" would be used twice", Renaming.Problem(Items(("x\\a", "n"), ("x\\b", "N".ToLower()))));
        Assert.AreEqual("\"b\" already exists", Renaming.Problem(Items(("x\\a", "b"))));
        Make("y\\b"); Assert.AreEqual("\"b\" already exists", Renaming.Problem(Items(("x\\b", "c"), ("y\\a", "b"))));      // only the b in the other folder goes away
        Assert.AreEqual("Empty name for \"a\"", Renaming.Problem(Items(("x\\a", "")))); Assert.AreEqual("Invalid characters in \"a:b\"", Renaming.Problem(Items(("x\\a", "a:b"))));
    }

    [TestMethod]
    public void A_server_can_do_the_renames_and_a_refusal_undoes_the_rest()
    {
        var names = new List<string> { "a", "b", "c" };
        var plan = new List<Renaming.Item> { new(@"onedrive:\f\a", false, "b"), new(@"onedrive:\f\b", false, "a") };      // a swap
        Assert.IsNull(Renaming.Problem(plan, p => names.Contains(p[^1..])));
        var log = new List<string>();
        Renaming.Run(plan, (from, to, _) => log.Add(Path.GetFileName(from) + ">" + Path.GetFileName(to)));
        Assert.AreEqual(4, log.Count);      // through temporary names
        int n = 0; log.Clear();
        Assert.ThrowsExactly<IOException>(() => Renaming.Run(plan, (from, to, _) => { if (++n == 3) throw new IOException("refused"); log.Add(Path.GetFileName(from) + ">" + Path.GetFileName(to)); }));
        Assert.AreEqual(4, log.Count);      // 2 done + 2 taken back
        Assert.AreEqual("a", log[3].Split('>')[1]);      // the first one has its name back
    }
}
