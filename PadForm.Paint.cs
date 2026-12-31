namespace Twin;

// PadForm: what is around the text: the name and the buttons above it, the state of the file (StateLine), the outline levels (LevelBar) and the zoom (ZoomBar) below it. The buttons are one list, made anew
// whenever something changes (Refit), so that drawing, mouse and tooltips ask the same one.
internal sealed partial class PadForm
{
    // Do: with its place in the list and the point below it, for what opens there. Text: words instead of an icon. On: switched on. Not Enabled: seen, but no button.
    private sealed record Button(Rectangle At, string Face, string Tip, Action<int, Point> Do, bool Text = false, bool On = false, bool Enabled = true);

    private readonly ToolTip _tip = new() { OwnerDraw = true, InitialDelay = 450, ReshowDelay = 150, AutoPopDelay = 8000 };
    private List<Button> _buttons = new();
    private Font? _icons, _marks, _small, _bold;
    private int _hot = -1, _fontsFor, _held = -1;
    private Rectangle _rName;
    private string _tipped = "";

    private LevelBar? _levelBar;
    private ZoomBar? _zoomBar;
    private StateLine? _stateLine;
    private LevelBar Levels => _levelBar ??= new(v => Px(v), () => _editor);
    private ZoomBar ZoomButtons => _zoomBar ??= new(v => Px(v), () => _editor.Zoom);
    private StateLine State => _stateLine ??= new(v => Px(v), () => _editor);

    private int Bar => Px(_note ? PadNote.Head : 44);
    private int Foot => Px(28);

    private void StyleTips() => Gfx.StyleTip(_tip, () => _small ?? Font, Px);

    private void Fonts()
    {
        if (_fontsFor == DeviceDpi) return;
        _fontsFor = DeviceDpi;
        (_icons, _marks, _small, _bold) = (Ui.IconFont(Px(15)), Ui.IconFont(Px(10)), Ui.Font(Px(12)), Ui.Font(Px(13), FontStyle.Bold));
    }

