using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Twin;

internal sealed class Palette
{
    public Color Surround, Back, Text, Dim, HeaderText, Stroke, Field, Hover, CursorOn, CursorOff, SelText,
        Accent, AccentText, Link, Thumb, ThumbHot, Dialog, Danger, Green, Blue, Amber;
}

// Fonts: Segoe UI Variable Text / Segoe Fluent Icons on Windows 11, Segoe UI / Segoe MDL2 Assets elsewhere.
// Fonts that were ever assigned to a control are never disposed (a disposed font makes the control's handle creation throw).
internal static class Ui
{
    public static readonly string Text = Probe("Segoe UI Variable Text") ?? "Segoe UI";
    public static readonly string Icons = Probe("Segoe Fluent Icons") ?? "Segoe MDL2 Assets";

    // The first font makes Windows look through all of them: done ahead on another thread (start-up).
    public static void Warm() { try { Font(13f).Dispose(); } catch { } }

    private static string? Probe(string name)
    {
        try { using var f = new FontFamily(name); return name; } catch { return null; }
    }

    public static Font Font(float px, FontStyle style = FontStyle.Regular) => new(Text, px, style, GraphicsUnit.Pixel);
    public static Font IconFont(float px) => new(Icons, px, FontStyle.Regular, GraphicsUnit.Pixel);
}

// Drawing helpers shared by the custom controls.
internal static class Gfx
{
    public static GraphicsPath Round(RectangleF r, float rad)
    {
        var gp = new GraphicsPath();
        float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { gp.AddRectangle(r); return gp; }
        gp.AddArc(r.X, r.Y, d, d, 180, 90); gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        gp.CloseFigure(); return gp;
    }

    public static void FillRound(Graphics g, Color c, Rectangle r, int rad)
    {
        // PixelOffsetMode.Half: with GDI+'s default offset an anti-aliased shape loses half a pixel at its bottom and right edge,
        // which looked like a cropped button; Half makes the shape cover exactly the rectangle it was given
        var old = g.SmoothingMode; var oldPo = g.PixelOffsetMode;
        g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half;
        using var gp = Round(r, rad); using var b = new SolidBrush(c);
        g.FillPath(b, gp); g.SmoothingMode = old; g.PixelOffsetMode = oldPo;
    }

    public static void StrokeRound(Graphics g, Color c, Rectangle r, int rad, float width = 1f)
    {
        var old = g.SmoothingMode; var oldPo = g.PixelOffsetMode;
        g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half;
        using var gp = Round(new RectangleF(r.X + .5f, r.Y + .5f, r.Width - 1, r.Height - 1), rad); using var pen = new Pen(c, width);
        g.DrawPath(pen, gp); g.SmoothingMode = old; g.PixelOffsetMode = oldPo;
    }

    // The look of a tooltip, the list's and the editor's alike.
    public static void StyleTip(ToolTip tip, Func<Font> font, Func<float, int> px)
    {
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        tip.OwnerDraw = true;
        tip.Popup += (_, e) =>
        {
            var size = TextRenderer.MeasureText(tip.GetToolTip(e.AssociatedControl!), font(), Size.Empty, flags);
            e.ToolTipSize = new Size(size.Width + px(18), size.Height + px(12));
        };
        tip.Draw += (_, e) =>
        {
            var p = Theme.P;
            e.Graphics.Clear(Theme.Blend(p.Dialog, p.Text, 0.05));
            using (var pen = new Pen(Theme.Blend(p.Stroke, p.Text, 0.14))) e.Graphics.DrawRectangle(pen, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
            if (e.ToolTipText!.Contains('\n')) TextRenderer.DrawText(e.Graphics, e.ToolTipText, font(), Rectangle.Inflate(e.Bounds, -px(9), -px(6)), p.Text, flags);
            else TextRenderer.DrawText(e.Graphics, e.ToolTipText, font(), e.Bounds, p.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | flags);
        };
    }

    public static void Line(Graphics g, Color c, int x1, int y1, int x2, int y2)
    {
        var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.None;
        using var pen = new Pen(c); g.DrawLine(pen, x1, y1, x2, y2); g.SmoothingMode = old;
    }

    // The ground of a button that can be switched on, everywhere the same: on, else under the mouse, else none.
    public static void Toggle(Graphics g, Rectangle r, int radius, bool on, bool lit)
    {
        var p = Theme.P;
        if (on || lit) FillRound(g, on ? Theme.Blend(p.Field, p.Accent, 0.25) : p.Hover, r, radius);
    }

    // Three dots one above the other, the sign of a menu with more: the icon font has them only side by side.
    public static void Dots(Graphics g, Rectangle r, float dot, Color color)
    {
        var was = g.SmoothingMode; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var b = new SolidBrush(color))
            for (int i = -1; i <= 1; i++) g.FillEllipse(b, r.X + (r.Width - dot) / 2, r.Y + (r.Height - dot) / 2 + i * dot * 2.5f, dot, dot);
        g.SmoothingMode = was;
    }

