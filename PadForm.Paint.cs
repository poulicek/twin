namespace Twin;

// PadForm: what is around the text: the name and the buttons above it, the state of the file, the outline levels and the zoom below it. The buttons are one list, made anew
// whenever something changes (Refit), so that drawing, mouse and tooltips ask the same one.
internal sealed partial class PadForm
{
    // Text: words instead of an icon. On: switched on. Not Enabled: seen, but no button.
    private sealed record Button(Rectangle At, string Face, string Tip, Action Do, bool Text = false, bool On = false, bool Enabled = true, bool Foot = false);

    private readonly ToolTip _tip = new() { OwnerDraw = true, InitialDelay = 450, ReshowDelay = 150, AutoPopDelay = 8000 };
    private List<Button> _buttons = new();
    private Font? _icons, _small, _bold;
    private int _hot = -1, _fontsFor, _held = -1;
    private Rectangle _rName, _rState;
    private string _tipped = "", _state = "";

    private int Bar => Px(44);
    private int Foot => Px(28);

    private void StyleTips() => Gfx.StyleTip(_tip, () => _small ?? Font, Px);

    private void Fonts()
    {
        if (_fontsFor == DeviceDpi) return;
        _fontsFor = DeviceDpi;
        (_icons, _small, _bold) = (Ui.IconFont(Px(15)), Ui.Font(Px(12)), Ui.Font(Px(13), FontStyle.Bold));
    }