    private void Refit()
    {
        if (!IsHandleCreated || IsDisposed || _editor.IsDisposed) return;
        Fonts();
        if (_note) { FitNote(); Hover(PointToClient(MousePosition)); Invalidate(); return; }
        int Wide(string s) => TextRenderer.MeasureText(s, _small, Size.Empty, TextFormatFlags.NoPadding).Width;
        var list = new List<Button>();
        int size = Px(30), top = (Bar - size) / 2, x = ClientSize.Width - Px(6);
        void Head(bool there, string glyph, string tip, Action<int, Point> run, bool on = false) { if (there) list.Add(new(new(x -= size + Px(2), top, size, size), glyph, tip, run, On: on)); }
        Head(true, "\uE712", "More", (i, below) => Lit(i, () => ShowMenu(below)));
        Head(_editor.FilePath.Length > 0, TwinWindows.InGlyph, $"Show in Twin, in its Notes ({Commands.Key(Cmd.PopOut)})", (_, _) => _ = PopIn());
        Head(true, "\uE718", "On top of other windows, as a sticky note (Ctrl+T)", (_, _) => Pin(true));
        Head(_editor.Untitled, "\uE74E", "Save (Ctrl+S)", (_, _) => _ = Save());
        Head(true, "\uE721", _editor.Finds ? "Close find (Esc)" : "Find (Ctrl+F)", (_, _) => _editor.ToggleFind(), _editor.Finds);
        Head(_editor.TagNames.Count > 0, "\uE8EC", _editor.TagTip, (i, below) => Lit(i, () => _editor.ShowTagMenu(below)), _editor.FilterTags.Count > 0);
        if (!_editor.Finds && DayShown is { } made && CreatedDate.Fit(made, x - Px(4) - Px(16) - Px(140), s => Wide(s) + Px(16)) is var (said, room))      // (the name keeps the room of some words)
            list.Add(new(new(x -= room + Px(4), top, room, size), said, DayTip, PickDay, Text: true, Enabled: DaySets));
        _rName = Rectangle.FromLTRB(Px(16), top, Math.Max(Px(16), x - Px(6)), top + size);
        _editor.Head(Bar - top, new(ClientSize.Width - Px(8) - x + Px(6), size));
        _editor.Bounds = new(Px(8), top, Math.Max(0, ClientSize.Width - Px(16)), Math.Max(0, ClientSize.Height - Foot - top - Px(4)));

        // below, from the right: the zoom, the levels of lists; the state has the rest
        State.Place(Levels.Place(ZoomButtons.Place(new(0, ClientSize.Height - Foot, ClientSize.Width, Foot), Wide), Wide), Wide);
        _buttons = list;
        Hover(PointToClient(MousePosition));
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); if (_editor != null && IsHandleCreated && WindowState != FormWindowState.Minimized) Refit(); }
    protected override void OnTheme() { base.OnTheme(); BackColor = Theme.P.Back; if (_note && IsHandleCreated) Theme.EdgeOf(Handle, PadNote.Edge(Theme.Dark)); Refit(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        const TextFormatFlags middle = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
        var (g, p) = (e.Graphics, Theme.P);
        Fonts();
        if (_note) { DrawNote(g); return; }
        g.Clear(p.Back);
        Gfx.Line(g, p.Stroke, Px(8), Bar - 1, ClientSize.Width - Px(8), Bar - 1);
        Gfx.Line(g, p.Stroke, Px(8), ClientSize.Height - Foot, ClientSize.Width - Px(8), ClientSize.Height - Foot);
        TextRenderer.DrawText(g, TextTitle.Of(Called), _bold, _rName, _editor.Untitled ? p.Dim : p.Text, Gfx.Cell);
        State.Draw(g, p, _small!); Levels.Draw(g, p, _small!); ZoomButtons.Draw(g, p, _small!, _marks!, active: true);
        for (int i = 0; i < _buttons.Count; i++)
        {
            var b = _buttons[i]; bool lit = i == _hot || i == _held;
            Gfx.Toggle(g, b.At, Px(5), b.On, lit);
            if (b.Text) TextRenderer.DrawText(g, b.Face, _small, b.At, lit ? p.Text : p.Dim, middle);
            else Gfx.Glyph(g, b.Face, _icons!, b.At, b.On ? p.AccentText : p.Text);
        }
    }

    private int At(Point at) => _buttons.FindIndex(b => b.Enabled && b.At.Contains(at));

    private void Hover(Point at)
    {
        int on = At(at);
        var tip = on >= 0 ? _buttons[on].Tip : _note ? "" : State.Over(at) ? StateLine.Tip : Levels.Tip(at) + ZoomButtons.Tip(at, keys: true);
        if (tip != _tipped) _tip.SetToolTip(this, (_tipped = tip).Length > 0 ? tip : null);
        if (!(!_note && Levels.Hover(at) | ZoomButtons.Hover(at) | State.Hover(at)) & on == _hot) return;
        _hot = on;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_note && Levels.Dragged && e.Button == MouseButtons.Left) { Levels.Drag(e.Location); Invalidate(); }
        else { Levels.Release(); Hover(e.Location); }
    }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Levels.Release(); Hover(e.Location); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); if (!_note && Levels.Wheel(e.Location, e.Delta)) Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover(new(-1, -1)); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (At(e.Location) is var i and >= 0) Press(i);
        else if (_note) return;
        else if (ZoomButtons.Press(e.Location) is { } to) { _tip.Hide(this); _editor.ZoomTo(to); Refit(); }
        else if (State.Press(e.Location)) { _tip.Hide(this); Refit(); }
        else if (Levels.Press(e.Location)) { _tip.Hide(this); Invalidate(); }
    }

    private void Press(int i)
    {
        _tip.Hide(this);
        var b = _buttons[i];
        var below = PointToScreen(new Point(b.At.Left, b.At.Bottom + Px(2)));
        b.Do(i, below);
        if (!IsDisposed) Refit();
    }

    private void Lit(int i, Action open) => MenuOpener.Lit(on => { _held = on ? i : -1; Invalidate(); }, open);
}