    public static void Glyph(Graphics g, string glyph, Font f, Rectangle r, Color c) =>
        TextRenderer.DrawText(g, glyph, f, r, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

    public const TextFormatFlags Cell = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
}

// The look of the system's popup menus (NativeMenu draws itself), for popups of our own that offer a list: colours and sizes as measured on Windows 11.
internal static class MenuLook
{
    public const int Row = 22, Pad = 3, Side = 6, TextAt = 14, Font = 12;      // at 96 DPI; Side: of the lit row; TextAt: of the words, from either edge (no check marks)
    public const int Round = 3;      // the corners of the lit row, in pixels at any DPI (as Windows draws them)

    public static Color Back => Theme.Dark ? Color.FromArgb(0x2C, 0x2C, 0x2C) : Color.FromArgb(0xF9, 0xF9, 0xF9);
    public static Color Lit => Theme.Dark ? Color.FromArgb(0x35, 0x35, 0x35) : Color.FromArgb(0xF0, 0xF0, 0xF0);
    public static Color Edge => Theme.Dark ? Color.FromArgb(0x80, 0x80, 0x80) : Color.FromArgb(0xE5, 0xE5, 0xE5);
    public static Color Text => Theme.Dark ? Color.White : Color.Black;

    // The popup's ground and frame, with rounded corners over `around`.
    public static void Frame(Graphics g, Rectangle all, Color around, int radius)
    {
        using (var b = new SolidBrush(around)) g.FillRectangle(b, all);
        Gfx.FillRound(g, Back, all, radius);
        Gfx.StrokeRound(g, Edge, all, radius);
    }
}

// Dark / light palettes. Mode "auto" follows the Windows apps theme; "dark" / "light" force it.
internal static class Theme
{
    public static string Mode = "auto";
    public static bool Dark { get; private set; }
    public static Palette P { get; private set; } = Build(true);
    public static event Action? Changed;
    private static bool _note;
    private static SynchronizationContext? _ui;

