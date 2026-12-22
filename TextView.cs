namespace Twin;

// A text or Markdown file shown: reads it on a pool thread (TextFile), draws its lines (TextLines) and scrolls them. A control on its own: it knows nothing
// about panels, so a panel (F3, PaneView.Full) or a window can hold it. It never takes the focus: its host passes the keys on (Page, ToEnd).
// Read only; an editor would be another control in the same place, over TextFile. Tests: tests/TextViewTests.cs.
internal sealed class TextView : Control
{
    public const int MaxLines = 2000;

    private string _key = "", _path = "";
    private TextFile? _file;                           // null while it is being read
    private IReadOnlyList<TextLine> _lines = Array.Empty<TextLine>();
    private bool _markdown, _cut;
    private int _y, _max;                              // scrolled down by, and at most (pixels)
    private Font _font = null!, _mono = null!, _head1 = null!, _head2 = null!, _head3 = null!;
    private int _dpi, _laidWidth = -1;                 // what the fonts and the layout were made for
    private int[] _tops = { 0 };                       // where each line begins; one more for the end

    public event Action? Loaded;                       // Info may have changed
    public string Info { get; private set; } = "";      // about what is shown: "12 lines"
    internal int Offset => _y;

    private const TextFormatFlags Prose = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.PreserveGraphicsClipping;

