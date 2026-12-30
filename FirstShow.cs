using System.Runtime.InteropServices;

namespace Twin;

// The first show of a program's window without a white flash, keeping the standard Windows open animation. Windows 11 plays that only on a window's very first show (a later
// hide/show, uncloak or off-screen move does not animate), and DWM takes the frames for it from the window surface right after the window becomes visible - before WinForms gets to
// paint (WM_ACTIVATE handling alone takes ~10 ms, and the double-buffered controls ignore WM_ERASEBKGND), so the surface was often still white (always on a slow start).
// Therefore: the host has its content ready before it shows; on the first message that sees the window visible, the whole client area is filled with the theme colours in one GDI
// call (`ground`); then everything is painted inside the show (WM_WINDOWPOSCHANGED with SWP_SHOWWINDOW). With `seen` (what only a visible window can do) it is painted right
// after the ground, before the window is activated: for a host that has all in place by then.
// The window's WndProc asks Before and After around its own handling.
internal sealed class FirstShow(Form window, Action<Graphics> ground, Action? seen = null)
{
    private bool _filled, _painted;

    // True: the message is dealt with.
    public bool Before(ref Message m)
    {
        if (!_filled && window.IsHandleCreated && IsWindowVisible(window.Handle)) Fill();
        if (m.Msg != 0x14 /*WM_ERASEBKGND*/ || m.WParam == IntPtr.Zero) return false;
        // the ground for whatever is not painted yet (a double-buffered form would skip the erase)
        // (over what is painted already it would be seen as a blink)
        if (!_painted) using (var g = Graphics.FromHdc(m.WParam)) ground(g);
        m.Result = 1;
        return true;
    }

    public void After(ref Message m)
    {
        if (m.Msg != 0x47 /*WM_WINDOWPOSCHANGED*/ || (Marshal.ReadInt32(m.LParam, IntPtr.Size * 2 + 16) & 0x40 /*SWP_SHOWWINDOW*/) == 0) return;
        if (seen == null) Paint();
    }

    private void Paint()
    {
        // RDW_INVALIDATE | RDW_ERASE | RDW_FRAME | RDW_ALLCHILDREN | RDW_UPDATENOW | RDW_ERASENOW
        RedrawWindow(window.Handle, IntPtr.Zero, IntPtr.Zero, 0x1 | 0x4 | 0x400 | 0x80 | 0x100 | 0x200);
    }

    private void Fill()
    {
        _filled = true;
        var dc = GetDCEx(window.Handle, IntPtr.Zero, 0x2 /*DCX_CACHE, children not clipped*/);
        if (dc == IntPtr.Zero) return;
        try { using var g = Graphics.FromHdc(dc); ground(g); }
        finally { ReleaseDC(window.Handle, dc); GdiFlush(); }
        if (seen == null) return;
        seen();
        Paint();
        _painted = true;
    }

    [DllImport("user32.dll")] public static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr rgn, uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetDCEx(IntPtr h, IntPtr clip, uint flags);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
}
