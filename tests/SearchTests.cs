using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Twin;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace Twin.Tests;

// Search through its interface: what is found, in which order, and what drops out. Files are real (a temporary folder), OneDrive is recorded answers.
[TestClass]
public sealed class SearchTests
{
    private string _dir = "";

    [TestInitialize]
    public void MakeFolder() { _dir = TestFiles.NewDir(); }

    [TestCleanup]
    public void DeleteFolder() => Directory.Delete(_dir, true);

    private void Files(params string[] names) { foreach (var n in names) File_(n, ""); }

    private void File_(string name, string text)
    {
        var p = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
    }

    private static (List<string> Hits, Search Search, List<Entry> Entries) Run(SearchQuery q, bool hidden = true, Search.OnlineHits? online = null)
    {
        var s = Search.Start(q, hidden, online); var l = new List<Entry>();
        var end = DateTime.UtcNow.AddSeconds(20);
        while (s.Running) { Assert.IsTrue(DateTime.UtcNow < end, "the search does not end"); s.Take(l); Thread.Sleep(2); }
        l.Sort(s.Compare);
        return (l.Select(e => Path.Combine(e.Folder ?? "", e.Name)).ToList(), s, l);
    }

    private void Finds(string text, string expected, bool sub = true, bool content = false, bool hidden = true) =>
        Assert.AreEqual(expected, string.Join("|", Run(new SearchQuery(_dir, text, sub, content), hidden).Hits));

    // ---- names ----

    [TestMethod]
    public void AllWordsMustBeInTheName()
    {
        Files("report 2024.txt", "2024 final report.txt", "report.txt");
        Finds("Report 2024", "report 2024.txt|2024 final report.txt");
    }

    [TestMethod]
    public void WildcardsCoverTheWholeName() { Files("a.cs", "a.csproj", "b.txt"); Finds("*.cs", "a.cs"); Finds("?.txt", "b.txt"); }

    [TestMethod]
    public void SemicolonSeparatesAlternatives() { Files("a.cs", "b.txt", "c.md"); Finds("*.cs;*.txt", "a.cs|b.txt"); Finds(" *.md ; ; a ", "a.cs|c.md"); }

    [TestMethod]
    public void SemicolonAndWordsCombine() { Files("red car.txt", "red bus.txt", "blue car.txt", "boat.md"); Finds("red car;*.md", "red car.txt|boat.md"); }

    [TestMethod]
    public void BestHitsComeFirst()
    {
        Files("my note.txt", "note.txt", "notebook.txt", "b\\note.txt", "a\\note.txt");
        Finds("note", "note.txt|a\\note.txt|b\\note.txt|notebook.txt|my note.txt");
    }

    [TestMethod]
    public void TheFullNameComesFirst() { Files("twin.csproj", "twin.csproj.bak", "my twin.csproj"); Finds("twin.csproj", "twin.csproj|twin.csproj.bak|my twin.csproj"); }

    [TestMethod]
    public void FoldersAreFoundToo() { Files("x\\deep\\file.txt"); Finds("deep", "x\\deep"); }

    [TestMethod]
    public void WithoutSubfolders() { Files("hit.txt", "x\\hit.txt"); Finds("hit", "hit.txt", sub: false); }

    [TestMethod]
    public void HiddenFilesFollowTheSetting()
    {
        Files("hit1.txt", "hit2.txt"); File.SetAttributes(Path.Combine(_dir, "hit2.txt"), FileAttributes.Hidden);
        Finds("hit", "hit1.txt|hit2.txt"); Finds("hit", "hit1.txt", hidden: false);
    }

    [TestMethod]
    public void NothingToLookFor() { Files("a;b.txt"); Finds("", ""); Finds(" ; ", ""); }

    [TestMethod]
    public void AllDrivesNeedTwoCharacters()
    {
        Assert.IsFalse(new SearchQuery("", "a").CanRun); Assert.IsTrue(new SearchQuery("", "ab").CanRun); Assert.IsTrue(new SearchQuery("C:\\", "a").CanRun);
    }

    // ---- regular expressions ----

    [TestMethod]
    public void ARegularExpressionNeedsNoSwitch() { Files("log.txt", "log1.txt", "log22.txt", "my log3.txt"); Finds("^log\\d+\\.txt$", "log1.txt|log22.txt"); Finds("log\\d", "log1.txt|log22.txt|my log3.txt"); }