    public TextView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Theme.Changed += Invalidate;
    }

    protected override void Dispose(bool disposing) { if (disposing) Theme.Changed -= Invalidate; base.Dispose(disposing); }

    // Shows the file; nothing happens while `version` (e.g. its time and size) is the one shown. The same file read anew stays where it was scrolled to.
    public async Task Open(string path, string version = "")
    {
        string key = path + "|" + version;
        if (key == _key) return;
        if (path != _path) _y = 0;
        _key = key; _path = path; _file = null; _lines = Array.Empty<TextLine>(); Info = ""; _laidWidth = -1;
        Invalidate();
        bool markdown = TextFile.IsMarkdown(path);
        var (file, lines) = await Task.Run(() => { var f = TextFile.Load(path); return (f, f.Note.Length > 0 ? new List<TextLine>() : TextLines.Of(f.Text, markdown)); });
        if (key != _key || IsDisposed) return;      // (another file was asked for meanwhile)
        _markdown = markdown; _cut = file.Cut || lines.Count > MaxLines;
        if (lines.Count > MaxLines) lines.RemoveRange(MaxLines, lines.Count - MaxLines);
        _file = file; _lines = lines; _laidWidth = -1;
        Info = file.Note.Length > 0 ? "" : _cut ? "the beginning only" : $"{lines.Count} {(lines.Count == 1 ? "line" : "lines")}";
        Invalidate(); Loaded?.Invoke();
    }

    public void Clear() { _key = _path = Info = ""; _file = null; _lines = Array.Empty<TextLine>(); _y = _max = 0; _laidWidth = -1; }

    // ---- scrolling ----
    public void ScrollBy(int px)
    {
        int to = Math.Clamp(_y + px, 0, _max);
        if (to != _y) { _y = to; Invalidate(); }
    }
    public void Page(int by) => ScrollBy(by * Math.Max(1, Height - Px(8)));
    public void ToEnd(bool end) => ScrollBy(end ? _max : -_max);
    public void Wheel(int delta)
    {
        int lines = SystemInformation.MouseWheelScrollLines is var n && n > 0 ? n : 3;
        ScrollBy(-delta * lines * Px(18) / 120);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e is HandledMouseEventArgs h) h.Handled = true;      // (else the host gets it too)
        Wheel(e.Delta);
    }

    // ---- drawing ----
    private int Px(float v) => (int)Math.Round(v * DeviceDpi / 96f);

    private void Fonts()
    {
        if (_dpi == DeviceDpi) return;
        _dpi = DeviceDpi; _laidWidth = -1;
        float s = _dpi / 96f;
        _font = Ui.Font(13f * s); _mono = new Font("Consolas", 13f * s, GraphicsUnit.Pixel);
        _head1 = Ui.Font(20f * s, FontStyle.Bold); _head2 = Ui.Font(17f * s, FontStyle.Bold); _head3 = Ui.Font(14f * s, FontStyle.Bold);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; var p = Theme.P;
        g.Clear(p.Back);
        Fonts();
        _max = 0;
        var area = new Rectangle(Px(8), Px(4), Width - Px(8) - SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi), Height - Px(8));      // (as wide as the editor's text, so that lines break alike)
        if (_file is not { } file || area.Width <= Px(40) || area.Height <= 0) return;
        if ((file.Note.Length > 0 ? file.Note : _lines.Count == 0 ? "Empty file" : "") is { Length: > 0 } note)
        {
            TextRenderer.DrawText(g, note, _font, ClientRectangle, p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }

        if (_laidWidth != area.Width) Lay(g, area.Width);
        _max = Math.Max(0, _tops[^1] - area.Height);
        _y = Math.Min(_y, _max);

        var state = g.Save();
        g.SetClip(area, System.Drawing.Drawing2D.CombineMode.Intersect);
        int first = Array.BinarySearch(_tops, _y);
        if (first < 0) first = ~first - 1;
        for (int i = Math.Max(0, first); i < _lines.Count && _tops[i] - _y < area.Height; i++)
            DrawLine(g, p, _lines[i], new Rectangle(area.X, area.Y + _tops[i] - _y, area.Width, _tops[i + 1] - _tops[i]));
        g.Restore(state);

        if (_max == 0) return;      // where in the text: a thin bar at the right edge
        int track = Height - Px(8);
        int h = Math.Max(Px(24), (int)((long)track * area.Height / _tops[^1]));
        if (track > h) Gfx.FillRound(g, p.Thumb, new Rectangle(Width - Px(6), Px(4) + (int)((long)(track - h) * _y / _max), Px(4), h), Px(2));
    }

    // The font of a line and the room left of its words and above it.
    private (Font Font, int Left, int Above) LookOf(TextLine l) => l.Style switch
    {
        TextStyle.Heading1 => (_head1, 0, Px(10)),
        TextStyle.Heading2 => (_head2, 0, Px(8)),
        TextStyle.Heading3 => (_head3, 0, Px(6)),
        TextStyle.Item => (_font, Px(24) + l.Indent * Px(20), Px(2)),
        TextStyle.Quote => (_font, Px(14), 0),
        TextStyle.Code => (_mono, _markdown ? Px(8) : 0, 0),
        _ => (_markdown ? _font : _mono, 0, 0),
    };

    private void Lay(Graphics g, int width)
    {
        _laidWidth = width;
        _tops = new int[_lines.Count + 1];
        // (one line: never measured with the wrapping flags, a width of nothing would make two of it)
        int One(Font f) => TextRenderer.MeasureText(g, "Xg", f, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height;
        int y = 0;
        for (int i = 0; i < _lines.Count; i++)
        {
            _tops[i] = y;
            var l = _lines[i];
            var (font, left, above) = LookOf(l);
            if (l.Style == TextStyle.Rule) y += Px(14);
            else if (l.Text.Length == 0) y += l.Style == TextStyle.Text && _markdown ? Px(8) : One(font);
            else y += above + TextRenderer.MeasureText(g, l.Text, font, new Size(Math.Max(1, width - left), int.MaxValue), Prose).Height;
        }
        _tops[^1] = y;
    }

    private void DrawLine(Graphics g, Palette p, TextLine l, Rectangle r)
    {
        var (font, left, above) = LookOf(l);
        if (l.Style == TextStyle.Rule) { Gfx.Line(g, p.Stroke, r.X, r.Y + r.Height / 2, r.Right, r.Y + r.Height / 2); return; }
        if (l.Style == TextStyle.Code && _markdown) using (var b = new SolidBrush(Theme.Blend(p.Back, p.Text, 0.06))) g.FillRectangle(b, r);
        if (l.Style == TextStyle.Quote) using (var b = new SolidBrush(Theme.Blend(p.Stroke, p.Text, 0.14))) g.FillRectangle(b, r.X, r.Y, Px(3), r.Height);
        var at = new Rectangle(r.X + left, r.Y + above, Math.Max(1, r.Width - left), r.Height - above);
        if (l.Mark.Length > 0) TextRenderer.DrawText(g, l.Mark, font, new Point(r.X + left - Px(20), at.Y), p.Dim, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
        TextRenderer.DrawText(g, l.Text, font, at, l.Style == TextStyle.Quote ? p.Dim : p.Text, Prose);
    }
}
