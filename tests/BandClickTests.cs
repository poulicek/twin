using System.Reflection;

namespace Twin.Tests;

// These tests make a real window: they run on a thread of their own in a single-threaded apartment (as WinForms needs; MSTest ignores [STAThread]),
// with a time limit, so a window that never answers fails the test instead of stopping the whole run. Not beside each other: two windows on two threads would draw
// the same cached icon, which GDI+ refuses, and the error box WinForms then shows waits for somebody to close it (Twin itself has one such thread).
[TestClass, DoNotParallelize]
public class BandClickTests
{
    private static void OnUiThread(Action test)
    {
        Exception? error = null;
        var t = new Thread(() => { try { test(); } catch (Exception ex) { error = ex; } }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA); t.Start();
        if (!t.Join(TimeSpan.FromSeconds(60))) Assert.Fail("The window did not answer within 60 s");
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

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

    [TestMethod] public void A_click_on_the_empty_part_of_the_list_keeps_the_marks() => OnUiThread(() =>
    {
        var (f, p) = Pane(); using var _ = f;
        p.DebugClick(200, p.Height - 80);      // below the rows: it only activates the panel
        Assert.AreEqual(2, p.Targets().Count);
    });

    [TestMethod] public void Dragging_from_the_empty_part_starts_a_new_band_and_drops_the_old_marks() => OnUiThread(() =>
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
