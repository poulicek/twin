namespace Twin;

// Suggestion list under the inline name editor of a new item: the remembered names with variables, then icon, type name, extension. Never takes focus (the editor keeps typing);
// the pane drives the highlight with Up / Down, a click picks a row. The last line is a hint, or the name the variables give.
internal sealed class NewPopup : SuggestPopup
{
    private List<NewChoice> _items = new();
    private int _sel;
    private string _note = "";
    private bool _bad;

    protected override int Rows => _items.Count;
    protected override bool Remembered(int row) => _items[row].Pattern != null;
    protected override int TopOf(int row) => base.TopOf(row) + (Pats > 0 && row >= Pats ? Gap : 0);
    private int Pats => _items.Count(c => c.Pattern != null) is var n && n < _items.Count ? n : 0;      // the remembered names, set apart by a line
    private int Gap => Pats > 0 ? Px(9) : 0;

    public void SetItems(List<NewChoice> items, int sel) { _items = items; _sel = sel; Renew(); }

    public void SetNote(string note, bool bad) { if (note == _note && bad == _bad) return; _note = note; _bad = bad; Invalidate(); }

    // Sized for its rows and placed under (or, when there is no room, above) the editor.
    public void PlaceAt(Rectangle editScreen, int minWidth)
    {
        int w = minWidth;
        foreach (var c in _items)
            w = Math.Max(w, Px(44) + Wide(c.Label, TextFont) + Px(70));
        w = Math.Max(w, Px(28) + Wide(_note, SmallFont));
        int h = _items.Count * RowH + Gap + Px(12) + (_note.Length > 0 ? Px(32) : 0);
        PlaceBy(editScreen, Math.Min(w, Screen.FromRectangle(editScreen).WorkingArea.Width - Px(20)), h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; var p = Theme.P;
        DrawGround(g, Size);
        const TextFormatFlags nf = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
        for (int i = 0; i < _items.Count; i++)
        {
            var c = _items[i];
            if (i == Pats && i > 0) Gfx.Line(g, p.Stroke, Px(10), TopOf(i) - Gap + Gap / 2, Width - Px(10), TopOf(i) - Gap + Gap / 2);
            var row = DrawRow(g, i, i == _sel);
            if (c.Icon != null) g.DrawImage(c.Icon, new Rectangle(row.X + Px(8), row.Y + (RowH - Px(16)) / 2, Px(16), Px(16)));
            TextRenderer.DrawText(g, c.Label, TextFont, new Rectangle(row.X + Px(34), row.Y, row.Width - Px(34) - Px(60), RowH), p.Text, nf | TextFormatFlags.EndEllipsis);
            DrawCross(g, i, i == _sel);
            if (c.Pattern == null && c.Ext.Length > 0)
                TextRenderer.DrawText(g, "." + c.Ext, SmallFont, new Rectangle(row.Right - Px(64), row.Y, Px(56), RowH), p.Dim, nf | TextFormatFlags.Right);
        }
        if (_note.Length == 0) return;
        int y = TopOf(_items.Count);
        Gfx.Line(g, p.Stroke, Px(10), y + Px(2), Width - Px(10), y + Px(2));
        TextRenderer.DrawText(g, _note, SmallFont, new Rectangle(Px(14), y + Px(6), Width - Px(28), Px(24)), _bad ? Color.FromArgb(0xE5, 0x6B, 0x6B) : p.Dim, nf | TextFormatFlags.EndEllipsis);
    }
}