    public static void Init(SynchronizationContext? ui)
    {
        _ui = ui;
        Update(false);
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category != UserPreferenceCategory.General || Mode != "auto") return;
            _ui?.Post(_ => Update(true), null);
        };
    }

    public static void SetMode(string mode) { Mode = mode; Update(true); }

    // This program's window is a sticky note (PadNote).
    public static bool Note { get => _note; set { if (value == _note) return; _note = value; Update(true); } }

    private static void Update(bool notify)
    {
        Dark = Mode == "dark" || (Mode == "auto" && SystemDark());
        var p = Build(Dark);
        if (_note) PadNote.Tint(p, Dark);
        P = p;
        SetPreferredAppMode(Dark ? 2 : 3);   // 2 = ForceDark, 3 = ForceLight (native popup menus)
        FlushMenuThemes();
        if (notify) Changed?.Invoke();
    }

    private static bool SystemDark()
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int v && v == 0; }
        catch { return false; }
    }

    private static Color SystemAccent()
    {
        try
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "AccentColor", null) is int v)
                return Color.FromArgb(v & 0xFF, (v >> 8) & 0xFF, (v >> 16) & 0xFF);
        }
        catch { }
        return Color.FromArgb(0, 120, 212);
    }

    public static Color Blend(Color a, Color b, double t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    private static Palette Build(bool dark)
    {
        var acc = SystemAccent();
        if (dark)
        {
            var back = Color.FromArgb(25, 25, 25);
            return new Palette
            {
                Surround = Color.FromArgb(32, 32, 32), Back = back, Text = Color.FromArgb(235, 235, 235), Dim = Color.FromArgb(140, 140, 140),
                HeaderText = Color.FromArgb(160, 160, 160), Stroke = Color.FromArgb(56, 56, 56), Field = Color.FromArgb(44, 44, 44), Hover = Color.FromArgb(52, 52, 52),
                CursorOn = Blend(back, acc, 0.30), CursorOff = Color.FromArgb(46, 46, 46), SelText = Color.FromArgb(255, 189, 89),
                Accent = acc, AccentText = Blend(acc, Color.White, 0.45), Link = acc,
                Thumb = Color.FromArgb(95, 95, 95), ThumbHot = Color.FromArgb(135, 135, 135),
                Dialog = Color.FromArgb(40, 40, 40), Danger = Color.FromArgb(199, 62, 54),
                Green = Color.FromArgb(108, 203, 95), Blue = Color.FromArgb(96, 165, 255), Amber = Color.FromArgb(240, 176, 58),
            };
        }
        var lb = Color.White;
        return new Palette
        {
            Surround = Color.FromArgb(243, 243, 243), Back = lb, Text = Color.FromArgb(27, 27, 27), Dim = Color.FromArgb(115, 115, 115),
            HeaderText = Color.FromArgb(95, 95, 95), Stroke = Color.FromArgb(225, 225, 225), Field = Color.FromArgb(250, 250, 250), Hover = Color.FromArgb(235, 235, 235),
            CursorOn = Blend(lb, acc, 0.20), CursorOff = Color.FromArgb(238, 238, 238), SelText = Color.FromArgb(190, 40, 25),
            Accent = acc, AccentText = Blend(acc, Color.Black, 0.2), Link = acc,
            Thumb = Color.FromArgb(190, 190, 190), ThumbHot = Color.FromArgb(150, 150, 150),
            Dialog = Color.FromArgb(243, 243, 243), Danger = Color.FromArgb(196, 43, 28),
            Green = Color.FromArgb(16, 124, 16), Blue = Color.FromArgb(0, 103, 192), Amber = Color.FromArgb(200, 118, 0),
        };
    }

    // Dark title bar + Mica (Windows 11 22621+); older builds get a caption in the window colour.
    public static void StyleWindow(IntPtr hwnd, bool dialog)
    {
        int dark = Dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
        if (Environment.OSVersion.Version.Build >= 22621)
        {
            int type = dialog ? 4 : 2;                 // Mica Alt for dialogs, Mica for the main window
            DwmSetWindowAttribute(hwnd, 38, ref type, 4);
            int def = unchecked((int)0xFFFFFFFF);      // DWMWA_COLOR_DEFAULT: let Mica show through
            DwmSetWindowAttribute(hwnd, 35, ref def, 4);
            DwmSetWindowAttribute(hwnd, 36, ref def, 4);
        }
        else
        {
            var c = dialog ? P.Dialog : P.Surround;
            int cap = c.R | (c.G << 8) | (c.B << 16);
            DwmSetWindowAttribute(hwnd, 35, ref cap, 4);
            int txt = P.Text.R | (P.Text.G << 8) | (P.Text.B << 16);
            DwmSetWindowAttribute(hwnd, 36, ref txt, 4);
        }
    }

    // The thin line Windows 11 draws around a window; null = its own.
    public static void EdgeOf(IntPtr hwnd, Color? color)
    {
        int c = color is { } line ? ColorTranslator.ToWin32(line) : unchecked((int)0xFFFFFFFF);
        DwmSetWindowAttribute(hwnd, 34 /* DWMWA_BORDER_COLOR */, ref c, 4);
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    [DllImport("uxtheme.dll", EntryPoint = "#135")] private static extern int SetPreferredAppMode(int mode);
    [DllImport("uxtheme.dll", EntryPoint = "#136")] private static extern void FlushMenuThemes();
}
