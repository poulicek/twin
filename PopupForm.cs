using System.Runtime.InteropServices;

namespace Twin;

// What Twin's own popups have in common (the Ctrl card, the lists under a field): a window that never takes the focus, nor by a click on it, its corners,
// ground and fonts, made anew on a monitor of another scale, and how a row is lit. Popups that stand for a system menu look like one instead: MenuLook.
internal abstract class PopupForm : Form
{
    public const int Row = 26;      // at 96 DPI

    private Font? _text, _small, _bold, _icons;
    private int _fontsOf;      // the DPI they were made for

    protected PopupForm()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        SetStyle(ControlStyles.Selectable, false);      // (a click must not take the focus from the field: its selection would go grey)
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
    }

    public static Color Ground => Theme.Blend(Theme.P.Dialog, Theme.P.Text, 0.03);
    public static Color Edge => Theme.Blend(Theme.P.Stroke, Theme.P.Text, 0.12);
    public static Color Hot => Theme.Blend(Theme.P.Dialog, Theme.P.Text, 0.14);      // the row under the mouse

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; return cp; } }      // NOACTIVATE | TOOLWINDOW

    // (the style alone does not keep a click from activating it: the field would lose the focus and take the list away with it)
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x21) { m.Result = 3; return; }      // WM_MOUSEACTIVATE: MA_NOACTIVATE
        base.WndProc(ref m);
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); RoundCorners(Handle); }

    // By Windows 11.
    public static void RoundCorners(IntPtr window) { int round = 2; DwmSetWindowAttribute(window, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref round, 4); }
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

    protected int Px(float v) => (int)Math.Round(v * DeviceDpi / 96f);
    protected int RowH => Px(Row);

    protected Font TextFont { get { Fonts(); return _text!; } }
    protected Font SmallFont { get { Fonts(); return _small!; } }
    protected Font BoldFont { get { Fonts(); return _bold!; } }
    protected Font IconFont { get { Fonts(); return _icons!; } }

    private void Fonts()
    {
        if (_fontsOf == DeviceDpi) return;
        DropFonts();
        float s = (_fontsOf = DeviceDpi) / 96f;
        _text = Ui.Font(13f * s); _small = Ui.Font(12f * s); _bold = Ui.Font(12f * s, FontStyle.Bold); _icons = Ui.IconFont(15f * s);
    }

    private void DropFonts() { _text?.Dispose(); _small?.Dispose(); _bold?.Dispose(); _icons?.Dispose(); }

    protected override void Dispose(bool disposing) { if (disposing) DropFonts(); base.Dispose(disposing); }

    protected int Wide(string text, Font font) => TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding).Width;

    public static void DrawGround(Graphics g, Size size)
    {
        g.Clear(Ground);
        using var pen = new Pen(Edge);
        g.DrawRectangle(pen, 0, 0, size.Width - 1, size.Height - 1);
    }

    protected void LightRow(Graphics g, Rectangle row, bool picked, bool hot)
    {
        if (picked)
        {
            Gfx.FillRound(g, Theme.P.CursorOn, row, Px(5));
            Gfx.StrokeRound(g, Theme.Blend(Theme.P.CursorOn, Theme.P.Accent, 0.5), row, Px(5), 1f);
        }
        else if (hot) Gfx.FillRound(g, Hot, row, Px(5));
    }
}

// A list of suggestions under a field, which keeps the keys: the host says which row is picked (Up / Down there), the mouse lights one and a click takes
// it. A remembered row has a × that forgets it.
internal abstract class SuggestPopup : PopupForm
{
    public event Action<int>? Picked;
    public event Action<int>? Forget;
    private int _hover = -1;

    protected abstract int Rows { get; }
    protected abstract bool Remembered(int row);
    protected virtual int TopOf(int row) => Px(6) + row * RowH;
    protected Rectangle RowRect(int row) => new(Px(5), TopOf(row), Width - Px(10), RowH);

    // The rows are others now.
    protected void Renew() { if (_hover >= Rows) _hover = -1; Invalidate(); }

    private int RowAt(Point p) { for (int i = 0; i < Rows; i++) if (p.Y >= TopOf(i) && p.Y < TopOf(i) + RowH) return i; return -1; }
    private Rectangle CrossAt(int row) => new(Width - Px(5) - Px(30), TopOf(row), Px(30), RowH);
    private bool OnCross(Point p) => RowAt(p) is var i and >= 0 && Remembered(i) && CrossAt(i).Contains(p);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = RowAt(e.Location);
        Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
        if (i != _hover || i >= 0 && Remembered(i)) { _hover = i; Invalidate(); }      // (within a row the × lights by itself)
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (_hover >= 0) { _hover = -1; Invalidate(); } }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || RowAt(e.Location) is not (var i and >= 0)) return;
        if (OnCross(e.Location)) { _hover = -1; Forget?.Invoke(i); } else Picked?.Invoke(i);
    }

    // The row's ground.
    protected Rectangle DrawRow(Graphics g, int row, bool picked)
    {
        var at = RowRect(row);
        LightRow(g, at, picked, row == _hover);
        return at;
    }

    // The × of a remembered row that is picked or under the mouse.
    protected void DrawCross(Graphics g, int row, bool picked)
    {
        if (!Remembered(row) || !picked && row != _hover) return;
        var at = CrossAt(row);
        bool on = row == _hover && OnCross(PointToClient(MousePosition));
        if (on) Gfx.FillRound(g, Theme.Blend(picked ? Theme.P.CursorOn : Hot, Theme.P.Text, 0.12), Rectangle.Inflate(at, -Px(3), -Px(3)), Px(4));
        TextRenderer.DrawText(g, "\u2715", SmallFont, at, on ? Theme.P.Text : Theme.P.Dim, Gfx.Cell | TextFormatFlags.HorizontalCenter);
    }

    // Under the field or, when there is no room, above it.
    protected void PlaceBy(Rectangle field, int width, int height)
    {
        var area = Screen.FromRectangle(field).WorkingArea;
        int x = Math.Min(field.X, area.Right - width - Px(4)), y = field.Bottom + Px(4);
        if (y + height > area.Bottom) y = Math.Max(area.Top, field.Top - height - Px(4));
        Bounds = new Rectangle(x, y, width, height);
    }
}
