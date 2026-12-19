using Microsoft.VisualStudio.TestTools.UnitTesting;
using Twin;

namespace Twin.Tests;

// What the address bar offers before anything is typed: the preset and the last three searches.
[TestClass]
public sealed class SearchSuggestionsTests
{
    [TestMethod]
    public void The_preset_is_first_and_not_forgettable()
    {
        var rows = SearchSuggestions.For(new[] { "invoice" }, true);
        Assert.AreEqual("Media files", rows[0].Label);
        Assert.IsFalse(rows[0].Recent);
        Assert.AreEqual("invoice", rows[1].Query);
        Assert.IsTrue(rows[1].Recent);
    }

    [TestMethod]
    public void No_preset_where_wildcards_do_not_work_but_recent_searches_stay()
    {
        var rows = SearchSuggestions.For(new[] { "invoice" }, false);
        Assert.AreEqual(1, rows.Count);
        Assert.IsTrue(rows[0].Recent);
    }

    [TestMethod]
    public void The_preset_is_several_wildcards_that_the_search_understands()
    {
        var q = new SearchQuery("", Media.Query);
        Assert.IsTrue(q.Alternatives.Length > 10);
        Assert.IsTrue(q.Alternatives.All(a => a.StartsWith("*.")));
        Assert.IsTrue(q.CanRun);
    }

    [TestMethod]
    public void The_preset_finds_pictures_and_videos_and_nothing_else()
    {
        var dir = Path.Combine(Path.GetTempPath(), "Twin.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        try
        {
            foreach (var n in new[] { "a.JPG", "b.mp4", "sub\\c.png", "d.txt", "e.docx", "jpg" }) File.WriteAllText(Path.Combine(dir, n), "");
            var s = Search.Start(new SearchQuery(dir, Media.Query), true); var l = new List<Entry>();
            var end = DateTime.UtcNow.AddSeconds(20);
            while (s.Running) { Assert.IsTrue(DateTime.UtcNow < end); s.Take(l); Thread.Sleep(2); }
            Assert.AreEqual("a.JPG|b.mp4|c.png", string.Join("|", l.Select(e => e.Name).OrderBy(x => x)));
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod]
    public void Only_the_last_three_stay_newest_first()
    {
        var l = new List<string>();
        foreach (var t in new[] { "a", "b", "c", "d" }) SearchSuggestions.Record(l, t);
        CollectionAssert.AreEqual(new[] { "d", "c", "b" }, l);
    }

    [TestMethod]
    public void A_repeated_search_moves_up_instead_of_twice_in_the_list()
    {
        var l = new List<string>();
        foreach (var t in new[] { "a", "b", "c", "A " }) SearchSuggestions.Record(l, t);
        CollectionAssert.AreEqual(new[] { "A", "c", "b" }, l);
    }

    [TestMethod]
    public void Empty_text_and_the_preset_are_not_remembered()
    {
        var l = new List<string>();
        SearchSuggestions.Record(l, "  "); SearchSuggestions.Record(l, Media.Query);
        Assert.AreEqual(0, l.Count);
    }

    [TestMethod]
    public void Forgetting_removes_only_that_search()
    {
        var l = new List<string> { "a", "b", "c" };
        SearchSuggestions.Forget(l, "B");
        CollectionAssert.AreEqual(new[] { "a", "c" }, l);
    }
}
