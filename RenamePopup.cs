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
    private Font _f = null!, _small = null!, _ico = null!;
    public event Action<int>? Picked;
    public event Action<int>? Forget;      // the × of a remembered name
    private List<string> _pats = new();      // remembered names, when no variable list is open
    private int _patSel = -1, _hover = -1;
    private bool _compact;      // narrower than usual: the old names of the preview keep a third of the width
    public List<string>? Glyphs;      // an icon (Segoe Fluent glyph) before each remembered row, "" = none
    public int Fixed;      // the first rows are not remembered names: no × (the address bar's preset)

    public RenamePopup()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        SetStyle(ControlStyles.Selectable, false);      // (a click must not take the focus from the editor, see NewPopup)
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; return cp; } }
    // (the style alone does not keep a click from activating it: the field would lose the focus and take the list away with it)
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x21) { m.Result = 3; return; }      // WM_MOUSEACTIVATE: MA_NOACTIVATE
        base.WndProc(ref m);
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int round = 2; DwmSetWindowAttribute(Handle, 33, ref round, 4);
    }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

    private int Px(float v) => (int)Math.Round(v * DeviceDpi / 96f);
    private int SugH => Px(26);
    private int PrevH => Px(24);

    public void SetState(List<RenameMask.Var> sugg, int sel, List<Prev> prev, int more, string hint, List<string>? pats = null, int patSel = -1)
    {
        _sugg = sugg; _sel = sel; _prev = prev; _more = more; _hint = hint; _pats = pats ?? new(); _patSel = patSel; if (_hover >= Rows) _hover = -1;
        float s = DeviceDpi / 96f;
        _f ??= Ui.Font(13f * s); _small ??= Ui.Font(12f * s); _ico ??= Ui.IconFont(15f * s);
        Invalidate();
    }

    private bool HasGlyphs => Glyphs != null && Glyphs.Any(g => g.Length > 0);
    private int Rows => _pats.Count > 0 ? _pats.Count : _sugg.Count;

    private int ContentHeight()
    {
        int h = Px(12);
        h += Rows * SugH;
        if (Rows > 0 && (_prev.Count > 0 || _hint.Length > 0)) h += Px(8);
        h += _prev.Count * PrevH + (_more > 0 ? PrevH : 0);
        if (_prev.Count == 0 && _hint.Length > 0) h += PrevH;
        return h;
    }

    // maxWidth: the room there is (the lines are shortened with "…"; the old names then get less, the new ones more)
    public void PlaceAt(Rectangle editScreen, int minWidth, int maxWidth = int.MaxValue)
    {
        float s = DeviceDpi / 96f;
        _f ??= Ui.Font(13f * s); _small ??= Ui.Font(12f * s);
        int w = minWidth;
        foreach (var t in _pats) w = Math.Max(w, Px(60) + (HasGlyphs ? Px(26) : 0) + TextRenderer.MeasureText(t, _f, Size.Empty, TextFormatFlags.NoPadding).Width);
        foreach (var v in _sugg) w = Math.Max(w, Px(150) + TextRenderer.MeasureText(v.Desc, _f, Size.Empty, TextFormatFlags.NoPadding).Width);
        int oldW = OldColumnWidth();
        foreach (var p in _prev) w = Math.Max(w, Px(70) + oldW + TextRenderer.MeasureText(p.New, _f, Size.Empty, TextFormatFlags.NoPadding).Width);
        var wa = Screen.FromRectangle(editScreen).WorkingArea;
        w = Math.Min(w, Math.Max(Math.Min(maxWidth, wa.Width - Px(20)), Px(120)));
        _compact = w < Px(380);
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

    private int SugAt(Point p) { int i = (p.Y - Px(6)) / SugH; return p.Y >= Px(6) && i >= 0 && i < Rows ? i : -1; }
    private Rectangle CrossAt(int i) => new(Width - Px(5) - Px(30), Px(6) + i * SugH, Px(30), SugH);
    private bool OnCross(Point p) => _pats.Count > 0 && SugAt(p) is var i and >= 0 && i >= Fixed && CrossAt(i).Contains(p);
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = SugAt(e.Location); Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
        if (i != _hover) { _hover = i; Invalidate(); }
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (_hover >= 0) { _hover = -1; Invalidate(); } }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || SugAt(e.Location) is not (var i and >= 0)) return;
        if (OnCross(e.Location)) { _hover = -1; Forget?.Invoke(i); } else Picked?.Invoke(i);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; var p = Theme.P;
        g.Clear(Theme.Blend(p.Dialog, p.Text, 0.03));
        using (var pen = new Pen(Theme.Blend(p.Stroke, p.Text, 0.12))) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        const TextFormatFlags nf = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        int y = Px(6);
        for (int i = 0; i < _pats.Count; i++, y += SugH)
        {
            var row = new Rectangle(Px(5), y, Width - Px(10), SugH);
            if (i == _patSel)
            {
                Gfx.FillRound(g, p.CursorOn, row, Px(5));
                Gfx.StrokeRound(g, Theme.Blend(p.CursorOn, p.Accent, 0.5), row, Px(5), 1f);
            }
            int tx = Px(10);
            if (HasGlyphs)
            {
                if (i < Glyphs!.Count && Glyphs[i].Length > 0) Gfx.Glyph(g, Glyphs[i], _ico, new Rectangle(row.X + Px(6), y, Px(22), SugH), p.AccentText);
                tx += Px(26);
            }
            TextRenderer.DrawText(g, _pats[i], _f, new Rectangle(row.X + tx, y, row.Width - tx - Px(40), SugH), p.Text, nf);
            if (i >= Fixed && (i == _hover || i == _patSel))
            {
                var x = CrossAt(i); bool on = i == _hover && OnCross(PointToClient(MousePosition));
                if (on) Gfx.FillRound(g, Theme.Blend(i == _patSel ? p.CursorOn : Theme.Blend(p.Dialog, p.Text, 0.03), p.Text, 0.12), Rectangle.Inflate(x, -Px(3), -Px(3)), Px(4));
                TextRenderer.DrawText(g, "\u2715", _small, x, on ? p.Text : p.Dim, nf | TextFormatFlags.HorizontalCenter);
            }
        }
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
        if (Rows > 0 && (_prev.Count > 0 || _hint.Length > 0))
        {
            Gfx.Line(g, p.Stroke, Px(10), y + Px(2), Width - Px(10), y + Px(2));
            y += Px(8);
        }
        var bad = Color.FromArgb(0xE5, 0x6B, 0x6B);
        int colW = Math.Min(OldColumnWidth(), _compact ? Width / 3 - Px(14) : Width / 2 - Px(20));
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
