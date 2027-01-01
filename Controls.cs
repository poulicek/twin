using System.Drawing.Drawing2D;

namespace Twin;

// Base for dialogs: pixel-sized fonts and manual layout from DeviceDpi (anchors + AutoScale broke at 125 %+),
// Mica / dark title bar, follows theme changes.
internal class ThemedForm : Form
{
    protected int Px(float v) => (int)Math.Round(v * DeviceDpi / 96f);
    protected bool MainWindow;

    protected ThemedForm()
    {
        AutoScaleMode = AutoScaleMode.None;
        Font = Ui.Font(13f * DeviceDpi / 96f);
        BackColor = Theme.P.Dialog; ForeColor = Theme.P.Text;
        Theme.Changed += OnTheme;
    }

    protected virtual void OnTheme()
    {
        BackColor = MainWindow ? Theme.P.Surround : Theme.P.Dialog; ForeColor = Theme.P.Text;
        if (IsHandleCreated) Theme.StyleWindow(Handle, !MainWindow);
        Invalidate(true);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Font = Ui.Font(13f * DeviceDpi / 96f);
        Theme.StyleWindow(Handle, !MainWindow);
        PerformLayout();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Font = Ui.Font(13f * DeviceDpi / 96f);
        PerformLayout(); Invalidate(true);
    }

    protected override void Dispose(bool disposing) { if (disposing) Theme.Changed -= OnTheme; base.Dispose(disposing); }
}

// One-line input, as high as its text. WinForms takes Font.Height, which at 150 % is a pixel short of what Windows draws
// with: the bottom of "g" was cut off.
internal sealed class LineBox : TextBox
{
    public LineBox() { BorderStyle = BorderStyle.None; AutoSize = false; }
    public int LineHeight => Math.Max(PreferredHeight, TextRenderer.MeasureText("g", Font, Size.Empty, TextFormatFlags.NoPadding).Height);
}

// Rounded text field (Win 11 style: fill, hairline border, accent line under it while focused).
internal class FieldBox : Control
{
    public readonly LineBox Input = new();

    public FieldBox()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.ContainerControl, true);
        Controls.Add(Input);
        Input.MouseEnter += (_, _) => Over();
        Input.MouseLeave += (_, _) => Over();
        Input.GotFocus += (_, _) => Restyle();
        Input.LostFocus += (_, _) => { if (Quiet) Input.Select(0, 0); Restyle(); };      // (quiet again, it shows the beginning)
        Restyle();
        Theme.Changed += Restyle;
    }

    private int _room, _noteRoom;
    private string _note = "";
    public string Note { get => _note; set { if (_note == value) return; _note = value; Invalidate(); } }      // a dim text behind what is typed

    // Room at the right end for the owner's flat buttons, and before it for the note.
    public void Reserve(int buttons, int note) { if ((_room, _noteRoom) == (buttons, note)) return; (_room, _noteRoom) = (buttons, note); PerformLayout(); Invalidate(); }

    protected override void Dispose(bool disposing) { if (disposing) Theme.Changed -= Restyle; base.Dispose(disposing); }

    // Quiet: without the keys it is only its words, on the parent's colour, lit under the mouse; a click makes it a field.
    public bool Quiet { get; set { field = value; Restyle(); } }
    private bool Plain => Quiet && !Input.Focused;
    private bool _over;
    internal bool Hovered { get => _over; set { if (_over == value) return; _over = value; Restyle(); } }
    private void Over() => Hovered = IsHandleCreated && ClientRectangle.Contains(PointToClient(Cursor.Position));      // (also from the text to the rim around it)
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Over(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Over(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Input.Focus(); }
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (!Visible) Hovered = false; }
    private void Restyle() { Input.BackColor = !Plain ? Theme.P.Field : _over ? Theme.P.Hover : Theme.P.Back; Input.ForeColor = Theme.P.Text; Invalidate(); }
    private int Pad => (int)Math.Round(8 * DeviceDpi / 96f);
    public int FitHeight => Input.LineHeight + 2 * (int)Math.Round(6 * DeviceDpi / 96f);
    [System.Diagnostics.CodeAnalysis.AllowNull] public override string Text { get => Input.Text; set => Input.Text = value ?? ""; }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Input.Font = Font; PerformLayout(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Input.Focus(); }
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int h = Input.LineHeight;
        Input.SetBounds(Pad, (Height - h) / 2, Math.Max(10, Width - 2 * Pad - _room - _noteRoom), h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.P; var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Dialog);
        if (Plain) { if (_over) Gfx.FillRound(g, p.Hover, new(0, 0, Width, Height), (int)Math.Round(5 * DeviceDpi / 96f)); return; }
        int rad = (int)Math.Round(5 * DeviceDpi / 96f);
        var r = new Rectangle(0, 0, Width, Height);
        Gfx.FillRound(g, p.Field, r, rad);
        Gfx.StrokeRound(g, p.Stroke, r, rad);
        if (_note.Length > 0) TextRenderer.DrawText(g, _note, Font, new Rectangle(Width - _room - _noteRoom, 0, _noteRoom - Pad / 2, Height), p.Dim, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        if (Input.Focused)
        {
            var st = g.Save();
            using (var gp = Gfx.Round(r, rad)) g.SetClip(gp, CombineMode.Intersect);
            using var b = new SolidBrush(p.Accent);
            g.FillRectangle(b, 0, Height - (int)Math.Round(2 * DeviceDpi / 96f), Width, (int)Math.Round(2 * DeviceDpi / 96f));
            g.Restore(st);
        }
    }
}