    [TestMethod]
    public void NamesWithBracketsAreStillFoundByTheirLetters() { Files("report (1).txt", "[draft-2].txt", "a;b.txt"); Finds("report (1)", "report (1).txt"); Finds("[draft-2]", "[draft-2].txt"); }

    [TestMethod]
    public void BadPatternIsReportedAndItsLettersSearched()
    {
        Files("a^(.txt", "a.txt");
        var (hits, s, _) = Run(new SearchQuery(_dir, "a^("));
        Assert.IsFalse(s.BadPattern); CollectionAssert.AreEqual(new[] { "a^(.txt" }, hits);      // (no mark of an expression)
        (hits, s, _) = Run(new SearchQuery(_dir, "^a^("));
        Assert.IsTrue(s.BadPattern); Assert.IsEmpty(hits); Assert.IsNull(s.Error);
    }

    // ---- contents ----

    [TestMethod]
    public void ContentsIgnoreCaseAndNames() { File_("a.txt", "one Needle two"); File_("needle.txt", "nothing"); File_("x\\b.txt", "needle"); Finds("NEEDLE", "a.txt|x\\b.txt", content: true); }

    [TestMethod]
    public void ContentsWithNamesFindFilesByEitherAndNamesComeFirst()
    {
        File_("a.txt", "one Needle two"); File_("my needle.txt", "nothing"); File_("x\\needle.md", "needle"); File_("needles\\b.txt", "no");      // (a folder is no hit)
        string Found(string text) => string.Join("|", Run(new SearchQuery(_dir, text, Content: true, Names: true)).Hits);
        Assert.AreEqual("x\\needle.md|my needle.txt|a.txt", Found("needle"));
        Assert.AreEqual("a.txt|needles\\b.txt|x\\needle.md|my needle.txt", Found("*.txt;*.md"));
    }

    [TestMethod]
    public void ContentsTakeTheTextAsItIs() { File_("a.txt", "x; y*"); File_("b.txt", "x"); File_("c.txt", "y"); Finds("x; y*", "a.txt", content: true); }

    [TestMethod]
    public void ContentsAcrossABlock()
    {
        foreach (var at in new[] { 65530, 65536, 131070 }) File_($"{at}.txt", new string('.', at) + "needle" + new string('.', 100));
        Finds("needle", "131070.txt|65530.txt|65536.txt", content: true);
    }

    [TestMethod]
    public void ContentsTakeWildcardsAndRegularExpressions() { File_("a.txt", "x\nclass KeyBar : Control\n"); File_("b.txt", "my class KeyBar"); Finds("class*Control", "a.txt", content: true); Finds("^class \\w+", "a.txt", content: true); }

    // ---- after something changed ----

    [TestMethod]
    public void DeletedFilesDropOut()
    {
        Files("hit1.txt", "x\\hit2.txt");
        var (_, s, hits) = Run(new SearchQuery(_dir, "hit"));
        File.Delete(Path.Combine(_dir, "x", "hit2.txt"));
        s.DropGone(hits);
        Assert.AreEqual("hit1.txt", hits.Single().Name);
    }

    [TestMethod]
    public void MissingFolderIsAnError() => Assert.IsNotNull(Run(new SearchQuery(Path.Combine(_dir, "nope"), "a")).Search.Error);

    [TestMethod]
    public void AStoppedSearchEndsWithoutAHit()      // typing starts a new search at every pause; the old ones must not go on reading the disk
    {
        var s = Search.Start(new SearchQuery(Environment.GetFolderPath(Environment.SpecialFolder.Windows), Guid.NewGuid().ToString()), true);
        Thread.Sleep(100); s.Stop();
        var l = new List<Entry>(); var end = DateTime.UtcNow.AddMilliseconds(1000);
        while (s.Running && DateTime.UtcNow < end) { s.Take(l); Thread.Sleep(2); }
        Assert.IsFalse(s.Running); Assert.IsNull(s.Error);
    }

    // ---- OneDrive (recorded answers) ----

