namespace Twin.Tests;

[TestClass, DoNotParallelize]
public class WindowErrorsTests
{
    private sealed class Failing : Form
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x8000 /* WM_APP */) throw new InvalidOperationException("in the window");
            base.WndProc(ref m);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    private static void Reaches(Action<Form> raise)
    {
        Exception? caught = null;
        var t = new Thread(() =>
        {
            using var f = new Failing();
            _ = f.Handle;
            try { raise(f); Application.DoEvents(); } catch (Exception ex) { caught = ex; }
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA); t.Start();
        if (!t.Join(TimeSpan.FromSeconds(30))) Assert.Fail("The window did not answer within 30 s");
        Assert.AreEqual("in the window", caught?.Message);
    }

    [TestMethod] public void An_error_in_a_posted_message_reaches_the_test() => Reaches(f => PostMessage(f.Handle, 0x8000, 0, 0));
    [TestMethod] public void An_error_in_a_queued_call_reaches_the_test() => Reaches(f => f.BeginInvoke(() => throw new InvalidOperationException("in the window")));
}
