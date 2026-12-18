namespace Twin;

// Bottom function-key bar: key caps + labels, clickable. Labels shrink with an ellipsis, never overflow their cell.
internal sealed class KeyBar : Control
{
    private static readonly (string Key, string Label, Cmd Cmd)[] Cells = new[]
    {
        (Keys.F1, "Help"), (Keys.F2, "Rename"), (Keys.F3, "Open with"), (Keys.F4, "Share"), (Keys.F5, "Copy"), (Keys.F6, "Move"), (Keys.F7, "New"), (Keys.F8, "Delete"),
    }.Select(c => (c.Item1.ToString(), c.Item2, Commands.Find(c.Item1)!.Value)).Append((Commands.Key(Cmd.Previews), "Preview", Cmd.Previews)).ToArray();

    public event Action<Cmd>? Clicked;
    public bool Previews = true;                  // thumbnails are on; the cell of Cmd.Previews is dimmed when they are off
    public Func<Cmd, bool> Off = _ => false;      // does not work in the place that is shown: dimmed (a click says why)
    private readonly bool[] _off = new bool[Cells.Length];
    private int _hover = -1;
    private Font _font = null!, _keyFont = null!;

    public KeyBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        MakeFonts();
        Theme.Changed += Invalidate;
    }

    public void SetPreviews(bool on) { if (on == Previews) return; Previews = on; Invalidate(); }
    private bool Dim(int i) => _off[i] || Cells[i].Cmd == Cmd.Previews && !Previews;

    // The panel shows something else: only a change is drawn.
    public void Check()
    {
        bool changed = false;
        for (int i = 0; i < Cells.Length; i++) if (Off(Cells[i].Cmd) is var off && off != _off[i]) { _off[i] = off; changed = true; }
        if (changed) Invalidate();
    }

    private void MakeFonts() { float s = DeviceDpi / 96f; _font = Ui.Font(12.5f * s); _keyFont = Ui.Font(11.5f * s, FontStyle.Regular); }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); MakeFonts(); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); MakeFonts(); Invalidate(); }

    private const TextFormatFlags Fl = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    // The bar is all or nothing: MainForm hides it when the full key + label cells do not fit the window.
    public bool FitsFully(int width)
    {
        float s = DeviceDpi / 96f; int pad = (int)(6 * s), gap = (int)(6 * s), m = (int)(2 * s);
        int cell = Cells.Take(Cells.Length - 1).Max(c => TextRenderer.MeasureText(c.Key, _keyFont, Size.Empty, Fl).Width + 2 * pad + gap
            + TextRenderer.MeasureText(c.Label, _font, Size.Empty, Fl).Width) + 2 * pad + 2 * m + (int)(8 * s);      // + breathing room per cell
        return width >= cell * (Cells.Length - 1) + LastWidth() + (int)(16 * s);
    }

    // The function keys share the width equally; the last cell (a key with a modifier) is only as wide as it needs to be.
    private int LastWidth()
    {
        float s = DeviceDpi / 96f; int pad = (int)(6 * s), gap = (int)(6 * s), m = (int)(2 * s); var c = Cells[^1];
        return TextRenderer.MeasureText(c.Key, _keyFont, Size.Empty, Fl).Width + 2 * pad + gap + TextRenderer.MeasureText(c.Label, _font, Size.Empty, Fl).Width + 2 * pad + 2 * m + (int)(8 * s);
    }

    private (int Count, int Cw, bool Labels) Fit() => (Cells.Length, Math.Max(1, Width - LastWidth()) / (Cells.Length - 1), true);

    private int At(int x) { var (n, cw, _) = Fit(); return x >= cw * (n - 1) ? n - 1 : Math.Clamp(x / Math.Max(1, cw), 0, n - 2); }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); var i = At(e.X); if (i != _hover) { _hover = i; Invalidate(); } }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = -1; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (e.Button == MouseButtons.Left) Clicked?.Invoke(Cells[At(e.X)].Cmd); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; var p = Theme.P; float s = DeviceDpi / 96f;
        g.Clear(p.Surround);
        var (count, cw, labels) = Fit(); int m = (int)(2 * s), rad = (int)(5 * s), pad = (int)(6 * s), gap = (int)(6 * s);
        const TextFormatFlags f = Fl;
        for (int i = 0; i < count; i++)
        {
            var cell = new Rectangle(i * cw + m, m, (i == count - 1 ? Width - i * cw : cw) - 2 * m, Height - 2 * m);
            if (i == _hover) Gfx.FillRound(g, p.Hover, cell, rad);
            int kw = TextRenderer.MeasureText(g, Cells[i].Key, _keyFont, Size.Empty, f).Width + 2 * pad;
            int lw = TextRenderer.MeasureText(g, Cells[i].Label, _font, Size.Empty, f).Width;
            int avail = cell.Width - 2 * pad;
            // key cap
            int total = labels ? kw + gap + lw : kw;
            int x = cell.X + Math.Max(pad, (cell.Width - Math.Min(total, avail)) / 2);
            int kh = (int)(Height - 2 * m - 6 * s);
            var cap = new Rectangle(x, cell.Y + (cell.Height - kh) / 2, Math.Min(kw, avail), kh);
            Gfx.FillRound(g, p.Field, cap, (int)(4 * s));
            Gfx.StrokeRound(g, p.Stroke, cap, (int)(4 * s));
            TextRenderer.DrawText(g, Cells[i].Key, _keyFont, cap, Dim(i) ? p.Dim : p.AccentText, f | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
            int lx = cap.Right + gap;
            int lr = cell.Right - pad;
            if (labels && lr - lx > (int)(14 * s))
                TextRenderer.DrawText(g, Cells[i].Label, _font, new Rectangle(lx, cell.Y, lr - lx, cell.Height), Dim(i) ? p.Dim : p.Text, f | TextFormatFlags.EndEllipsis);
        }
    }
}
