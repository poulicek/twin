using System.Reflection;

namespace Twin.Tests;

[TestClass, DoNotParallelize]
public class BandClickTests
{
    private static (Form F, PaneView P) Pane()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bd" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        foreach (var n in new[] { "a.txt", "b.txt", "c.txt" }) File.WriteAllText(Path.Combine(dir, n), "x");
        var f = new Form { Width = 600, Height = 500 }; var p = new PaneView { Dock = DockStyle.Fill }; f.Controls.Add(p); f.Show();
        p.Navigate(dir);
        for (int i = 0; i < 100 && p.Items.Count(e => e.Name.EndsWith(".txt")) < 3; i++) { Application.DoEvents(); Thread.Sleep(50); }
        p.MarkFiles(e => e.Name != "c.txt");
        Assert.AreEqual(2, p.Targets().Count);
        return (f, p);
    }

    [TestMethod] public void A_click_on_the_empty_part_of_the_list_keeps_the_marks() => UiThread.Run(() =>
    {
        var (f, p) = Pane(); using var _ = f;
        p.DebugClick(200, p.Height - 80);      // below the rows: it only activates the panel
        Assert.AreEqual(2, p.Targets().Count);
    });

    [TestMethod] public void Dragging_from_the_empty_part_starts_a_new_band_and_drops_the_old_marks() => UiThread.Run(() =>
    {
        var (f, p) = Pane(); using var _ = f;
        void Call(string name, MouseEventArgs a) => typeof(PaneView).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(p, new object[] { a });
        int y = p.Height - 80;
        Call("OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, 200, y, 0));
        Call("OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, 200, y - 2, 0));
        Assert.AreEqual(2, p.Targets().Count, "a tiny move is still a click");
        Call("OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, 200, y - 12, 0));
        Assert.AreEqual(0, p.Items.Count(x => x.Sel));      // (the band covers only empty space: nothing is marked)
        Call("OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, 200, y - 12, 0));
    });
}
