using System.Runtime.InteropServices;

namespace Twin;

// Plain Win32 popup menu (CreatePopupMenu / TrackPopupMenuEx), dark/light through Theme (uxtheme app mode).
// Copied from the sibling tray apps; built fresh for every use so it has the DPI of the monitor it opens on.
internal sealed class NativeMenu : IDisposable
{
    private readonly IntPtr _menu = CreatePopupMenu();
    private readonly Dictionary<int, Action> _actions;
    private readonly NativeMenu? _parent;
    private int _nextId = 1;

    public NativeMenu() { _actions = new Dictionary<int, Action>(); }
    private NativeMenu(NativeMenu parent) { _parent = parent; _actions = parent._actions; }

    private int AllocId() => _parent?.AllocId() ?? _nextId++;

    private readonly List<IntPtr> _bitmaps = new();

    private bool _line, _any;
    // A line before the next entry: never at the top or the bottom, never two (entries can be left out).
    public void AddSeparator() => _line = _any;
    private void Line() { if (_line) AppendMenuW(_menu, MF_SEPARATOR, IntPtr.Zero, null); _line = false; _any = true; }

    // A small Segoe Fluent glyph as the icon of an entry.
    public static Bitmap Glyph(string glyph, int dpi)
    {
        int s = (int)Math.Round(16 * dpi / 96.0);
        var bm = new Bitmap(s, s, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bm);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var f = Ui.IconFont(s * 0.85f); using var b = new SolidBrush(Theme.P.Text);
        using var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(glyph, f, b, new RectangleF(0, 0, s, s), sf);
        return bm;
    }

    public void Add(string text, Action action, bool enabled = true, bool isChecked = false, Bitmap? icon = null)
    {
        var id = AllocId();
        _actions[id] = action;
        Line();
        AppendMenuW(_menu, MF_STRING | (enabled ? 0 : MF_GRAYED) | (isChecked ? MF_CHECKED : 0), (IntPtr)id, text.Replace("&", "&&"));
        if (icon != null)
        {
            using var pb = new Bitmap(icon.Width, icon.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(pb)) { g.Clear(Color.Transparent); g.DrawImage(icon, 0, 0, icon.Width, icon.Height); }
            var hbm = pb.GetHbitmap(Color.FromArgb(0, 0, 0, 0));
            (_parent ?? this)._bitmaps.Add(hbm);
            var mii = new MENUITEMINFO { cbSize = (uint)Marshal.SizeOf<MENUITEMINFO>(), fMask = 0x80 /*MIIM_BITMAP*/, hbmpItem = hbm };
            SetMenuItemInfoW(_menu, (uint)id, false, ref mii);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MENUITEMINFO
    {
        public uint cbSize, fMask, fType, fState, wID;
        public IntPtr hSubMenu, hbmpChecked, hbmpUnchecked, dwItemData, dwTypeData;
        public uint cch;
        public IntPtr hbmpItem;
    }
    [DllImport("user32.dll")] private static extern bool SetMenuItemInfoW(IntPtr hMenu, uint item, bool byPosition, ref MENUITEMINFO mii);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);

    public NativeMenu AddSubmenu(string text)
    {
        var child = new NativeMenu(this);
        Line();
        AppendMenuW(_menu, MF_STRING | MF_POPUP, child._menu, text.Replace("&", "&&"));
        return child;
    }

    public Func<bool>? StillValid;      // asked after the choice: the window goes on while the menu is open

    // byKeys: opened by the keyboard, the first entry is picked at once, lit as under the mouse (a key sent for it would draw Windows' outline instead).
    public void Show(IntPtr owner, Point screen, bool byKeys = false)
    {
        SetForegroundWindow(owner);
        if (byKeys) SynchronizationContext.Current?.Post(_ => MenuKeys.PickFirst(), null);      // (run by the menu's own loop, when its window is there)
        var id = MenuKeys.Track(() => TrackPopupMenuEx(_menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_LEFTALIGN | TPM_TOPALIGN, screen.X, screen.Y, owner, IntPtr.Zero));
        PostMessage(owner, 0, IntPtr.Zero, IntPtr.Zero);
        MenuOpener.MenuGone();
        if (id > 0 && _actions.TryGetValue(id, out var action) && StillValid?.Invoke() != false) action();
    }

    public void Dispose()
    {
        if (_parent is not null) return;
        DestroyMenu(_menu);
        foreach (var b in _bitmaps) DeleteObject(b);
    }

    private const uint MF_STRING = 0x0000, MF_GRAYED = 0x0001, MF_CHECKED = 0x0008, MF_POPUP = 0x0010, MF_SEPARATOR = 0x0800;
    private const uint TPM_LEFTALIGN = 0x0000, TPM_TOPALIGN = 0x0000, TPM_RIGHTBUTTON = 0x0002, TPM_RETURNCMD = 0x0100;

    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr hMenu);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenuW(IntPtr hMenu, uint flags, IntPtr idOrSubmenu, string? text);
    [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(IntPtr hMenu, uint flags, int x, int y, IntPtr hWnd, IntPtr tpmParams);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
