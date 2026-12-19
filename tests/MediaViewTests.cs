namespace Twin.Tests;

// The list while the tiles view is on, and the way back.
[TestClass]
public class MediaViewTests
{
    private static Entry E(string name, bool dir = false, bool sel = false) { var e = new Entry { IsDir = dir, Sel = sel }; e.Rename(name); return e; }
    private static string Names(IEnumerable<Entry> l) => string.Join(",", l.Select(e => e.Name + (e.Sel ? "*" : "")));

    [TestMethod] public void Entering_keeps_the_pictures_and_videos_and_drops_the_marks_of_the_rest()
    {
        var all = new List<Entry> { E("docs", dir: true, sel: true), E("a.jpg", sel: true), E("b.txt", sel: true), E("c.mp4") };
        var kept = all.ToList();
        MediaView.Enter(all);
        Assert.AreEqual("a.jpg*,c.mp4", Names(all));
        Assert.IsFalse(kept[0].Sel); Assert.IsFalse(kept[2].Sel);      // (a marked item that is not shown would be worked on unseen)
    }

    [TestMethod] public void Leaving_brings_back_the_listing_with_the_pictures_as_they_are_now()
    {
        var a = E("a.jpg"); var b = E("b.txt"); var c = E("c.mp4"); var d = E("docs", dir: true);
        var kept = new List<Entry> { d, a, b, c };
        var a2 = E("a.jpg", sel: true); var n = E("new.png");      // a refreshed and marked in the tiles, c deleted meanwhile, a new picture came
        Assert.AreEqual("docs,a.jpg*,b.txt,new.png", Names(MediaView.Leave(kept, new[] { a2, n })));
    }
}
