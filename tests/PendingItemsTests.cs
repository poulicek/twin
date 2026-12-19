using Microsoft.VisualStudio.TestTools.UnitTesting;
using Twin;

namespace Twin.Tests;

[TestClass]
public sealed class PendingItemsTests
{
    private long _t = 1000;
    private PendingItems New() => new(() => _t);
    private static List<Entry> Listing(params string[] names) => names.Select(n => { var e = new Entry(); e.Rename(n); return e; }).ToList();
    private static string Names(List<Entry> l) => string.Join(",", l.Select(e => e.Name));
    private const string Dir = @"onedrive:\docs";

    [TestMethod]
    public void ARunningRequestIsShownAndNeedsNoAsking()
    {
        var p = New(); p.Add(Dir, "new", true);
        var l = Listing("a"); Assert.IsNull(p.Merge(Dir, l)); Assert.AreEqual("a,new", Names(l));
        _t += 10 * 60_000; l = Listing("a"); p.Merge(Dir, l); Assert.AreEqual("a,new", Names(l));       // never cut off while the request runs
    }

    [TestMethod]
    public void AFinishedRequestIsShownForNinetySecondsAndAsksAgain()
    {
        var p = New(); var it = p.Add(Dir, "new", false); p.Finished(it);
        var l = Listing("a"); Assert.AreEqual(2500, p.Merge(Dir, l)); Assert.AreEqual("a,new", Names(l));
        _t += 89_999; l = Listing("a"); Assert.AreEqual(2500, p.Merge(Dir, l)); Assert.AreEqual("a,new", Names(l));
        _t += 1; l = Listing("a"); Assert.AreEqual(2500, p.Merge(Dir, l)); Assert.AreEqual("a,new", Names(l));       // at 90 s still there
        _t += 1; l = Listing("a"); Assert.IsNull(p.Merge(Dir, l)); Assert.AreEqual("a", Names(l)); Assert.AreEqual(0, p.Count);
    }

    [TestMethod]
    public void AnItemTheServerListsStopsBeingPendingAnyCase()
    {
        var p = New(); var it = p.Add(Dir, "New.TXT", false); p.Finished(it);
        var l = Listing("a", "new.txt"); Assert.IsNull(p.Merge(Dir, l)); Assert.AreEqual("a,new.txt", Names(l)); Assert.AreEqual(0, p.Count);
        l = Listing("a"); p.Merge(Dir, l); Assert.AreEqual("a", Names(l));
    }

    [TestMethod]
    public void AGoneNoticeRemovesIt()
    {
        var p = New(); p.Add(Dir, "x", true); p.Add(Dir, "y", true);
        p.Gone(new[] { @"onedrive:\docs\x" });
        var l = Listing(); p.Merge(Dir, l); Assert.AreEqual("y", Names(l));
    }

    [TestMethod]
    public void AFailedRequestIsRemoved()
    {
        var p = New(); var it = p.Add(Dir, "x", true); p.Remove(it);
        var l = Listing(); p.Merge(Dir, l); Assert.AreEqual("", Names(l));
    }

    [TestMethod]
    public void AnotherFoldersItemsAreNotShownAndNotForgotten()
    {
        var p = New(); p.Add(Dir, "x", true); var other = Listing("x", "z");
        Assert.IsNull(p.Merge(@"onedrive:\other", other)); Assert.AreEqual("x,z", Names(other)); Assert.AreEqual(1, p.Count);
        var l = Listing(); p.Merge(Dir + @"\", l); Assert.AreEqual("x", Names(l));       // a trailing backslash is the same folder
    }

    [TestMethod]
    public void ItemsKeepTheirOrderAfterTheListingAndAreFlaggedAsFoldersOrFiles()
    {
        var p = New(); p.Add(Dir, "b", true); p.Add(Dir, "a.txt", false);
        var l = Listing("z"); p.Merge(Dir, l); Assert.AreEqual("z,b,a.txt", Names(l));
        Assert.IsTrue(l[1].IsDir); Assert.AreEqual(-1, l[1].Size); Assert.IsFalse(l[2].IsDir); Assert.AreEqual("txt", l[2].Ext);
    }

    [TestMethod]
    public void TwoPendingItemsOfOneNameBothGoWhenTheServerListsIt()
    {
        var p = New(); p.Add(Dir, "x", true); p.Add(Dir, "X", true);
        var l = Listing("x"); p.Merge(Dir, l); Assert.AreEqual("x", Names(l)); Assert.AreEqual(0, p.Count);
    }
}
