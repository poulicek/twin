using System.Runtime.InteropServices;
using System.Text;

namespace Twin;

// System dialogs of this process (file operation progress / "replace or skip" prompts, Properties…) open where the shell puts them.
// The shell creates its window hidden, picks its own position right before showing it and resizes it just after, so moving it once it
// is visible makes it jump. Instead: a WinEvent hook (out of context, runs on the UI thread) cloaks each new dialog window as soon as it
// is created; once it is visible and has stopped moving for a moment it is centred over the main window and uncloaked, so it appears
// only once, in the right place.
internal static class DialogCenter
{
    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr h, int i);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }

    private const uint EvCreate = 0x8000, EvDestroy = 0x8001, EvShow = 0x8002, EvLocation = 0x800B;
    private static readonly WinEventProc Proc = OnEvent;      // kept alive for the native hook
    private static readonly List<IntPtr> Hooks = new();
    private static readonly Dictionary<IntPtr, long> Pending = new();      // cloaked dialogs -> when they were cloaked (ms)
    private static readonly System.Windows.Forms.Timer Settle = new() { Interval = 40 };
    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    private static Form? _main;

    public static void Install(Form main)
    {
        if (_main != null) return;
        _main = main;
        Settle.Tick += (_, _) => Finish();
        uint pid = (uint)Environment.ProcessId;
        Hooks.Add(SetWinEventHook(EvCreate, EvShow, IntPtr.Zero, Proc, pid, 0, 0));
        Hooks.Add(SetWinEventHook(EvLocation, EvLocation, IntPtr.Zero, Proc, pid, 0, 0));
    }

    private static void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            if (hwnd == IntPtr.Zero || idObject != 0 || idChild != 0) return;
            if (ev == EvDestroy) { Pending.Remove(hwnd); return; }
            if (ev == EvCreate)
            {
                if (_main is not { IsHandleCreated: true } m || hwnd == m.Handle || IsIconic(m.Handle) || Control.FromHandle(hwnd) != null) return;
                if ((GetWindowLongW(hwnd, -16) & 0x40000000) != 0) return;            // child windows
                var cls = new StringBuilder(64); GetClassNameW(hwnd, cls, 64);
                if (cls.ToString() is not ("#32770" or "OperationStatusWindow")) return;
                if (IsWindowVisible(hwnd)) return;                                    // too late: already on screen, leave it where it is
                Cloak(hwnd, true);
                Pending[hwnd] = Clock.ElapsedMilliseconds;
                return;
            }
            if (Pending.ContainsKey(hwnd)) { Settle.Stop(); Settle.Start(); }      // shown / moved / resized: wait until it settles
        }
        catch { }
    }

    // Centre and uncloak every pending dialog that is on screen and has stopped moving.
    private static void Finish()
    {
        Settle.Stop();
        foreach (var hwnd in Pending.Keys.ToList())
        {
            if (!IsWindow(hwnd)) { Pending.Remove(hwnd); continue; }
            if (!IsWindowVisible(hwnd)) continue;                       // still hidden: the shell has not placed it yet
            Center(hwnd);
            Cloak(hwnd, false);
            Pending.Remove(hwnd);
        }
    }

    private static void Cloak(IntPtr hwnd, bool on) { int v = on ? 1 : 0; DwmSetWindowAttribute(hwnd, 13 /*DWMWA_CLOAK*/, ref v, 4); }

    private static void Center(IntPtr hwnd)
    {
        if (_main is not { IsHandleCreated: true } m || IsIconic(m.Handle) || !GetWindowRect(hwnd, out var r)) return;
        var b = m.Bounds;
        int w = r.R - r.L, h = r.B - r.T;
        int x = b.X + (b.Width - w) / 2, y = b.Y + (b.Height - h) / 2;
        var wa = Screen.FromRectangle(b).WorkingArea;
        x = Math.Clamp(x, wa.Left, Math.Max(wa.Left, wa.Right - w)); y = Math.Clamp(y, wa.Top, Math.Max(wa.Top, wa.Bottom - h));
        if (x != r.L || y != r.T) SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010);      // NOSIZE | NOZORDER | NOACTIVATE
    }
}
