namespace Twin;

// Card shown while Ctrl is held: lists what the next key does (folders on Ctrl+1..9, favourites, common commands) in columns.
// While it is visible the arrow keys (Ctrl held) move a highlight and releasing Ctrl runs it; the mouse hovers and clicks rows too.
// A borderless owned window that never takes focus (so it cannot disturb typing). It is faded until the mouse comes over it or
// the keyboard starts picking a row; real window opacity, so the panels stay visible through it.
internal sealed class HintOverlay : PopupForm
{
    public sealed record Row(string Key, string Label, Action? Do = null, bool Dim = false);
    public sealed record Column(string Title, List<Row> Rows);

    public event Action<Row>? Chosen;

    private List<Column> _cols = new();
    private int _col, _idx = -1;                                   // highlighted row (keyboard or mouse)
    public bool Kbd { get; private set; }                          // highlight was set with the keyboard: releasing Ctrl confirms it
    private readonly List<(Rectangle R, int Col, int Idx)> _rects = new();

    public void ShowOver(Form owner) { if (!Visible) Show(owner); }

    public void SetContent(params Column[] cols)
    {
        _cols = cols.Where(c => c.Rows.Count > 0).ToList();
        _col = 0; _idx = 0; Kbd = false;
    }

    // Arrow keys: up/down within a column, left/right between the columns (keeping the row where possible).
    public void Pick(Keys k)
    {
        Kbd = true;
        if (_idx < 0) { _col = 0; _idx = 0; Invalidate(); return; }
        switch (k)
        {
            case Keys.Up: Step(-1); break;
            case Keys.Down: Step(1); break;
            case Keys.Left: if (_col > 0) { _col--; _idx = Math.Min(_idx, _cols[_col].Rows.Count - 1); Fix(); } break;
            case Keys.Right: if (_col < _cols.Count - 1) { _col++; _idx = Math.Min(_idx, _cols[_col].Rows.Count - 1); Fix(); } break;
        }
        Invalidate();
    }

    // a row without a key is a group heading: not selectable
    private bool Head(int c, int i) => _cols[c].Rows[i].Key.Length == 0;
    private void Step(int d)
    {
        int i = _idx + d;
        while (i >= 0 && i < _cols[_col].Rows.Count && Head(_col, i)) i += d;
        if (i >= 0 && i < _cols[_col].Rows.Count) _idx = i;
    }
    private void Fix()       // after changing column: land on a real row
    {
        int n = _cols[_col].Rows.Count;
        while (_idx < n - 1 && Head(_col, _idx)) _idx++;
        while (_idx > 0 && Head(_col, _idx)) _idx--;
    }

    public bool RunSelected()
    {
        if (_idx < 0 || _col >= _cols.Count) return false;
        Chosen?.Invoke(_cols[_col].Rows[_idx]);
        return true;
    }

    // key cap width: fits the widest key text of the column
    private int KeyW(List<Row> rows)
    {
        int w = Px(34);
        foreach (var r in rows) w = Math.Max(w, Wide(r.Key, SmallFont) + Px(14));
        return w;
    }
    private int ColW(List<Row> rows)
    {
        int w = Px(110);
        foreach (var r in rows) w = Math.Max(w, Wide(r.Label, TextFont));
        return Math.Min(w, Px(300)) + KeyW(rows) + Px(22);
    }

    // Size the card for its content and centre it in the given area of the parent (horizontally and vertically).
    // false = the card does not fit the window with some margin (then it is not shown at all)
    public bool PlaceIn(Rectangle area)
    {
        int pad = Px(16), gap = Px(22);
        int w = _cols.Sum(c => ColW(c.Rows)) + gap * Math.Max(0, _cols.Count - 1) + 2 * pad;
        int rows = _cols.Count == 0 ? 0 : _cols.Max(c => c.Rows.Count);
        var sz = new Size(Math.Min(w, area.Width - Px(16)), pad * 2 + Px(26) + rows * RowH);
        Bounds = new Rectangle(area.X + (area.Width - sz.Width) / 2, area.Y + Math.Max(Px(8), (area.Height - sz.Height) / 2), sz.Width, sz.Height);
        return w + Px(32) <= area.Width && sz.Height + Px(32) <= area.Height;
    }

    private (int Col, int Idx)? At(Point p)
    {
        foreach (var (r, c, i) in _rects) if (r.Contains(p)) return (c, i);
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var h = At(e.Location);
        Cursor = h != null ? Cursors.Hand : Cursors.Default;
        if (h is { } t && (t.Col != _col || t.Idx != _idx)) { _col = t.Col; _idx = t.Idx; Kbd = false; Invalidate(); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && At(e.Location) is { } t) Chosen?.Invoke(_cols[t.Col].Rows[t.Idx]);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; var p = Theme.P;
        DrawGround(g, Size);
        _rects.Clear();
        int pad = Px(16), gap = Px(22), x = pad;
        for (int c = 0; c < _cols.Count; c++)
        {
            int w = ColW(_cols[c].Rows);
            DrawColumn(g, p, c, x, _cols[c].Title, _cols[c].Rows, w);
            x += w + gap;
        }
    }

    private void DrawColumn(Graphics g, Palette p, int col, int x, string title, List<Row> rows, int w)
    {
        int y = Px(14);
        TextRenderer.DrawText(g, title, BoldFont, new Rectangle(x, y, w, Px(22)), p.HeaderText, Gfx.Cell);
        y += Px(26);
        const TextFormatFlags nf = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
        int kw = KeyW(rows);
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.Key.Length == 0)
            {
                TextRenderer.DrawText(g, row.Label, BoldFont, new Rectangle(x, y + Px(6), w, RowH - Px(4)), p.HeaderText, nf);
                y += RowH; continue;
            }
            var area = new Rectangle(x - Px(6), y, w + Px(6), RowH);
            _rects.Add((area, col, i));
            LightRow(g, area, picked: col == _col && i == _idx, hot: false);
            var cap = new Rectangle(x, y + Px(3), kw, RowH - Px(6));
            Gfx.FillRound(g, p.Field, cap, Px(4));
            Gfx.StrokeRound(g, p.Stroke, cap, Px(4));
            TextRenderer.DrawText(g, row.Key, SmallFont, cap, p.AccentText, nf | TextFormatFlags.HorizontalCenter);
            int tx = cap.Right + Px(10);
            TextRenderer.DrawText(g, row.Label, TextFont, new Rectangle(tx, y, Math.Max(0, x + w - tx), RowH), row.Dim ? p.Dim : p.Text, nf | TextFormatFlags.EndEllipsis);
            y += RowH;
        }
    }
}
