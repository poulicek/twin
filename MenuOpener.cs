namespace Twin;

// What opened a popup menu (a button) looks active until the menu is gone, wherever the mouse is; it is not any more when the picked entry runs, which may
// open a dialog. Whoever opens a menu from a button does it inside `Lit`; NativeMenu says when it is gone. Tests: tests/MenuOpenerTests.cs.
internal static class MenuOpener
{
    [ThreadStatic] private static Action? _gone;

    public static void Lit(Action<bool> look, Action open)
    {
        bool on = true;
        void Gone() { if (on) { on = false; look(false); } }
        var was = _gone; _gone = Gone;
        look(true);
        try { open(); }
        finally { _gone = was; Gone(); }      // (there may have been no menu to open)
    }

    public static void MenuGone() { var gone = _gone; _gone = null; gone?.Invoke(); }
}
