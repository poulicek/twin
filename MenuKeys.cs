using System.Runtime.InteropServices;

namespace Twin;

// One look of the picked row of a popup menu: Windows draws an outline once a menu has been given a key of its own, and keeps it for the mouse, too. So the
// keys that move in a menu do not reach it: the row is picked as the mouse picks it. Enter, Esc, Left and letters stay the menu's.
internal static class MenuKeys
{
    // Runs a menu's own loop (TrackPopupMenuEx) with its arrows taken.
    public static T Track<T>(Func<T> track)
    {
        HookProc proc = Filter;
        var hook = SetWindowsHookExW(-1 /* WH_MSGFILTER */, proc, IntPtr.Zero, GetCurrentThreadId());
        try { return track(); }
        finally { UnhookWindowsHookEx(hook); GC.KeepAlive(proc); }
    }

    // The first row of the menu that is open, lit (for one opened by the keyboard).
    public static void PickFirst() { if (Top() is var (window, menu) && Step(menu, -1, 1) is var i and >= 0) Pick(window, i); }

    private static IntPtr Filter(int code, IntPtr w, IntPtr l)
    {
        if (code == 2 /* MSGF_MENU */ && Marshal.PtrToStructure<Msg>(l) is { Message: 0x100 /* WM_KEYDOWN */ } m && Take((Keys)m.WParam)) return 1;
        return CallNextHookEx(IntPtr.Zero, code, w, l);
    }

    private static bool Take(Keys key)
    {
        if (key is not (Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.Right) || Top() is not var (window, menu)) return false;
        int count = GetMenuItemCount(menu), lit = -1;
        for (int i = 0; i < count; i++) if ((GetMenuState(menu, i, 0x400 /* MF_BYPOSITION */) & 0x80 /* MF_HILITE */) != 0) lit = i;
        if (key == Keys.Right)
        {
            if (lit < 0 || GetSubMenu(menu, lit) == IntPtr.Zero) return false;
            SendMessageW(window, 0x1E3 /* MN_OPENHIERARCHY */, 0, 0);
            PickFirst();
            return true;
        }
        int next = key switch { Keys.Home => Step(menu, -1, 1), Keys.End => Step(menu, count, -1), Keys.Down => Step(menu, lit, 1), _ => Step(menu, lit < 0 ? count : lit, -1) };
        if (next >= 0) Pick(window, next);
        return true;
    }

    // The next row from `from` that is no divider, round the end; -1: none.
    private static int Step(IntPtr menu, int from, int by)
    {
        int count = GetMenuItemCount(menu);
        for (int k = 1; k <= count; k++)
        {
            int i = ((from + by * k) % count + count) % count;
            if ((GetMenuState(menu, i, 0x400) & 0x800 /* MF_SEPARATOR */) == 0) return i;
        }
        return -1;
    }

    private static void Pick(IntPtr window, int row) => SendMessageW(window, 0x1E5 /* MN_SELECTITEM */, row, 0);

    // The menu on top: a submenu lies over its menu.
    private static (IntPtr Window, IntPtr Menu)? Top()
    {
        (IntPtr, IntPtr)? found = null;
        var name = new System.Text.StringBuilder(8);
        EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
        {
            if (!IsWindowVisible(window) || GetClassNameW(window, name, name.Capacity) == 0 || name.ToString() != "#32768") return true;
            found = (window, SendMessageW(window, 0x1E1 /* MN_GETHMENU */, 0, 0));
            return false;
        }, 0);
        return found;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Msg { public IntPtr Window; public int Message; public IntPtr WParam, LParam; public int Time, X, Y; }
    private delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    private delegate bool EnumWindow(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookExW(int hook, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint thread, EnumWindow each, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr window, System.Text.StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern int GetMenuItemCount(IntPtr menu);
    [DllImport("user32.dll")] private static extern uint GetMenuState(IntPtr menu, int item, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetSubMenu(IntPtr menu, int position);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
