namespace Twin;

// Under the inline rename editor: variable suggestions (while a "[" is open), a preview of the new names, or a short hint.
// Never takes focus; the pane drives it. A click on a suggestion applies it.
internal sealed class RenamePopup : SuggestPopup
{
    public sealed record Prev(string Old, string New, bool Bad);

    private List<RenameMask.Var> _sugg = new();
    private List<Prev> _prev = new();
    private int _sel = -1, _more;
    private string _hint = "";
    private List<string> _pats = new();      // remembered names, when no variable list is open
    private int _patSel = -1;
    private bool _compact;      // narrower than usual: the old names of the preview keep a third of the width
    public List<string>? Glyphs;      // an icon (Segoe Fluent glyph) before each remembered row, "" = none
    public int Fixed;      // the first rows are not remembered names: no × (the address bar's preset)

    protected override int Rows => _pats.Count > 0 ? _pats.Count : _sugg.Count;
    protected override bool Remembered(int row) => _pats.Count > 0 && row >= Fixed;
    private int PrevH => Px(24);

    // What an editing session offers under its field (on the screen).
    public void Offer(EditSession.Display v, Rectangle field, int minWidth)
    {
        SetState(v.Vars.ToList(), v.VarSel, v.Preview.Select(p => new Prev(p.Old, p.New, p.Bad)).ToList(), v.More, v.Hint.Length > 0 ? v.Hint : v.Note, v.Pats.ToList(), v.PatSel);
        PlaceAt(field, minWidth);
    }

    public void SetState(List<RenameMask.Var> sugg, int sel, List<Prev> prev, int more, string hint, List<string>? pats = null, int patSel = -1)
    {
        _sugg = sugg; _sel = sel; _prev = prev; _more = more; _hint = hint; _pats = pats ?? new(); _patSel = patSel;
        Renew();
    }

    private bool HasGlyphs => Glyphs != null && Glyphs.Any(g => g.Length > 0);

    private int ContentHeight()
    {
        int h = Px(12);
        h += Rows * RowH;
        if (Rows > 0 && (_prev.Count > 0 || _hint.Length > 0)) h += Px(8);
        h += _prev.Count * PrevH + (_more > 0 ? PrevH : 0);
        if (_prev.Count == 0 && _hint.Length > 0) h += PrevH;
        return h;
    }

    // maxWidth: the room there is (the lines are shortened with "…"; the old names then get less, the new ones more)
    public void PlaceAt(Rectangle editScreen, int minWidth, int maxWidth = int.MaxValue)
    {
        int w = minWidth;
        foreach (var t in _pats) w = Math.Max(w, Px(60) + (HasGlyphs ? Px(26) : 0) + Wide(t, TextFont));
        foreach (var v in _sugg) w = Math.Max(w, Px(150) + Wide(v.Desc, TextFont));
        int oldW = OldColumnWidth();
        foreach (var p in _prev) w = Math.Max(w, Px(70) + oldW + Wide(p.New, TextFont));
        var wa = Screen.FromRectangle(editScreen).WorkingArea;
        w = Math.Min(w, Math.Max(Math.Min(maxWidth, wa.Width - Px(20)), Px(120)));
        _compact = w < Px(380);
        PlaceBy(editScreen, w, ContentHeight());
    }

    // the old names share one column so the arrows and the new names line up
    private int OldColumnWidth()
    {
        int w = 0;
        foreach (var p in _prev) w = Math.Max(w, Wide(p.Old, TextFont));
        return Math.Min(w + Px(2), Px(320));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; var p = Theme.P;
        DrawGround(g, Size);
        const TextFormatFlags nf = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        for (int i = 0; i < _pats.Count; i++)
        {
            var row = DrawRow(g, i, i == _patSel);
            int tx = Px(10);
            if (HasGlyphs)
            {
                if (i < Glyphs!.Count && Glyphs[i].Length > 0) Gfx.Glyph(g, Glyphs[i], IconFont, new Rectangle(row.X + Px(6), row.Y, Px(22), RowH), p.AccentText);
                tx += Px(26);
            }
            TextRenderer.DrawText(g, _pats[i], TextFont, new Rectangle(row.X + tx, row.Y, row.Width - tx - Px(40), RowH), p.Text, nf);
            DrawCross(g, i, i == _patSel);
        }
        for (int i = 0; _pats.Count == 0 && i < _sugg.Count; i++)
        {
            var row = DrawRow(g, i, i == _sel);
            TextRenderer.DrawText(g, _sugg[i].Token, SmallFont, new Rectangle(row.X + Px(10), row.Y, Px(110), RowH), p.AccentText, nf);
            TextRenderer.DrawText(g, _sugg[i].Desc, TextFont, new Rectangle(row.X + Px(124), row.Y, row.Width - Px(134), RowH), p.Text, nf);
        }
        int y = TopOf(Rows);
        if (Rows > 0 && (_prev.Count > 0 || _hint.Length > 0))
        {
            Gfx.Line(g, p.Stroke, Px(10), y + Px(2), Width - Px(10), y + Px(2));
            y += Px(8);
        }
        var bad = Color.FromArgb(0xE5, 0x6B, 0x6B);
        int colW = Math.Min(OldColumnWidth(), _compact ? Width / 3 - Px(14) : Width / 2 - Px(20));
        foreach (var pr in _prev)
        {
            TextRenderer.DrawText(g, pr.Old, TextFont, new Rectangle(Px(14), y, colW, PrevH), p.Dim, nf);
            int ax = Px(14) + colW + Px(6);
            TextRenderer.DrawText(g, "\u2192", TextFont, new Rectangle(ax, y, Px(20), PrevH), p.Dim, nf);
            TextRenderer.DrawText(g, pr.New.Length == 0 ? "(empty)" : pr.New, TextFont, new Rectangle(ax + Px(24), y, Width - ax - Px(34), PrevH), pr.Bad ? bad : p.Text, nf);
            y += PrevH;
        }
        if (_more > 0) { TextRenderer.DrawText(g, $"\u2026 and {_more} more", SmallFont, new Rectangle(Px(14), y, Width - Px(28), PrevH), p.Dim, nf); y += PrevH; }
        if (_prev.Count == 0 && _hint.Length > 0) TextRenderer.DrawText(g, _hint, SmallFont, new Rectangle(Px(14), y, Width - Px(28), PrevH), p.Dim, nf);
    }
}