    private void Refit()
    {
        if (!IsHandleCreated || IsDisposed || _editor.IsDisposed) return;
        Fonts();
        int Wide(string s) => TextRenderer.MeasureText(s, _small, Size.Empty, TextFormatFlags.NoPadding).Width;
        var list = new List<Button>();
        int size = Px(30), top = (Bar - size) / 2, x = ClientSize.Width - Px(6);
        void Head(bool there, string glyph, string tip, Action run, bool on = false) { if (there) list.Add(new(new(x -= size + Px(2), top, size, size), glyph, tip, run, On: on)); }
        Head(true, "\uE712", "More", () => { });      // (its menu opens below it: Press)
        Head(_editor.FilePath.Length > 0, TwinWindows.InGlyph, $"Show in Twin, in its Notes ({Commands.Key(Cmd.PopOut)})", () => _ = PopIn());
        Head(_editor.Untitled, "\uE74E", "Save (Ctrl+S)", () => _ = Save());
        Head(true, "\uE721", _editor.Finds ? "Close find (Esc)" : "Find (Ctrl+F)", _editor.ToggleFind, _editor.Finds);
        Head(_editor.TagNames.Count > 0, "\uE8EC", _editor.FilterTags.Count > 0 ? "Filtered by tags (Esc clears)" : "Filter by tags", () => { }, _editor.FilterTags.Count > 0);
        _rDay = Rectangle.Empty;
        if (!_editor.Finds && DayShown is { } made)
            foreach (var s in new[] { CreatedDate.Long(made), CreatedDate.Day(made) })
            {
                int w = Wide(s) + Px(16);
                if (x - w - Px(4) < Px(16) + Px(140)) continue;      // (the name keeps the room of some words)
                list.Add(new(_rDay = new(x -= w + Px(4), top, w, size), s, DayTip, () => { }, Text: true, Enabled: DaySets));
                break;
            }
        _rName = Rectangle.FromLTRB(Px(16), top, Math.Max(Px(16), x - Px(6)), top + size);
        _editor.Head(Bar - top, new(ClientSize.Width - Px(8) - x + Px(6), size));
        _editor.Bounds = new(Px(8), top, Math.Max(0, ClientSize.Width - Px(16)), Math.Max(0, ClientSize.Height - Foot - top - Px(4)));

        // below, from the right: the zoom, the levels of lists
        int y = ClientSize.Height - Foot + Px(3), h = Foot - Px(6);
        x = ClientSize.Width - Px(8);
        void Below(string face, int w, string tip, Action run, bool text, bool on, bool enabled) => list.Add(new(new(x -= w, y, w, h), face, tip, run, text, on, enabled, true));
        int zoom = _editor.Zoom;
        Below("\uE710", h, "Zoom in (Ctrl++)", () => _editor.ZoomBy(1), false, false, zoom < ViewZoom.Most);
        Below($"{zoom}%", Wide($"{ViewZoom.Most}%") + Px(12), "Back to 100% (Ctrl+0)", () => _editor.ZoomTo(ViewZoom.Normal), true, false, zoom != ViewZoom.Normal);
        Below("\uE738", h, "Zoom out (Ctrl+−)", () => _editor.ZoomBy(-1), false, false, zoom > ViewZoom.Least);
        var levels = OutlineBar.Cells(_editor.OutlineLevels);
        if (levels.Length > 0 && x > Px(150) + levels.Length * Px(30))
        {
            x -= Px(10);
            foreach (int level in levels.Reverse())
                Below(OutlineBar.Label(level), Math.Max(h, Wide(OutlineBar.Label(level)) + Px(12)), OutlineBar.Tip(level), () => _editor.ShowLevel(level), true, level == _editor.ShownLevel, true);
        }
        _state = _editor.StatusLine;
        if (_editor.CanDiscard)
        {
            int Behind() => Px(16) + Wide(_state + "   ·   ") + Px(2);
            int w = Wide("Discard changes") + Px(12), left = Behind();
            if (left + w >= x) { _state = _editor.Status; left = Behind(); }      // (the button goes before the length)
            if (left + w < x) list.Add(new(new(left - Px(6), y, w, h), "Discard changes", "Back to the text as it was opened (Ctrl+Shift+Z)", () => { _editor.Discard(); _editor.Focus(); }, true, Foot: true));
        }
        _rState = Rectangle.FromLTRB(Px(16), y, Math.Max(Px(16), x - Px(8)), y + h);
        _buttons = list;
        Hover(PointToClient(MousePosition));
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); if (_editor != null && IsHandleCreated && WindowState != FormWindowState.Minimized) Refit(); }
    protected override void OnTheme() { base.OnTheme(); BackColor = Theme.P.Back; Refit(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        const TextFormatFlags middle = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
        var (g, p) = (e.Graphics, Theme.P);
        Fonts();
        g.Clear(p.Back);
        Gfx.Line(g, p.Stroke, Px(8), Bar - 1, ClientSize.Width - Px(8), Bar - 1);
        Gfx.Line(g, p.Stroke, Px(8), ClientSize.Height - Foot, ClientSize.Width - Px(8), ClientSize.Height - Foot);
        TextRenderer.DrawText(g, TextTitle.Of(Called), _bold, _rName, _editor.Untitled ? p.Dim : p.Text, Gfx.Cell);
        TextRenderer.DrawText(g, _state, _small, _rState, p.Dim, Gfx.Cell);
        for (int i = 0; i < _buttons.Count; i++)
        {
            var b = _buttons[i]; bool lit = i == _hot || i == _held;
            if (b.Text && b.Foot && !b.On && lit) Gfx.FillRound(g, p.Hover, b.At, Px(4));
            else Gfx.Toggle(g, b.At, Px(b.Foot ? 4 : 5), b.On, lit);
            var c = !b.Enabled ? b.Text ? p.Dim : Theme.Blend(p.Dim, p.Back, 0.55) : b.On ? p.AccentText : lit || !b.Text ? p.Text : p.Dim;
            if (b.Text) TextRenderer.DrawText(g, b.Face, _small, b.At, b.Face == "Discard changes" && !lit ? p.AccentText : c, middle);
            else Gfx.Glyph(g, b.Face, b.Foot ? _small10 ??= Ui.IconFont(Px(10)) : _icons!, b.At, c);
        }
    }
    private Font? _small10;

    private int At(Point at) => _buttons.FindIndex(b => b.Enabled && b.At.Contains(at));

    private void Hover(Point at)
    {
        int on = At(at);
        var tip = on < 0 ? "" : _buttons[on].Tip;
        if (tip != _tipped) _tip.SetToolTip(this, (_tipped = tip).Length > 0 ? tip : null);
        if (on == _hot) return;
        _hot = on;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Hover(e.Location); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover(new(-1, -1)); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && At(e.Location) is var i and >= 0) Press(i);
    }

    private void Press(int i)
    {
        _tip.Hide(this);
        var b = _buttons[i];
        var below = PointToScreen(new Point(b.At.Left, b.At.Bottom + Px(2)));
        void Menu(Action open) => MenuOpener.Lit(on => { _held = on ? i : -1; Invalidate(); }, open);
        if (b.Face == "\uE712") Menu(() => ShowMenu(below));
        else if (b.Face == "\uE8EC") Menu(() => _editor.ShowTagMenu(below));
        else if (b.At == _rDay) PickDay(i, below);
        else b.Do();
        if (!IsDisposed) Refit();
    }
}