internal sealed class RoundButton : Control, IButtonControl
{
    public bool Primary { get; set; }
    public bool Danger { get; set; }
    public bool Box { get; set; }      // drawn as a check box with its text, no button around it
    public bool Flat { get; set; }      // only its sign, inside a FieldBox (as the options in the search box)
    public bool On { get => _on; set { _on = value; Invalidate(); } }      // a choice that stays set (a toggle: the owner flips it on Click)
    private bool _on;
    public DialogResult DialogResult { get; set; }
    private bool _hover, _down, _default;

    public RoundButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
    }

    private void PaintBox(Graphics g, Palette p)
    {
        float s = DeviceDpi / 96f; int side = (int)Math.Round(16 * s), rad = (int)Math.Round(4 * s);
        var r = new Rectangle(0, (Height - side) / 2, side, side);
        if (_on) Gfx.FillRound(g, Enabled ? p.Accent : Theme.Blend(p.Accent, Parent?.BackColor ?? p.Dialog, .5), r, rad);      // (disabled: dimmed, it stays as it is)
        else { Gfx.FillRound(g, p.Field, r, rad); Gfx.StrokeRound(g, _hover && Enabled ? p.Accent : p.Stroke, r, rad); }
        if (_on)
        {
            var old = g.SmoothingMode; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.White, Math.Max(1.5f, 1.8f * s)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
            g.DrawLines(pen, new[] { new PointF(r.X + side * .26f, r.Y + side * .53f), new PointF(r.X + side * .44f, r.Y + side * .72f), new PointF(r.X + side * .76f, r.Y + side * .30f) });
            g.SmoothingMode = old;
        }
        var t = new Rectangle(side + (int)Math.Round(8 * s), 0, Width - side - (int)Math.Round(8 * s), Height);
        TextRenderer.DrawText(g, Text, Font, t, Enabled ? p.Text : p.Dim, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        if (Focused && ShowFocusCues) Gfx.StrokeRound(g, p.AccentText, new Rectangle(0, 0, Width, Height), rad, 1.5f);
    }

    private void PaintFlat(Graphics g, Palette p)
    {
        g.Clear(p.Field);
        var r = new Rectangle(0, 0, Width, Height);
        bool lit = _hover && Enabled;
        Gfx.Toggle(g, r, (int)Math.Round(4 * DeviceDpi / 96f), _on, lit);
        TextRenderer.DrawText(g, Text, Font, r, !Enabled ? Theme.Blend(p.Dim, p.Field, 0.55) : _on ? p.AccentText : lit ? p.Text : p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }

    public void NotifyDefault(bool value) { _default = value; Invalidate(); }
    public void PerformClick() { if (Enabled) OnClick(EventArgs.Empty); }

    protected override void OnClick(EventArgs e)
    {
        if (FindForm() is { } f && DialogResult != DialogResult.None) f.DialogResult = DialogResult;
        base.OnClick(e);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { Focus(); _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override bool IsInputKey(Keys k) => k == Keys.Enter && _default ? false : base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { e.Handled = true; PerformClick(); } base.OnKeyDown(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.P; var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Dialog);
        if (Box){ PaintBox(g, p); return; }
        if (Flat) { PaintFlat(g, p); return; }
        Color back, fore;
        if (Danger) { back = Theme.Blend(p.Danger, Color.Black, _down ? .2 : 0); if (_hover && !_down) back = Theme.Blend(p.Danger, Color.White, .12); fore = Color.White; }
        else if (Primary || _default) { back = _down ? Theme.Blend(p.Accent, Color.Black, .25) : _hover ? Theme.Blend(p.Accent, Color.White, .12) : p.Accent; fore = Color.White; }
        else { back = _down ? Theme.Blend(p.Hover, p.Back, .5) : _hover ? p.Hover : p.Field; fore = p.Text; if (_on) back = Theme.Blend(p.Accent, back, .3); }
        int rad = (int)Math.Round(5 * DeviceDpi / 96f);
        var r = new Rectangle(0, 0, Width, Height);
        Gfx.FillRound(g, back, r, rad);
        if (!(Primary || _default || Danger)) Gfx.StrokeRound(g, _on ? p.Accent : p.Stroke, r, rad);
        // focus ring only after keyboard navigation, so the default (accent) button is not mistaken for a focused one
        if (Focused && ShowFocusCues)
        {
            bool filled = Primary || _default || Danger;
            Gfx.StrokeRound(g, filled ? p.Back : p.AccentText, Rectangle.Inflate(r, -2, -2), Math.Max(2, rad - 2), 1.5f);
            if (filled) Gfx.StrokeRound(g, p.Text, r, rad, 1f);
        }
        TextRenderer.DrawText(g, Text, Font, r, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }
}
