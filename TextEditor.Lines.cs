using static Twin.MarkdownLayout;

namespace Twin;

// TextEditor: the lines that are no text (TextEditor.Look hides the marks they stand on): dividers, the grid of a table and the lines that join the items of a list.
internal sealed partial class TextEditor
{
    private ListLayer? _list;
    private List<MdLink> _links = new();      // of the lines _linksOf
    private List<int> _parents = new();       // and the items there that can be folded
    private HashSet<int> _branches = new();   // and those with something nested in them
    private List<MdLine>? _linksOf;
    private (List<MdLine> Lines, int Zoom, Color Back, bool Plused, Point First, Point Last)? _listStands;      // what the layer was made for (null: to be made anew)
    private (int First, int Last) _listEnds;      // the lines of its first and last item

    // The lines that are no text: over the hidden marks of each divider, the grid of each table and the lines of a list. They are children of the box, so
    // that the box never paints over them (no blinking): one for each divider and grid line, one for all the list's lines together (moving many child
    // windows made scrolling stutter).
    private void PlaceRules()
    {
        var wanted = new List<(Rectangle At, Color Color)>();
        if (_markdown)
        {
            var faint = Theme.Blend(Theme.P.Back, Theme.P.Text, 0.12);
            var grid = Theme.Blend(Theme.P.Back, Theme.P.Text, 0.22);
            int thin = Math.Max(1, Px(1)), length = _box.TextLength;
            int width = _box.Width - SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi) - Px(4);
            foreach (var at in _rules.Where(a => a < length))
            {
                var p = _box.PlaceOf(at);
                if (p.Y > -Zoomed(30) && p.Y < _box.ClientSize.Height) wanted.Add((new(p.X, p.Y + Zoomed(9), Math.Max(0, width - p.X), thin), faint));
            }
            for (int n = 0; n < _lines.Count; n++)
            {
                var l = _lines[n];
                if (l.Block != MdBlock.Table || l.Depth == 0 || l.Depth == 2 || l.Start + l.Text.Length > length || Hidden(n)) continue;
                var top = _box.PlaceOf(l.Start);
                if (top.Y > _box.ClientSize.Height) break;
                // the first row reaches down over the hidden rule line to the second: one line between them, as between any two rows
                int next = RowUnder(_lines, n);
                while (next < _lines.Count && Hidden(next) && _lines[next].InTable) next++;
                bool more = next < _lines.Count && _lines[next].Start <= length;
                // under the table's last row
                bool last = EndsTable(_lines, next);
                // A position is the top of a row with its padding. The box puts the room of the line spacing under the words: the grid sits a little higher, so
                // that they stand in the middle of their cells.
                int margin = l.Depth == 3 ? Zoomed(TableMargin) : 0;
                int above = top.Y + margin - Zoomed(2);
                // (the next line's top; a table that ends the text ends where the text does, however many rows its last one has)
                int under = (more ? _box.PlaceOf(_lines[next].Start).Y : _box.Whole - _box.ScrollAt.Y) - Zoomed(last ? TableMargin + 2 + Space(more ? next - 1 : _lines.Count - 1) : 2);
                if (under < 0) continue;
                var bars = l.Runs.Where(r => r.Look == MdLook.Bar).Select(r => l.Start + r.Start).ToList();
                if (bars.Count < 2) continue;
                int half = (_box.PlaceOf(bars[0] + 1).X - _box.PlaceOf(bars[0]).X) / 2;
                var across = bars.Select(b => _box.PlaceOf(b).X + half - Zoomed(CellLeft)).ToList();
                foreach (var x in across) wanted.Add((new(x, above, thin, under - above), grid));
                wanted.Add((new(across[0], above, across[^1] - across[0] + thin, thin), grid));
                if (last) wanted.Add((new(across[0], under, across[^1] - across[0] + thin, thin), grid));
            }
        }
        PlaceList();
        PlaceThumbs();
        PlaceMissing();
        PlacePluses();
        while (_box.Controls.Count - (_list == null ? 0 : 1) - _views.Count - _missing.Count - _pluses.Count < wanted.Count) _box.Controls.Add(new Control { Enabled = false });
        int n0 = 0;
        foreach (Control line in _box.Controls)
        {
            if (line == _list || line is ThumbView or MissingMark or PlusMark) continue;
            int i = n0++;
            if (i >= wanted.Count) { line.Visible = false; continue; }
            if (line.BackColor != wanted[i].Color) line.BackColor = wanted[i].Color;
            if (line.Bounds != wanted[i].At) line.Bounds = wanted[i].At;
            line.Visible = true;
        }
    }

    // The layer of the lists' lines reaches two screens above and below what is seen, and the box takes it along when it scrolls: as long as it covers
    // the view nothing of it changes, so that scrolling stays smooth.
    private void PlaceList()
    {
        var view = _box.ClientSize;
        // (sized in big steps: while the window is being resized the layer and its shape mostly stay as they are)
        static int Up(int n) => (n + SizeStep - 1) / SizeStep * SizeStep;
        int margin = 2 * Up(view.Height), top = _list?.Top ?? 0;
        var size = new Size(Up(view.Width), Up(view.Height) + 2 * margin);
        if (_list == null || _list.Size != size || top > 0 || top + size.Height < view.Height) top = -margin;
        // only scrolled: its first and last item still stand where they did in it, and so does all between them (what restyles the text says so)
        (List<MdLine>, int, Color, bool, Point, Point)? Stands()
        {
            if (!InStep || _listEnds.Last >= _lines.Count) return null;
            Point In(int n) { var p = _box.PlaceOf(_lines[n].Start); return new(p.X, p.Y - top); }
            return (_lines, Zoom, Theme.P.Back, Plused, In(_listEnds.First), In(_listEnds.Last));
        }
        if (_list?.Top == top && _listStands != null && _listStands == Stands()) return;
        var area = new Rectangle(new Point(0, top), size);
        var parts = _markdown ? ListLines(area) : new();
        if (_list == null && parts.Count > 0) _box.Controls.Add(_list = new ListLayer { Enabled = false });
        _list?.Set(parts, Theme.Blend(Theme.P.Back, Theme.P.Text, 0.11), area);
        _listStands = _markdown && parts.Count > 0 ? Stands() : null;
    }

    private const int SizeStep = 400;

    // The lines from item to item of a list within `area`, counted from its corner: straight down to the next one of the level, down and round a corner to
    // the first one under an item. Past what is under an item the line to the next one is dotted. And the arrows of the items that can be folded.
    private List<(Rectangle At, Piece What, bool Lit)> ListLines(Rectangle area)
    {
        var parts = new List<(Rectangle At, Piece What, bool Lit)>();
        if (!InStep) return parts;
        if (_linksOf != _lines) (_linksOf, _links, _parents, _branches) = (_lines, SeenLinks(), Enumerable.Range(0, _lines.Count).Where(_view.CanFold).ToList(), Enumerable.Range(0, _lines.Count).Where(i => MarkdownFolds.Nested(_lines, i)).ToHashSet());
        var pluses = Plused ? MarkdownSpacing.Adds(_lines, Hidden) : [];
        if (_links.Count == 0 && _parents.Count == 0 && pluses.Count == 0) return parts;      // (an item by itself can have an arrow or a "+")
        // the first line that begins at or below a height (lines stand one under another)
        int LineFrom(int y)
        {
            int low = 0, high = _lines.Count;
            while (low < high) { int mid = (low + high) / 2; if (_box.PlaceOf(_lines[mid].Start).Y < y) low = mid + 1; else high = mid; }
            return low;
        }
        int first = LineFrom(area.Top) - 1, last = LineFrom(area.Bottom), thin = Math.Max(1, Px(1));
        var marks = new Dictionary<int, (int X, int Y, int Room)>();      // (an item ends one line and begins others)
        (int X, int Y, int Room) Mark(int n) => marks.TryGetValue(n, out var m) ? m : marks[n] = Marked(_lines[n]);
        var arrows = new Dictionary<int, Rectangle>();      // (asked for twice each, and finding one takes a while)
        Rectangle ArrowAt(int n) => arrows.TryGetValue(n, out var a) ? a : arrows[n] = Arrow(n);
        int activeEnd = _active >= 0 && _active < _lines.Count ? MarkdownFolds.End(_lines, _active) : -1;
        void Add(Rectangle at, Piece what, bool lit = false)
        {
            if (what == Piece.Bar) at.Intersect(area);
            // (cut by whole dots, so that they stay where they are when the layer is moved)
            if (what == Piece.Dots) { int cut = Math.Max(0, area.Top - at.Y) / Step * Step; at = Rectangle.FromLTRB(at.X, at.Y + cut, at.Right, Math.Min(at.Bottom, area.Bottom)); if (at.Height <= 0) return; }
            if (!at.IsEmpty && at.IntersectsWith(area)) parts.Add((new(at.X, at.Y - area.Top, at.Width, at.Height), what, lit));
        }
        _listEnds = (int.MaxValue, 0);
        foreach (var link in _links)
        {
            if (link.To < first || link.From > last || Hidden(link.To)) continue;      // (what is under a folded item: both ends or the lower one)
            _listEnds = (Math.Min(_listEnds.First, link.From), Math.Max(_listEnds.Last, link.To));
            var (top, end) = (Mark(link.From), Mark(link.To));
            int x = link.Child ? top.X : end.X, y = top.Y + top.Room;
            bool lit = link.From >= _active && link.To <= activeEnd;
            if (!link.Child) { if (end.Y - end.Room > y) Add(new(x, y, thin, end.Y - end.Room - y), _branches.Contains(link.From) ? Piece.Dots : Piece.Bar, lit); continue; }
            // (to an item that can have an arrow the line is two pieces, whether the arrow is seen or not: the places stay, see below)
            bool parent = _parents.BinarySearch(link.To) >= 0;
            int stop = end.X - end.Room, reach = parent ? ArrowAt(link.To).Left : stop, round = Math.Min(Zoomed(6), Math.Min(reach - x, end.Y - y));
            if (round <= 0) continue;
            if (end.Y - round > y) Add(new(x, y, thin, end.Y - round - y), Piece.Bar, lit);
            Add(new(x, end.Y - round, round, round + thin), Piece.Turn, lit);
            if (reach > x + round) Add(new(x + round, end.Y, reach - x - round, thin), Piece.Bar, lit);
            if (parent && stop > Math.Max(reach, x + round)) Add(new(Math.Max(reach, x + round), end.Y, stop - Math.Max(reach, x + round), thin), HasArrow(link.To) ? Piece.None : Piece.Bar, lit);
        }
        // to each "+" the line goes as to a further item of its level
        foreach (var plus in pluses)
        {
            if (plus.Under < first || plus.Item > last) continue;
            _listEnds = (Math.Min(_listEnds.First, plus.Item), Math.Max(_listEnds.Last, plus.Item));
            var from = Mark(plus.Item);
            int y = from.Y + from.Room, to = PlusPlace(plus).Top;
            bool lit = plus.Item >= _active && plus.Item != _active && plus.Under <= activeEnd;
            if (to > y) Add(new(from.X, y, thin, to - y), _branches.Contains(plus.Item) ? Piece.Dots : Piece.Bar, lit);
        }
        foreach (int n in _parents)
        {
            if (n < first || n > last || Hidden(n)) continue;
            _listEnds = (Math.Min(_listEnds.First, n), Math.Max(_listEnds.Last, n));
            // (the place of an arrow that is not seen stays in the layer's shape: a new shape has Windows paint all the lines again, which blinks)
            Add(ArrowAt(n), !HasArrow(n) ? Piece.None : _view.Folded(n) ? Piece.Folded : Piece.Open);
        }
        return parts;
    }

    // Filtered, the items that are seen are joined among themselves.
    private List<MdLink> SeenLinks()
    {
        if (!_view.Filtered) return MarkdownLinks.Of(_lines);
        var seen = Enumerable.Range(0, _lines.Count).Where(i => !Hidden(i)).ToList();
        return MarkdownLinks.Of(seen.ConvertAll(i => _lines[i])).ConvertAll(l => new MdLink(seen[l.From], seen[l.To], l.Child));
    }

    private int _markMiddle;
    private (int Dpi, int Zoom) _markFor;      // what it was measured at

    // How far below its row's top the box draws a bullet: a little over the line the letters stand on. Asked of the box, as it is no share of the row's
    // height that holds at every size. `at`: a character of an item's row.
    private int MarkMiddle(int at)
    {
        if (_markFor == (DeviceDpi, Zoom)) return _markMiddle;
        int baseline = _box.Baseline(at);
        if (baseline <= 0) return Zoomed(13);
        _markFor = (DeviceDpi, Zoom);
        return _markMiddle = baseline - (int)(0.36 * 13 * DeviceDpi / 96 * Zoom / 100);
    }

    // Where an item's bullet, number or emoji stands: the middle of its mark, and how far from there the lines end.
    private (int X, int Y, int Room) Marked(MdLine l)
    {
        var at = _box.PlaceOf(l.Start + MarkdownLayout.MarkAt(l));
        int x = l.Block == MdBlock.Number ? at.X + Zoomed(3.5f) : at.X - (int)Math.Round(Box.BulletMiddle * DeviceDpi / 96 * Zoom / 100);
        return (x, at.Y + MarkMiddle(l.Start + MarkdownLayout.MarkAt(l)), Zoomed(l.Sign != null ? 9 : l.Block == MdBlock.Number ? 8 : 6));
    }

    // Bar: a straight line. Dots: a dotted one, down. Turn: a rounded corner from the line above to the one on the right. Open, Folded: the arrow of an item with others under it; None: its empty place.
    private const int Step = 5, Ink = 2;      // from one dot to the next, and how much of it is inked
    private enum Piece { Bar, Dots, Turn, Open, Folded, None }

    // Of the lines under the item the cursor is on: the accent colour, as the cursor's row in the list, toned down like the other lines.
    internal static Color LitColor => Theme.Blend(Theme.P.Back, Theme.P.Accent, 0.48);

    // All the lines of the lists: one child over the box, cut to their shape, so that only they cover the text. It paints nothing but them, also into a picture (which knows nothing of the shape).
    private sealed class ListLayer : Control
    {
        private List<(Rectangle At, Piece What, bool Lit)> _parts = new();

        private Size _shaped;

        public ListLayer() { SetStyle(ControlStyles.Opaque, true); Visible = false; }

        public void Set(List<(Rectangle At, Piece What, bool Lit)> parts, Color color, Rectangle area)
        {
            bool same = color == ForeColor && area.Size == Size && parts.SequenceEqual(_parts);
            if (Bounds != area) Bounds = area;
            Visible = parts.Count > 0;
            if (same) return;
            // the same places: only what is in them changed, and only that is painted
            bool shaped = area.Size == _shaped && parts.Select(p => p.At).SequenceEqual(_parts.Select(p => p.At));
            var changed = shaped && color == ForeColor ? parts.Where((p, i) => p != _parts[i]).Select(p => p.At).ToList() : null;
            (_parts, ForeColor, _shaped) = (parts, color, area.Size);
            if (shaped)
            {
                if (changed == null) Invalidate(); else foreach (var at in changed) Invalidate(at);
                return;
            }
            using var path = new System.Drawing.Drawing2D.GraphicsPath(System.Drawing.Drawing2D.FillMode.Winding);
            foreach (var (at, _, _) in parts) path.AddRectangle(at);
            var old = Region;
            Region = new Region(path);
            old?.Dispose();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var seen = _parts.FindAll(p => p.At.IntersectsWith(e.ClipRectangle));
            // the paper at once, then the inked pixels, all of one shade at once: a picture drawn through the layer's shape takes ten times as long,
            // and so does painting every pixel of it
            void Dots(Func<Piece, bool> which)
            {
                var those = seen.Where(p => which(p.What)).ToList();
                if (those.Count == 0) return;
                using (var paper = new SolidBrush(Twin.Theme.P.Back)) e.Graphics.FillRectangles(paper, those.Select(p => p.At).ToArray());
                foreach (var shade in those.SelectMany(p => Picture(p.What, p.At.Size, p.Lit).Select(d => (d.Color, At: new Rectangle(p.At.X + d.X, p.At.Y + d.Y, d.Width, 1)))).GroupBy(d => d.Color))
                {
                    using var ink = new SolidBrush(shade.Key);
                    e.Graphics.FillRectangles(ink, shade.Select(d => d.At).ToArray());
                }
            }
            var dotted = seen.Where(p => p.What is Piece.Dots or Piece.None).Select(p => p.At).ToArray();
            if (dotted.Length > 0) using (var paper = new SolidBrush(Twin.Theme.P.Back)) e.Graphics.FillRectangles(paper, dotted);
            Dots(p => p == Piece.Turn);
            // (only those to be painted: a line may be many screens long)
            foreach (var those in seen.Where(p => p.What == Piece.Dots).GroupBy(p => p.Lit))
            {
                var dots = those.Select(p => p.At).SelectMany(at => Enumerable.Range(0, (at.Height + Step - 1) / Step).Select(i => new Rectangle(at.X, at.Y + i * Step, at.Width, Math.Min(Ink, at.Height - i * Step)))).Where(d => d.IntersectsWith(e.ClipRectangle)).ToArray();
                if (dots.Length > 0) using (var ink = new SolidBrush(those.Key ? LitColor : Twin.Theme.Blend(Twin.Theme.P.Back, Twin.Theme.P.Text, 0.17))) e.Graphics.FillRectangles(ink, dots);
            }
            // (over the corners: a line to the next item goes past the one to the first under it)
            foreach (var bars in seen.Where(p => p.What == Piece.Bar).GroupBy(p => p.Lit).OrderBy(g => g.Key))
            {
                using var brush = new SolidBrush(bars.Key ? LitColor : ForeColor);
                e.Graphics.FillRectangles(brush, bars.Select(p => p.At).ToArray());
            }
            Dots(p => p is Piece.Open or Piece.Folded);
        }

        // The inked pixels of a corner or an arrow, as runs of one shade along its rows, remembered.
        private List<(int X, int Y, int Width, Color Color)> Picture(Piece what, Size size, bool lit)
        {
            var paper = Twin.Theme.P.Back;
            var line = lit ? LitColor : ForeColor;
            if (_pictures.TryGetValue((what, size, line, paper), out var dots)) return dots;
            using var picture = what == Piece.Turn ? CornerPicture(size, line, paper) : ArrowPicture(size, what == Piece.Folded, Twin.Theme.Blend(paper, Twin.Theme.P.Text, what == Piece.Folded ? 0.95 : 0.5), paper);
            dots = new();
            for (int y = 0; y < size.Height; y++)
                for (int x = 0, end; x < size.Width; x = end)
                {
                    var c = picture.GetPixel(x, y);
                    for (end = x + 1; end < size.Width && picture.GetPixel(end, y) == c; end++) { }
                    if (c.ToArgb() != paper.ToArgb()) dots.Add((x, y, end - x, c));
                }
            return _pictures[(what, size, line, paper)] = dots;
        }

        private readonly Dictionary<(Piece, Size, Color, Color), List<(int X, int Y, int Width, Color Color)>> _pictures = new();
    }

    // A rounded corner from the top left to the bottom right, as thick as it is higher than wide.
    internal static Bitmap CornerPicture(Size size, Color ink, Color paper)
    {
        var picture = new Bitmap(size.Width, size.Height);
        using var g = Graphics.FromImage(picture);
        int thick = Math.Max(1, size.Height - size.Width);
        using var pen = new Pen(ink, thick);
        float half = thick / 2f;
        g.Clear(paper);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        // (a quarter of a circle with a straight piece past both edges, so that nothing is missing where the lines meet it)
        float across = 2 * size.Width - thick, middle = size.Height - half;
        using var path = new System.Drawing.Drawing2D.GraphicsPath();
        path.AddLine(half, -thick, half, middle - across / 2);
        path.AddArc(half, middle - across, across, across, 180, -90);
        path.AddLine(size.Width, middle, size.Width + thick, middle);
        g.DrawPath(pen, path);
        return picture;
    }
}
