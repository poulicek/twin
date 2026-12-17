namespace Twin;

// Under the inline rename editor: variable suggestions (while a "[" is open), a preview of the new names, or a short hint.
// Never takes focus; the pane drives it. A click on a suggestion applies it.
internal sealed class RenamePopup : Form
{
    public sealed record Prev(string Old, string New, bool Bad);

    private List<RenameMask.Var> _sugg = new();
    private List<Prev> _prev = new();
    private int _sel = -1, _more;
    private string _hint = "";
    private Font _f = null!, _small = null!;
    public event Action<int>? Picked;

    public RenamePopup()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        SetStyle(ControlStyles.Selectable, false);      // (a click must not take the focus from the editor, see NewPopup)
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; return cp; } }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4);
    }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

    private int Px(float v) => (int)Math.Round(v * DeviceDpi / 96f);
    private int SugH => Px(26);
    private int PrevH => Px(24);

    public void SetState(List<RenameMask.Var> sugg, int sel, List<Prev> prev, int more, string hint)
    {
        _sugg = sugg; _sel = sel; _prev = prev; _more = more; _hint = hint;
        float s = DeviceDpi / 96f;
        _f ??= Ui.Font(13f * s); _small ??= Ui.Font(12f * s);
        Invalidate();
    }

    private int ContentHeight()
    {
        int h = Px(12);
        h += _sugg.Count * SugH;
        if (_sugg.Count > 0 && (_prev.Count > 0 || _hint.Length > 0)) h += Px(8);
        h += _prev.Count * PrevH + (_more > 0 ? PrevH : 0);
        if (_prev.Count == 0 && _hint.Length > 0) h += PrevH;
        return h;
    }

    public void PlaceAt(Rectangle editScreen, int minWidth)
    {
        float s = DeviceDpi / 96f;
        _f ??= Ui.Font(13f * s); _small ??= Ui.Font(12f * s);
        int w = minWidth;
        foreach (var v in _sugg) w = Math.Max(w, Px(150) + TextRenderer.MeasureText(v.Desc, _f, Size.Empty, TextFormatFlags.NoPadding).Width);
        int oldW = OldColumnWidth();
        foreach (var p in _prev) w = Math.Max(w, Px(70) + oldW + TextRenderer.MeasureText(p.New, _f, Size.Empty, TextFormatFlags.NoPadding).Width);
        var wa = Screen.FromRectangle(editScreen).WorkingArea;
        w = Math.Min(w, wa.Width - Px(20));
        int h = ContentHeight();
        int x = Math.Min(editScreen.X, wa.Right - w - Px(4));
        int y = editScreen.Bottom + Px(4);
        if (y + h > wa.Bottom) y = Math.Max(wa.Top, editScreen.Top - h - Px(4));
        Bounds = new Rectangle(x, y, w, h);
    }

    // the old names share one column so the arrows and the new names line up
    private int OldColumnWidth()
    {
        int w = 0;
        foreach (var p in _prev) w = Math.Max(w, TextRenderer.MeasureText(p.Old, _f, Size.Empty, TextFormatFlags.NoPadding).Width);
        return Math.Min(w + Px(2), Px(320));
    }

    private int SugAt(Point p) { int i = (p.Y - Px(6)) / SugH; return p.Y >= Px(6) && i >= 0 && i < _sugg.Count ? i : -1; }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Cursor = SugAt(e.Location) >= 0 ? Cursors.Hand : Cursors.Default; }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left && SugAt(e.Location) is var i and >= 0) Picked?.Invoke(i); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; var p = Theme.P;
        g.Clear(Theme.Blend(p.Dialog, p.Text, 0.03));
        using (var pen = new Pen(Theme.Blend(p.Stroke, p.Text, 0.12))) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        const TextFormatFlags nf = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        int y = Px(6);
        for (int i = 0; i < _sugg.Count; i++, y += SugH)
        {
            var row = new Rectangle(Px(5), y, Width - Px(10), SugH);
            if (i == _sel)
            {
                Gfx.FillRound(g, p.CursorOn, row, Px(5));
                Gfx.StrokeRound(g, Theme.Blend(p.CursorOn, p.Accent, 0.5), row, Px(5), 1f);
            }
            TextRenderer.DrawText(g, _sugg[i].Token, _small, new Rectangle(row.X + Px(10), y, Px(110), SugH), p.AccentText, nf);
            TextRenderer.DrawText(g, _sugg[i].Desc, _f, new Rectangle(row.X + Px(124), y, row.Width - Px(134), SugH), p.Text, nf);
        }
        if (_sugg.Count > 0 && (_prev.Count > 0 || _hint.Length > 0))
        {
            Gfx.Line(g, p.Stroke, Px(10), y + Px(2), Width - Px(10), y + Px(2));
            y += Px(8);
        }
        var bad = Color.FromArgb(0xE5, 0x6B, 0x6B);
        int colW = Math.Min(OldColumnWidth(), Width / 2 - Px(20));
        foreach (var pr in _prev)
        {
            TextRenderer.DrawText(g, pr.Old, _f, new Rectangle(Px(14), y, colW, PrevH), p.Dim, nf);
            int ax = Px(14) + colW + Px(6);
            TextRenderer.DrawText(g, "\u2192", _f, new Rectangle(ax, y, Px(20), PrevH), p.Dim, nf);
            TextRenderer.DrawText(g, pr.New.Length == 0 ? "(empty)" : pr.New, _f, new Rectangle(ax + Px(24), y, Width - ax - Px(34), PrevH), pr.Bad ? bad : p.Text, nf);
            y += PrevH;
        }
        if (_more > 0) { TextRenderer.DrawText(g, $"\u2026 and {_more} more", _small, new Rectangle(Px(14), y, Width - Px(28), PrevH), p.Dim, nf); y += PrevH; }
        if (_prev.Count == 0 && _hint.Length > 0) TextRenderer.DrawText(g, _hint, _small, new Rectangle(Px(14), y, Width - Px(28), PrevH), p.Dim, nf);
    }
}
