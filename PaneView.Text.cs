namespace Twin;

// PaneView: the F3 view of a text or Markdown file (what is read and what the lines are: TextPreview). It is drawn here, in the picture's place; the file
// is read on a pool thread. The wheel and PageUp / PageDown scroll it.
internal sealed partial class PaneView
{
    private Font _mono = null!, _head1 = null!, _head2 = null!, _head3 = null!;
    private string _textKey = "";                      // the file the viewer shows as text ("" = it shows no text)
    private TextDoc? _doc;                             // null while it is being read
    private bool _markdown;
    private int _textY, _textMax, _textPage;           // scrolled down by, at most, and the height that is seen (pixels)
    private (TextDoc Doc, int Width, int Dpi) _laidFor;
    private int[] _tops = Array.Empty<int>();          // where each line begins; one more for the end

    private const TextFormatFlags Prose = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.PreserveGraphicsClipping;

    private void TextMetrics(float s)
    {
        _mono = new Font("Consolas", 13f * s, GraphicsUnit.Pixel);
        _head1 = Ui.Font(20f * s, FontStyle.Bold); _head2 = Ui.Font(17f * s, FontStyle.Bold); _head3 = Ui.Font(14f * s, FontStyle.Bold);
        _laidFor = default;
    }

    private void DropText() { _textKey = ""; _doc = null; _laidFor = default; _tops = Array.Empty<int>(); _textY = 0; }

    private void ReadText(Entry it, string path)
    {
        string key = path + "|" + it.Time.Ticks + "|" + it.Size;
        if (key == _textKey) return;
        if (!_textKey.StartsWith(path + "|", StringComparison.Ordinal)) _textY = 0;      // (a file that was saved again stays where it was scrolled to)
        _textKey = key; _doc = null; _markdown = TextPreview.IsMarkdown(it);
        bool markdown = _markdown;
        Task.Run(() => TextPreview.Load(path, markdown)).ContinueWith(t =>
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() => { if (key != _textKey) return; _doc = t.IsCompletedSuccessfully ? t.Result : new TextDoc([], Note: t.Exception!.GetBaseException().Message); Invalidate(); });
        });
    }

    // Scrolls the text shown here; false when none is.
    private bool ScrollText(int by)
    {
        if (_textKey.Length == 0) return false;
        int to = Math.Clamp(_textY + by, 0, _textMax);
        if (to != _textY) { _textY = to; Invalidate(); }
        return true;
    }

    private void DrawTextFile(Graphics g, Palette p, Entry it, string path, Rectangle room)
    {
        ReadText(it, path);
        string caption = it.Name;
        if (_doc is { Note.Length: 0 } d) caption += d.Cut ? "   ·   the beginning only" : $"   ·   {d.Lines.Count} {(d.Lines.Count == 1 ? "line" : "lines")}";
        TextRenderer.DrawText(g, caption, _small, Rectangle.Inflate(room, -Px(12), 0), p.Dim, Gfx.Cell | TextFormatFlags.HorizontalCenter);

        var area = new Rectangle(Px(16), Px(12), Width - Px(32) - _btn, room.Y - Px(16));
        _textPage = area.Height; _textMax = 0;
        if (area.Width <= Px(40) || area.Height <= 0) return;
        if (_doc is not { } doc) return;
        if (doc.Note.Length > 0) { TextRenderer.DrawText(g, doc.Note, _font, new Rectangle(Px(8), Px(8), Width - Px(16), room.Y - Px(16)), p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix); return; }

        if (_laidFor != (doc, area.Width, DeviceDpi)) Lay(g, doc, area.Width);
        _textMax = Math.Max(0, _tops[^1] - area.Height);
        _textY = Math.Min(_textY, _textMax);

        var state = g.Save();
        g.SetClip(area, System.Drawing.Drawing2D.CombineMode.Intersect);
        int first = Array.BinarySearch(_tops, _textY);
        if (first < 0) first = ~first - 1;
        for (int i = Math.Max(0, first); i < doc.Lines.Count && _tops[i] - _textY < area.Height; i++)
            DrawLine(g, p, doc.Lines[i], new Rectangle(area.X, area.Y + _tops[i] - _textY, area.Width, _tops[i + 1] - _tops[i]));
        g.Restore(state);

        if (_textMax == 0) return;      // where in the text: a thin bar at the right edge, below the ×
        int top = Px(10) + _btn + Px(6), track = room.Y - Px(6) - top;
        int h = Math.Max(Px(24), (int)((long)track * area.Height / _tops[^1]));
        if (track > h) Gfx.FillRound(g, p.Thumb, new Rectangle(Width - Px(10), top + (int)((long)(track - h) * _textY / _textMax), Px(4), h), Px(2));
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

    private void Lay(Graphics g, TextDoc doc, int width)
    {
        _laidFor = (doc, width, DeviceDpi);
        _tops = new int[doc.Lines.Count + 1];
        // (one line: never measured with the wrapping flags, a width of nothing would make two of it)
        int One(Font f) => TextRenderer.MeasureText(g, "Xg", f, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height;
        int y = 0;
        for (int i = 0; i < doc.Lines.Count; i++)
        {
            _tops[i] = y;
            var l = doc.Lines[i];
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
