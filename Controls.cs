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

// Rounded text field (Win 11 style: fill, hairline border, accent line under it while focused).
internal sealed class FieldBox : Control
{
    public readonly TextBox Input = new() { BorderStyle = BorderStyle.None };

    public FieldBox()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.ContainerControl, true);
        Controls.Add(Input);
        Input.GotFocus += (_, _) => Invalidate();
        Input.LostFocus += (_, _) => Invalidate();
        Restyle();
        Theme.Changed += Restyle;
    }

    private void Restyle() { Input.BackColor = Theme.P.Field; Input.ForeColor = Theme.P.Text; Invalidate(); }
    private int Pad => (int)Math.Round(8 * DeviceDpi / 96f);
    public int FitHeight => Input.PreferredHeight + 2 * (int)Math.Round(6 * DeviceDpi / 96f);
    [System.Diagnostics.CodeAnalysis.AllowNull] public override string Text { get => Input.Text; set => Input.Text = value ?? ""; }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Input.Font = Font; PerformLayout(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Input.Focus(); }
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int h = Input.PreferredHeight;
        Input.SetBounds(Pad, (Height - h) / 2, Math.Max(10, Width - 2 * Pad), h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.P; var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Dialog);
        int rad = (int)Math.Round(5 * DeviceDpi / 96f);
        var r = new Rectangle(0, 0, Width, Height);
        Gfx.FillRound(g, p.Field, r, rad);
        Gfx.StrokeRound(g, p.Stroke, r, rad);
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
    public DialogResult DialogResult { get; set; }
    private bool _hover, _down, _default;

    public RoundButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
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
        Color back, fore;
        if (Danger) { back = Theme.Blend(p.Danger, Color.Black, _down ? .2 : 0); if (_hover && !_down) back = Theme.Blend(p.Danger, Color.White, .12); fore = Color.White; }
        else if (Primary || _default) { back = _down ? Theme.Blend(p.Accent, Color.Black, .25) : _hover ? Theme.Blend(p.Accent, Color.White, .12) : p.Accent; fore = Color.White; }
        else { back = _down ? Theme.Blend(p.Hover, p.Back, .5) : _hover ? p.Hover : p.Field; fore = p.Text; }
        int rad = (int)Math.Round(5 * DeviceDpi / 96f);
        var r = new Rectangle(0, 0, Width, Height);
        Gfx.FillRound(g, back, r, rad);
        if (!(Primary || _default || Danger)) Gfx.StrokeRound(g, p.Stroke, r, rad);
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

internal sealed class ModernCheck : Control
{
    private bool _checked;
    public bool Checked { get => _checked; set { _checked = value; Invalidate(); } }

    public ModernCheck()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
    }

    public Size Measure()
    {
        int b = (int)Math.Round(18 * DeviceDpi / 96f), gap = (int)Math.Round(8 * DeviceDpi / 96f);
        var t = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        return new Size(3 * 2 * DeviceDpi / 96 + b + gap + t.Width + 4, Math.Max(b, t.Height) + 8);
    }

    protected override void OnClick(EventArgs e) { Checked = !Checked; Focus(); base.OnClick(e); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { Checked = !Checked; e.Handled = true; } base.OnKeyDown(e); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.P; var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? p.Dialog);
        int b = (int)Math.Round(18 * DeviceDpi / 96f), gap = (int)Math.Round(8 * DeviceDpi / 96f);
        int off = (int)Math.Round(3 * DeviceDpi / 96f);
        var box = new Rectangle(off, (Height - b) / 2, b, b);
        int rad = (int)Math.Round(4 * DeviceDpi / 96f);
        if (Checked)
        {
            Gfx.FillRound(g, p.Accent, box, rad);
            using var f = Ui.IconFont(b * 0.62f);
            Gfx.Glyph(g, "", f, box, Color.White);
        }
        else { Gfx.FillRound(g, p.Field, box, rad); Gfx.StrokeRound(g, Theme.Blend(p.Dim, p.Back, .3), box, rad); }
        // keyboard focus: a thin ring around the check square only (not the whole control, and not after a mouse click)
        if (Focused && ShowFocusCues) Gfx.StrokeRound(g, p.AccentText, Rectangle.Inflate(box, (int)Math.Round(3 * DeviceDpi / 96f), (int)Math.Round(3 * DeviceDpi / 96f)), rad + 3, 1f);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(off + b + gap, 0, Math.Max(0, Width - off - b - gap), Height), p.Text, Gfx.Cell);
    }
}
