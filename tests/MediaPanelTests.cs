using System.Reflection;

namespace Twin.Tests;

// Media in two panels: tiles on the right, the folders beside them on the left.
[TestClass]
[DoNotParallelize]
public class MediaPanelTests
{
    private const BindingFlags Inside = BindingFlags.NonPublic | BindingFlags.Instance;
    private static string Names(PaneView p) => string.Join(" ", p.Items.Select(x => x.Name));
    private static void Press(PaneView p, Keys key) { typeof(PaneView).GetMethod("HandleKey", Inside)!.Invoke(p, [key]); UiThread.Settle(); }

    // l is at `own` (one text), r shows the tiles of `dir`: a.png, b.png, c.txt and the folders sub (d.png) and empty.
    private static void With(Action<PaneView, PaneView, string, string> test) => UiThread.Run(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "mp" + Guid.NewGuid().ToString("N"));
        string dir = Path.Combine(root, "pics"), own = Path.Combine(root, "own");
        try
        {
            typeof(Thumbnails).GetField("_ui", Inside)!.SetValue(Thumbnails.Shared, SynchronizationContext.Current);
            foreach (var d in new[] { Path.Combine(dir, "sub"), Path.Combine(dir, "empty"), own }) Directory.CreateDirectory(d);
            foreach (var f in new[] { "a.png", "b.png", @"sub\d.png" }) { using var picture = new Bitmap(40, 30); picture.Save(Path.Combine(dir, f)); }
            File.WriteAllText(Path.Combine(dir, "c.txt"), "c"); File.WriteAllText(Path.Combine(own, "x.txt"), "x");
            using var w = new Unseen { Width = 1200, Height = 500 };
            var l = new PaneView { Bounds = new(0, 0, 250, 450) }; var r = new PaneView { Bounds = new(255, 0, 900, 450) };
            l.Across = () => r; r.Across = () => l;
            w.Controls.Add(l); w.Controls.Add(r); w.Show();
            l.Navigate(own, "x.txt"); r.Navigate(dir, "b.png");
            UiThread.Until(() => l.Current?.Name == "x.txt" && r.Current?.Name == "b.png", "listed");
            r.ToggleTiles(); UiThread.Until(() => r.Tiles, "tiles");
            Assert.IsFalse(r.InMedia, "the button only turns its own panel into tiles");
            test(l, r, dir, own);
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    });

    private static void Begin(PaneView l, PaneView r, string dir) { r.ToggleLarge(); UiThread.Until(() => l.Path == dir, "the folders of the tiles"); UiThread.Settle(); }

    [TestMethod] public void Folders_beside_tiles_go_places_together_and_the_list_has_its_own_place_back() => With((l, r, dir, own) =>
    {
        Begin(l, r, dir);
        Assert.AreEqual(".. empty sub", Names(l)); Assert.AreEqual("a.png b.png", Names(r));
        Assert.AreEqual(own, l.Saved.Path); Assert.AreEqual(own, l.Target.Path); Assert.AreEqual(own, r.Target.Path);
        l.Open(l.Items[2]); UiThread.Until(() => l.Path == Path.Combine(dir, "sub") && r.Path == l.Path, "both in it");
        Assert.AreEqual("d.png", Names(r)); Assert.IsTrue(r.Tiles); Assert.AreEqual("..", Names(l));
        l.GoBack(); UiThread.Until(() => l.Path == dir && r.Path == dir, "back, both"); Assert.IsTrue(r.Tiles);
        l.Navigate(Path.Combine(dir, "empty")); UiThread.Until(() => l.Path.EndsWith("empty"), "a folder without pictures"); Assert.IsTrue(r.InMedia);
        Press(r, Keys.Back); UiThread.Until(() => l.Path == dir, "up from the tiles"); Assert.AreEqual("empty", l.Current!.Name);
        r.SetSort("name", true); Assert.AreEqual("b.png a.png", Names(r)); Assert.AreEqual(".. sub empty", Names(l));
        Press(l, Keys.Escape);
        Assert.IsFalse(r.InMedia); Assert.IsTrue(r.Tiles, "the tiles stay"); Assert.AreEqual(dir, r.Path);
        UiThread.Until(() => l.Path == own && l.Current?.Name == "x.txt", "its own place"); Assert.IsFalse(l.SortDesc);
    });

    [TestMethod] public void A_tile_is_viewed_over_the_tiles_with_the_files_in_the_list_and_marks_go_both_ways() => With((l, r, dir, own) =>
    {
        Begin(l, r, dir);
        Assert.IsTrue(r.ToggleFull()); UiThread.Settle();
        Assert.IsTrue(r.ShowsOther); Assert.AreEqual(".. empty sub a.png b.png", Names(l)); Assert.AreEqual("b.png", l.Current!.Name);
        Press(l, Keys.Up); Assert.AreEqual("a.png", l.Current!.Name); l.Current.Sel = true;
        Press(l, Keys.Escape);
        Assert.IsFalse(r.ShowsOther); Assert.IsTrue(r.InMedia); Assert.AreEqual(".. empty sub", Names(l));
        Assert.AreEqual("a.png", r.Current!.Name); Assert.IsTrue(r.Current.Sel);
        // into a folder from the view: its tiles
        r.ToggleFull(); UiThread.Settle(); l.Open(l.Items[2]); UiThread.Until(() => l.Path.EndsWith("sub"), "in it");
        Assert.IsFalse(r.ShowsOther); Assert.AreEqual("d.png", Names(r));
        // the button of the list ends all of it, also from a view
        r.ToggleFull(); UiThread.Settle(); Assert.IsTrue(r.ShowsOther);
        r.ToggleLarge(); UiThread.Settle();
        Assert.IsFalse(r.ShowsOther); Assert.IsFalse(r.InMedia); Assert.IsTrue(r.Tiles); UiThread.Until(() => l.Path == own, "its own place");
    });

    [TestMethod] public void A_list_dragged_narrow_begins_it_and_a_wide_one_ends_it() => With((l, r, dir, own) =>
    {
        r.Resized(byCommand: false); Assert.IsTrue(r.InMedia);
        l.Width = 600; r.Resized(byCommand: false); Assert.IsFalse(r.InMedia);
        l.Width = 250; r.Resized(byCommand: false); Assert.IsTrue(r.InMedia);
        r.EndMedia(); r.Resized(byCommand: false); Assert.IsFalse(r.InMedia, "ended there: it stays so");
        UiThread.Until(() => l.Path == own, "its own place");
    });

    [TestMethod] public void The_header_of_the_tiles_has_only_the_close_button() => With((l, r, dir, own) =>
    {
        Begin(l, r, dir); r.Refresh();
        r.DebugClick(60, 20); Assert.IsFalse(r.Editing, "no address bar");
        var close = (Rectangle)typeof(PaneView).GetField("_rClose", Inside)!.GetValue(r)!;
        r.DebugClick(close.X + 5, close.Y + 5); UiThread.Settle();
        Assert.IsFalse(r.InMedia); Assert.IsTrue(r.Tiles);
        UiThread.Until(() => l.Path == own, "its own place");
    });
}
