using System.Drawing.Imaging;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace Twin.Tests;

// What tests with a real window need. Each runs on a thread of its own in a single-threaded apartment (as WinForms needs; MSTest ignores [STAThread]) with
// a time limit, so a window that never answers fails its test instead of stopping the whole run. A class of them is [DoNotParallelize]: two windows on
// two threads would draw the same cached icon, which GDI+ refuses.
internal static class UiThread
{
    public static void Run(Action test)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            // as under Application.Run: what is awaited goes on on this thread, also after DoEvents (which takes the context it installed away again)
            WindowsFormsSynchronizationContext.AutoInstall = false;
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            try { test(); } catch (Exception ex) { error = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(60))) Assert.Fail("The window did not answer within 60 s");
        if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
    }

    // The messages go on while something is waited for.
    public static void Wait(Task task, int seconds = 10)
    {
        var until = Environment.TickCount64 + seconds * 1000;
        while (!task.IsCompleted && Environment.TickCount64 < until) { Application.DoEvents(); Thread.Sleep(5); }
        Assert.IsTrue(task.IsCompleted, "timed out");
        task.GetAwaiter().GetResult();
    }

    // For what comes from the background or by a timer: no longer than it takes.
    public static void Until(Func<bool> done, string what)
    {
        for (var until = Environment.TickCount64 + 10_000; !done() && Environment.TickCount64 < until;) { Application.DoEvents(); Thread.Sleep(5); }
        Assert.IsTrue(done(), what);
    }

    // Everything this thread has been given to do is done: messages, what was posted, painting. Not what comes later from a timer or another thread (Until).
    public static void Settle()
    {
        for (int quiet = 0, rounds = 0; quiet < 2 && rounds < 1000; rounds++)
        {
            Application.DoEvents();
            quiet = GetQueueStatus(0x04FF /* QS_ALLINPUT */) >> 16 == 0 ? quiet + 1 : 0;
        }
    }

    // The left button at a point of a control.
    public static void Click(Control c, Point p)
    {
        nint at = p.Y << 16 | p.X & 0xFFFF;
        SendMessageW(c.Handle, 0x201, 1, at); SendMessageW(c.Handle, 0x202, 0, at);
        Settle();
    }

    // The colours of a picture, row by row (GetPixel is slow where many are compared).
    public static int[] Pixels(Bitmap picture)
    {
        var data = picture.LockBits(new(Point.Empty, picture.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var pixels = new int[picture.Width * picture.Height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            return pixels;
        }
        finally { picture.UnlockBits(data); }
    }

    [DllImport("user32.dll")] public static extern nint SendMessageW(nint h, int message, nint w, nint l);
    [DllImport("user32.dll")] private static extern uint GetQueueStatus(uint flags);
}

// A window nobody sees and that never comes to the front.
internal sealed class Unseen : Form
{
    public Unseen() { ShowInTaskbar = false; FormBorderStyle = FormBorderStyle.None; Opacity = 0; }
    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x20 /* WS_EX_NOACTIVATE | WS_EX_TRANSPARENT */; return p; } }
}
