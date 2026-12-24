using System.Runtime.InteropServices;

namespace Twin;

// MainForm: the keys of the window. Which key is which command or jump is Commands' rule; here the keyboard layout is asked what a key types.
internal sealed partial class MainForm
{
    // ---- keys ---------------------------------------------------------------------------------------------------
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyEx(uint code, uint mapType, IntPtr hkl);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, [Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder buf, int len, uint flags, IntPtr hkl);

    // The character a key types (no modifiers) on the current layout; two lookups because dead keys / odd layouts fool one of them.
    private static char KeyChar(Keys k)
    {
        uint vk = (uint)(k & Keys.KeyCode);
        var hkl = GetKeyboardLayout(0);
        char c = (char)(MapVirtualKeyEx(vk, 2, hkl) & 0x7FFF);
        if (c != 0 && !char.IsControl(c)) return c;
        var sb = new System.Text.StringBuilder(4);
        uint scan = MapVirtualKeyEx(vk, 0, hkl);
        return ToUnicodeEx(vk, scan, new byte[256], sb, sb.Capacity, 4, hkl) == 1 ? sb[0] : '\0';
    }

    // Does this key with Shift (Czech, French: digits) or with AltGr (German: brackets) type something?
    private static bool Types(Keys k, bool altGr)
    {
        var hkl = GetKeyboardLayout(0); var state = new byte[256]; foreach (var m in altGr ? new[] { Keys.ControlKey, Keys.Menu } : new[] { Keys.ShiftKey }) state[(int)m] = 0x80;
        var sb = new System.Text.StringBuilder(4);
        int n = ToUnicodeEx((uint)k, MapVirtualKeyEx((uint)k, 0, hkl), state, sb, sb.Capacity, 4, hkl);
        return altGr ? n < 0 || n == 1 && !char.IsControl(sb[0]) : n == 1 && char.IsDigit(sb[0]);      // (< 0: an accent that waits for its letter)
    }

    private static bool Is(Keys k, char c) => KeyChar(k) == c ||
        (c == ';' && (k == Keys.Oem1 || k == Keys.Oem3)) ||          // ';' sits on a different key on Czech / US layouts
        (c == '.' && k == Keys.OemPeriod);

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (Typing) return base.ProcessCmdKey(ref msg, keyData);
        if (Run(keyData)) return true;
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private bool Run(Keys keyData)
    {
        var k = keyData & Keys.KeyCode;
        if (k == Keys.Escape && (keyData & (Keys.Control | Keys.Alt | Keys.Shift)) == 0 && OnlineServices.All.Any(s => s.CancelSignIn())) return true;      // waiting for the sign-in page: give up
        bool ctrl = (keyData & Keys.Control) != 0, shift = (keyData & Keys.Shift) != 0, alt = (keyData & Keys.Alt) != 0;
        // while the Ctrl card is up: Ctrl+arrows move its highlight, Ctrl+Enter runs the highlighted action
        if (_hint.Visible && ctrl && !shift && !alt)
        {
            if (k is Keys.Up or Keys.Down or Keys.Left or Keys.Right) { _hint.Pick(k); return true; }
            if (k == Keys.Enter && _hint.RunSelected()) return true;
        }
        if (ctrl && k != Keys.ControlKey) { _hintBlocked = true; _hint.Visible = false; }     // a real shortcut: the hint card has done its job

        if (k >= Keys.D0 && k <= Keys.D9)
            if (shift && !ctrl && !alt && Types(k, false) || ctrl && alt && !shift && GetAsyncKeyState((int)Keys.RMenu) < 0 && Types(k, true)) return false;      // it is typed text
        // digits and punctuation (by the character they type): hot paths, favourites, the other panel's folder, home, terminal (Commands.JumpOf)
        var (jump, n) = Commands.JumpOf(keyData, c => Is(k, c), _active.QuickActive);
        if (jump != Jump.None && !(_maxPane && Commands.NeedsOther(jump)))      // (with one panel those that involve the other panel do nothing)
            switch (jump)
            {
                case Jump.HotSet: if (_active.Path.Length > 0) { _saved.SetHot(n, _active.Path); _active.ShowMessage($"Hot path {n} = {_active.Path}"); } break;
                case Jump.Favorite: GoFavorite(n); break;
                case Jump.HotOther: if (_saved.Hot(n) is { } po) Other.Navigate(po); break;
                case Jump.HotGo: if (_saved.Hot(n) is { } p) _active.Navigate(p); break;
                case Jump.OtherFolder: if (Other.Path != _active.Path) _active.Navigate(Other.Path); break;
                case Jump.Home: _active.Navigate(_saved.Home); break;
                case Jump.Terminal: Do(Cmd.Terminal); break;
            }
        if (jump != Jump.None) return true;

        if (Commands.Find(keyData) is not { } c) return false;
        Do(c);
        return true;
    }
}
