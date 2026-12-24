namespace Twin;

// TextEditor: behind a link to a file that is not there (Missing) stands a small exclamation mark in a circle. The "](" behind its
// words, otherwise hidden, is painted out there and keeps the room (the box knows no letter spacing); the mark is a disabled child of the box, as the
// thumbnails are. While the link's definition is seen (the cursor is there) there is none.
internal sealed partial class TextEditor
{
    private const int MarkRoom = 2;      // characters
    private readonly List<MissingMark> _missing = new();

    internal IReadOnlyList<Rectangle> MissingShown => _missing.Where(m => m.Visible).Select(m => m.Bounds).ToList();

    // Where its room begins, counted from the line's beginning.
    private static int MarkAt(MdHref h) => h.Words + h.WordsLength;

    private bool ShowsAddress(int line, int href) => line == _revealed && (_lines[line].Block != MdBlock.Table || href == _opened);

    private void PlaceMissing()
    {
        int used = 0, height = _box.ClientSize.Height;
        if (_markdown && _linesOf.Length == _box.TextLength)
            for (int n = 0; n < _lines.Count; n++)
            {
                var l = _lines[n];
                if (l.Hrefs.Length == 0 || _folds.Hidden(n)) continue;
                for (int i = 0; i < l.Hrefs.Length; i++)
                {
                    var h = l.Hrefs[i];
                    if (ShowsAddress(n, i) || !Missing(h.Address)) continue;
                    Point from = _box.PlaceOf(l.Start + MarkAt(h)), to = _box.PlaceOf(l.Start + MarkAt(h) + MarkRoom);
                    if (from.Y < -height || from.Y > 2 * height) continue;
                    int size = Zoomed(12), room = to.Y == from.Y && to.X > from.X ? to.X - from.X : Zoomed(14);      // (else: the last one before a wrap)
                    int pad = l.Block == MdBlock.Table && l.Depth > 0 ? Zoomed(Pad + (l.Depth == 3 ? Margin : 0)) : 0;
                    int row = l.Block switch { MdBlock.Heading1 => 27, MdBlock.Heading2 => 23, MdBlock.Heading3 => 19, _ => 18 };
                    if (used == _missing.Count) { var made = new MissingMark { Enabled = false, Visible = false }; _missing.Add(made); _box.Controls.Add(made); }
                    var mark = _missing[used++];
                    var place = new Rectangle(from.X + (room - size) / 2 + Px(1), from.Y + (Zoomed(row) - size) / 2 + pad, size, size);
                    if (mark.Bounds != place) mark.Bounds = place;
                    mark.Visible = true;
                }
            }
        for (int i = used; i < _missing.Count; i++) if (_missing[i].Visible) _missing[i].Visible = false;
    }

    private sealed class MissingMark : Control
    {
        public MissingMark() => SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque | ControlStyles.ResizeRedraw, true);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var p = Twin.Theme.P;
            g.Clear(p.Back);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            float s = Math.Min(Width, Height), thick = Math.Max(1f, s / 11), middle = s / 2;
            using var pen = new Pen(p.Amber, thick);
            using var ink = new SolidBrush(p.Amber);
            g.DrawEllipse(pen, thick / 2, thick / 2, s - thick, s - thick);
            float w = Math.Max(1.3f, s * 0.12f);
            g.FillRectangle(ink, middle - w / 2, s * 0.24f, w, s * 0.32f);
            g.FillEllipse(ink, middle - w * 0.6f, s * 0.66f, w * 1.2f, w * 1.2f);
        }
    }
}