    private static string Item(string name, string parent, bool folder = false) =>
        $"{{\"name\":\"{name}\",\"size\":5,\"lastModifiedDateTime\":\"2026-01-02T03:04:05Z\",{(folder ? "\"folder\":{}" : "\"file\":{}")},\"parentReference\":{{\"path\":\"/drives/d1/root:{parent}\"}}}}";

    private static Search.OnlineList Drive(params (string Dir, string[] Names)[] folders) => dir =>
        folders.Single(f => f.Dir == dir).Names.Select(n => { var e = new Entry { IsDir = n.EndsWith('/'), IsShortcut = n.StartsWith('>') }; e.Rename(n.Trim('>', '/')); return e; }).ToList();

    [TestMethod]
    public void OneDriveAndGoogleDriveAreReadFolderByFolderForPatterns()
    {
        foreach (var root in new[] { @"onedrive:\x", @"gdrive:\x" })
        {
            var drive = Drive((root, ["a.JPG", "b.txt", "sub/", ">linked/"]), (root + @"\sub", ["c.mp4", "deep/"]), (root + @"\sub\deep", ["d.png"]));
            Search.OnlineHits none = (_, _) => throw new AssertFailedException("the drive's own search knows no patterns");
            List<string> Find(SearchQuery q)
            {
                var s = Search.Start(q, true, none, drive); var l = new List<Entry>(); var end = DateTime.UtcNow.AddSeconds(20);
                while (s.Running) { Assert.IsTrue(DateTime.UtcNow < end); s.Take(l); Thread.Sleep(2); }
                Assert.IsNull(s.Error);
                return l.Select(e => Path.Combine(e.Folder ?? "", e.Name)).Order().ToList();
            }
            CollectionAssert.AreEqual(new[] { "a.JPG", @"sub\c.mp4", @"sub\deep\d.png" }, Find(new(root, Media.Query)));
            CollectionAssert.AreEqual(new[] { "a.JPG" }, Find(new(root, Media.Query, Sub: false)));
            CollectionAssert.AreEqual(new[] { @"sub\deep\d.png" }, Find(new(root, @"^d\.")));
        }
    }

    private static Search.OnlineHits Recorded(string rootInDrive, params string[] items) =>
        (_, _) => OnlineDrive.Hits(items.Select(i => JsonDocument.Parse($"{{\"value\":[{i}]}}").RootElement), rootInDrive);

    [TestMethod]
    public void OneDriveHitsKnowTheirFolder()
    {
        var (hits, s, entries) = Run(new SearchQuery("onedrive:\\My Files", "car"), online: Recorded("My Files",
            Item("car.txt", "/My%20Files"), Item("car2.txt", "/My%20Files/%C5%A0koda/Old"), Item("mycar", "/My Files", folder: true)));
        Assert.AreEqual("car.txt|Škoda\\Old\\car2.txt|mycar", string.Join("|", hits));
        Assert.AreEqual("onedrive:\\My Files\\Škoda\\Old\\car2.txt", s.PathOf(entries[1]));
    }

    [TestMethod]
    public void SharedFolderPathsStartAtTheFolder() =>      // the folder behind the link is /Public/Photos in the owner's drive
        Assert.AreEqual("a.jpg|2024\\ab.jpg", string.Join("|", Run(new SearchQuery("onedrive:\\?Photos", "a"), online: Recorded("Public/Photos", Item("a.jpg", "/Public/Photos"), Item("ab.jpg", "/Public/Photos/2024"))).Hits));

    [TestMethod]
    public void OneDriveNamesAreNarrowed()      // its search also answers with files that only contain the word
    {
        var answer = Recorded("", Item("car.txt", ""), Item("notes.txt", ""), Item("car.md", "/x"));
        Assert.AreEqual("x\\car.md|car.txt", string.Join("|", Run(new SearchQuery("onedrive:\\", "car"), online: answer).Hits));
        Assert.AreEqual("car.txt", string.Join("|", Run(new SearchQuery("onedrive:\\", "car", Sub: false), online: answer).Hits));
        Assert.AreEqual("car.txt|notes.txt|x\\car.md", string.Join("|", Run(new SearchQuery("onedrive:\\", "car", Content: true), online: answer).Hits));
    }

    [TestMethod]
    public void OneDriveIsAskedPerAlternative()
    {
        var asked = new List<string>();
        var (hits, _, _) = Run(new SearchQuery("onedrive:\\", "cs;txt"), online: (_, t) => { asked.Add(t); return OnlineDrive.Hits(new[] { JsonDocument.Parse($"{{\"value\":[{Item("a.cs", "")},{Item("b.txt", "")}]}}").RootElement }, ""); });
        Assert.AreEqual("cs|txt", string.Join("|", asked)); Assert.AreEqual("a.cs|b.txt", string.Join("|", hits));      // found twice, shown once
    }

    [TestMethod]
    public void OnlyWhatWasRemovedLeavesOneDriveHits()
    {
        var (_, s, hits) = Run(new SearchQuery("onedrive:\\", "a"), online: Recorded("", Item("a.txt", ""), Item("a1.txt", "/x"), Item("ax.txt", "/x/y"), Item("a2.txt", "/xy")));
        s.DropGone(hits); Assert.HasCount(4, hits);
        s.DropGone(hits, new[] { "onedrive:\\a.txt" }); Assert.HasCount(3, hits);
        s.DropGone(hits, new[] { "onedrive:\\X" }); Assert.AreEqual("a2.txt", hits.Single().Name);      // a folder takes its contents along
    }

    [TestMethod]
    public void OneDriveErrorIsReported() =>
        Assert.AreEqual("No connection to OneDrive", Run(new SearchQuery("onedrive:\\", "a"), online: (_, _) => throw new IOException("No connection to OneDrive")).Search.Error);

    // In Czech "ch" is one letter: compared by that language, "c" is not in "Archive".
    [TestMethod]
    public void TheLanguageOfTheUserDoesNotHideFiles()
    {
        Files("Archive.txt", "Chrome.lnk", "Technical.txt"); var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.CurrentCulture = new("cs-CZ");
            Finds("tec", "Technical.txt"); Finds("arc", "Archive.txt"); Assert.HasCount(3, Run(new SearchQuery(_dir, "c")).Hits); Assert.IsTrue("Chrome".StartsWith("c", Search.Same));
        }
        finally { System.Globalization.CultureInfo.DefaultThreadCurrentCulture = null; System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [TestMethod]
    public void TextInOldEncodings()
    {
        var old = System.Text.CodePagesEncodingProvider.Instance.GetEncoding(1250)!; const string text = "Toto je Příloha č. 5, šťastně";
        var fallback = System.Text.Encoding.GetEncoding("utf-8", System.Text.EncoderFallback.ReplacementFallback, new Search.Ansi(1250)); Assert.AreEqual(text + text, fallback.GetString(old.GetBytes(text).Concat(System.Text.Encoding.UTF8.GetBytes(text)).ToArray()));
        File.WriteAllBytes(Path.Combine(_dir, "u16.txt"), new System.Text.UnicodeEncoding(false, false).GetBytes(text)); File.WriteAllBytes(Path.Combine(_dir, "u16be.txt"), new System.Text.UnicodeEncoding(true, false).GetBytes(text)); File_("u8.txt", text);
        Finds("příloha", "u16.txt|u16be.txt|u8.txt", content: true); Finds("toto je", "u16.txt|u16be.txt|u8.txt", content: true);
    }

    [TestMethod]
    public void HitsStayWhenThePlaceDoesNotAnswer()
    {
        Files("a.txt", "b.txt"); var (_, s, l) = Run(new SearchQuery(_dir, "*.txt")); File.Delete(Path.Combine(_dir, "a.txt")); Assert.HasCount(1, s.Gone(l));
        Directory.Move(_dir, _dir + "x"); try { Assert.IsEmpty(s.Gone(l)); } finally { Directory.Move(_dir + "x", _dir); }
    }

    [TestMethod]
    public void AHitWithADotAtTheEndStays() { Files("note"); File.WriteAllText(@"\\?\" + _dir + @"\note.", ""); var (h, s, l) = Run(new SearchQuery(_dir, "note")); Assert.HasCount(2, h); s.DropGone(l); Assert.HasCount(2, l); }

    [TestMethod]
    public void OldCzechTextIsFoundOnAnyWindows()
    {
        File.WriteAllBytes(Path.Combine(_dir, "old.txt"), System.Text.CodePagesEncodingProvider.Instance.GetEncoding(1250)!.GetBytes("velmi žluťoučký kůň")); Finds("žluťoučký kůň", "old.txt", content: true); Assert.AreEqual(1251, Search.PageFor("привет"));
    }

    // ---- inside a ZIP archive ----

    private string Zipped(params (string Name, string Text)[] entries)
    {
        var zip = Path.Combine(_dir, "a.zip");
        using var za = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create);
        foreach (var (name, text) in entries)
        {
            var e = za.CreateEntry(name);
            using var w = new StreamWriter(e.Open()); w.Write(text);
        }
        return zip;
    }

    private string Tree() => Zipped(("readme.txt", "hello world"), ("docs/guide.md", "install guide"), ("docs/deep/notes.txt", "a secret word"), ("src/a.cs", "class A {}"), ("empty/", ""));

    private static string Names(SearchQuery q) => string.Join("|", Run(q).Hits.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));

    [TestMethod]
    public void AnArchiveIsSearchedForNamesBelowTheFolderShown()
    {
        var zip = Tree();
        Assert.AreEqual(@"docs\deep\notes.txt", Names(new SearchQuery(zip, "notes")));
        Assert.AreEqual(@"deep\notes.txt|guide.md", Names(new SearchQuery(zip + @"\docs", "*.*")));      // relative to the folder shown
        Assert.AreEqual("", Names(new SearchQuery(zip, "zzz")));
    }

    [TestMethod]
    public void AFolderThatExistsOnlyInTheNamesOfItsFilesIsAHit()
    {
        var zip = Tree();
        var (_, _, hits) = Run(new SearchQuery(zip, "deep"));
        Assert.AreEqual(1, hits.Count); Assert.IsTrue(hits[0].IsDir); Assert.AreEqual("deep", hits[0].Name); Assert.AreEqual("docs", hits[0].Folder);
        Assert.IsTrue(Run(new SearchQuery(zip, "empty")).Entries.Single().IsDir);      // a folder entry of its own
        Assert.AreEqual("docs", Names(new SearchQuery(zip, "docs")));      // listed once, however many files lie in it
    }

    [TestMethod]
    public void WithoutSubfoldersOnlyTheFolderShownIsSearched()
    {
        var zip = Tree();
        Assert.AreEqual("docs|empty|readme.txt|src", Names(new SearchQuery(zip, "*", Sub: false)));
        Assert.AreEqual("guide.md", Names(new SearchQuery(zip + @"\docs", "*.md", Sub: false)));
        Assert.AreEqual("", Names(new SearchQuery(zip + @"\docs", "notes", Sub: false)));
    }

    [TestMethod]
    public void TextInTheFilesOfAnArchiveIsFound()
    {
        var zip = Tree();
        Assert.AreEqual(@"docs\deep\notes.txt", Names(new SearchQuery(zip, "SECRET", Content: true)));
        Assert.AreEqual(@"docs\guide.md", Names(new SearchQuery(zip, "guide", Content: true, Names: true)));
        Assert.AreEqual(@"docs\guide.md|readme.txt", Names(new SearchQuery(zip, "ll", Content: true)));      // folders are never hits of a text
        Assert.AreEqual("", Names(new SearchQuery(zip, "nothing like it", Content: true)));
    }

    [TestMethod]
    public void AHitInAnArchiveHasThePathOfAnItemInIt()
    {
        var zip = Tree(); var q = new SearchQuery(zip, "notes");
        var (_, s, found) = Run(q); var hit = found.Single();
        Assert.AreEqual(zip + @"\docs\deep\notes.txt", s.PathOf(hit));
        Assert.AreEqual("docs/deep/notes.txt", ZipPath.Split(s.PathOf(hit))!.Value.Inner);
        var odd = new Entry { Folder = @"C:\x" }; odd.Rename("note.");
        Assert.AreEqual(@"\\?\C:\x\note.", PaneLocation.Of("").PathOf(odd), "a hit of This PC: Windows would take the dot away");
    }

    [TestMethod]
    public void AnArchiveSearchTakesRegularExpressions()
    {
        var zip = Tree();
        Assert.AreEqual("readme.txt", Names(new SearchQuery(zip, @"^read.*\.txt$")));
        Assert.AreEqual(@"src\a.cs", Names(new SearchQuery(zip, "a.cs")));
    }

    [TestMethod]
    public void HitsThatAreNotInTheArchiveAnyMoreDropOut()
    {
        var zip = Tree(); var q = new SearchQuery(zip, "txt");
        var (_, s, hits) = Run(q); Assert.AreEqual(2, hits.Count);
        ZipOps.Delete(zip, new List<(string Name, bool IsDir)> { ("docs/deep/notes.txt", false) });
        s.DropGone(hits); Assert.AreEqual("readme.txt", string.Join("|", hits.Select(h => h.Name)));
        File.Delete(zip); s.DropGone(hits); Assert.AreEqual(1, hits.Count);      // the archive itself is gone: the place does not answer, nothing is dropped
    }
}
