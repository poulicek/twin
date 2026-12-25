namespace Twin;

// Suggestion list under the inline name editor of a new item: the remembered names with variables, then icon, type name, extension. Never takes focus (the editor keeps typing);
// the pane drives the highlight with Up / Down, a click picks a row. The last line is a hint, or the name the variables give.
internal sealed class NewPopup : Form
{
    private List<NewChoice> _items = new();
    private int _sel;
    private string _note = "";
    private bool _bad;
    private Font _f = null!, _small = null!;
    public event Action<int>? Picked;
    public event Action<int>? Forget;      // the × of a remembered name
    private int _hover = -1;

    public NewPopup()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        SetStyle(ControlStyles.Selectable, false);      // a click on a row must not take the focus from the name being edited (its selection would go grey)
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; return cp; } }      // NOACTIVATE | TOOLWINDOW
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
    private int RowH => Px(28);
    private int Pats => _items.Count(c => c.Pattern != null) is var n && n < _items.Count ? n : 0;      // the remembered names, set apart by a line
    private int Gap => Pats > 0 ? Px(9) : 0;
    private int RowTop(int i) => Px(6) + i * RowH + (Pats > 0 && i >= Pats ? Gap : 0);

    public void SetItems(List<NewChoice> items, int sel)
    {
        _items = items; _sel = sel; if (_hover >= items.Count) _hover = -1;
        float s = DeviceDpi / 96f;
        _f ??= Ui.Font(13f * s); _small ??= Ui.Font(12f * s);
        Invalidate();
    }

    public void SetNote(string note, bool bad) { if (note == _note && bad == _bad) return; _note = note; _bad = bad; Invalidate(); }

    // Sized for its rows and placed under (or, when there is no room, above) the editor.
    public void PlaceAt(Rectangle editScreen, int minWidth)
    {
        float s = DeviceDpi / 96f;
        _f ??= Ui.Font(13f * s); _small ??= Ui.Font(12f * s);
        int w = minWidth;
        foreach (var c in _items)
            w = Math.Max(w, Px(44) + TextRenderer.MeasureText(c.Label, _f, Size.Empty, TextFormatFlags.NoPadding).Width + Px(70));
        w = Math.Max(w, Px(28) + TextRenderer.MeasureText(_note, _small, Size.Empty, TextFormatFlags.NoPadding).Width);
        int h = _items.Count * RowH + Gap + Px(12) + (_note.Length > 0 ? Px(32) : 0);
        var wa = Screen.FromRectangle(editScreen).WorkingArea;
        w = Math.Min(w, wa.Width - Px(20));
        int x = Math.Min(editScreen.X, wa.Right - w - Px(4));
        int y = editScreen.Bottom + Px(4);
        if (y + h > wa.Bottom) y = Math.Max(wa.Top, editScreen.Top - h - Px(4));
        Bounds = new Rectangle(x, y, w, h);
    }

    private int RowAt(Point p) { for (int i = 0; i < _items.Count; i++) if (p.Y >= RowTop(i) && p.Y < RowTop(i) + RowH) return i; return -1; }

    private Rectangle CrossAt(int i) => new(Width - Px(5) - Px(30), RowTop(i), Px(30), RowH);      // the × of a remembered name, shown under the mouse or highlighted
    private bool OnCross(Point p) => RowAt(p) is var i and >= 0 && _items[i].Pattern != null && CrossAt(i).Contains(p);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = RowAt(e.Location); Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
        if (i != _hover) { _hover = i; Invalidate(); }
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (_hover >= 0) { _hover = -1; Invalidate(); } }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || RowAt(e.Location) is not (var i and >= 0)) return;
        if (OnCross(e.Location)) { _hover = -1; Forget?.Invoke(i); } else Picked?.Invoke(i);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; var p = Theme.P;
        g.Clear(Theme.Blend(p.Dialog, p.Text, 0.03));
        using (var pen = new Pen(Theme.Blend(p.Stroke, p.Text, 0.12))) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        const TextFormatFlags nf = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
        int y = Px(6);
        for (int i = 0; i < _items.Count; i++, y += RowH)
        {
            var c = _items[i];
            if (i == Pats && i > 0) { Gfx.Line(g, p.Stroke, Px(10), y + Gap / 2, Width - Px(10), y + Gap / 2); y += Gap; }
            var row = new Rectangle(Px(5), y, Width - Px(10), RowH);
            if (i == _sel)
            {
                Gfx.FillRound(g, p.CursorOn, row, Px(5));
                Gfx.StrokeRound(g, Theme.Blend(p.CursorOn, p.Accent, 0.5), row, Px(5), 1f);
            }
            if (c.Icon != null) g.DrawImage(c.Icon, new Rectangle(row.X + Px(8), y + (RowH - Px(16)) / 2, Px(16), Px(16)));
            var tr = new Rectangle(row.X + Px(34), y, row.Width - Px(34) - Px(60), RowH);
            TextRenderer.DrawText(g, c.Label, _f, tr, p.Text, nf | TextFormatFlags.EndEllipsis);
            if (c.Pattern != null && (i == _hover || i == _sel))
            {
                var x = CrossAt(i); bool on = i == _hover && OnCross(PointToClient(MousePosition));
                if (on) Gfx.FillRound(g, Theme.Blend(i == _sel ? p.CursorOn : Theme.Blend(p.Dialog, p.Text, 0.03), p.Text, 0.12), Rectangle.Inflate(x, -Px(3), -Px(4)), Px(4));
                TextRenderer.DrawText(g, "\u2715", _small, x, on ? p.Text : p.Dim, nf | TextFormatFlags.HorizontalCenter);
            }
            if (c.Pattern == null && c.Ext.Length > 0)
                TextRenderer.DrawText(g, "." + c.Ext, _small, new Rectangle(row.Right - Px(64), y, Px(56), RowH), p.Dim, nf | TextFormatFlags.Right);
        }
        if (_note.Length == 0) return;
        Gfx.Line(g, p.Stroke, Px(10), y + Px(2), Width - Px(10), y + Px(2));
        TextRenderer.DrawText(g, _note, _small, new Rectangle(Px(14), y + Px(6), Width - Px(28), Px(24)), _bad ? Color.FromArgb(0xE5, 0x6B, 0x6B) : p.Dim, nf | TextFormatFlags.EndEllipsis);
    }
}
