using System.Runtime.InteropServices;

namespace Twin;

// TextEditor: Markdown shown formatted (MarkdownStyle). Only the look of the characters changes, never the text. The marks are hidden, except on the line
// the cursor is on while the editor has the focus, so that they can be edited there (what makes a list item's level never is). A divider is drawn over its
// marks, and the items of a list are joined by thin lines (MarkdownLinks). Styling is kept out of the undo history.
internal sealed partial class TextEditor
{
    private List<string> _looks = new();      // the key of each line as it was last styled
    private int _revealed = -1;               // the line whose marks are seen (-1 = none)
    private int _opened = -1;                 // in a table: which link of that line shows its address, the one the cursor is at (-1 = none)
    private List<MdLine> _lines = new();      // of the text _linesOf
    private string _linesOf = "\0";
    private List<int> _rules = new();         // where the drawn dividers start

    private string _stops = "";      // the tab stops as they were last set

    private void Restyle(bool all = false)
    {
        if (all) _stops = "";
        if (!_markdown || _styling || !_box.IsHandleCreated) return;
        var lines = Lines();
        _marks.Follow(_linesOf);
        _folds.Follow(lines);
        PlanThumbs(lines);
        int reveal = _revealed, opened = _opened;      // kept while something is being selected: over several lines, or with the mouse
        if (_showing >= 0) Reveal(_showing);
        else if (!Finding && (!_box.Focused || _box.ReadOnly)) reveal = opened = -1;
        else if (!Box.Held && !_box.SelectedText.Contains('\n')) Reveal(_box.SelectionStart);
        void Reveal(int at)
        {
            reveal = LineAt(lines, at);
            var l = lines[reveal];
            opened = l.Block == MdBlock.Table ? Array.FindIndex(l.Hrefs, h => at >= l.Start + h.Start && at <= l.Start + h.End) : -1;
        }
        var keys = lines.Select((l, i) => _folds.Hidden(i) ? "-" + l.Key : (i == reveal ? $"*{opened}" : "") + l.Key + (Room(i) is > 0 and var room ? $"+{room}" : "") + string.Concat(l.Hrefs.Select(h => Missing(h.Address) ? "!" : "."))).ToList();
        // the lines between the same beginning and the same end as before have changed
        int head = 0, tail = 0;
        if (!all)
        {
            while (head < keys.Count && head < _looks.Count && keys[head] == _looks[head]) head++;
            while (tail < keys.Count - head && tail < _looks.Count - head && keys[^(tail + 1)] == _looks[^(tail + 1)]) tail++;
        }
        bool was = _looks.Count - tail > head && _looks[^(tail + 1)].StartsWith('-');      // (the last of them was folded)
        _looks = keys; _revealed = reveal; _opened = opened;
        _rules = lines.Where((l, i) => l.Block == MdBlock.Rule && i != reveal).Select(l => l.Start).ToList();
        if (head >= keys.Count - tail) return;
        // a selection beside hidden text is widened over it by the box: folded lines are painted with what follows, shown first and hidden last, and the
        // first line seen behind lines that are or were folded is painted, too (its unseen beginning is shown with them)
        while (head > 0 && _folds.Hidden(head - 1)) head--;
        while (tail > 0 && (was || _folds.Hidden(keys.Count - tail - 1))) { tail--; was = false; }
        int from = lines[head].Start, to = lines[keys.Count - tail - 1].Start + lines[keys.Count - tail - 1].Text.Length;
        Painting(() => _box.Quietly(() =>
        {
            var folded = Enumerable.Range(head, keys.Count - tail - head).Where(_folds.Hidden).ToList();
            foreach (int i in folded) { Whole(lines[i]); _box.ShowAll(); }
            for (int i = head; i < keys.Count - tail; i++) if (!_folds.Hidden(i)) Paint(lines[i], i == reveal && !(lines[i].Block == MdBlock.Table && lines[i].Depth == 2), Room(i));
            WidenEmoji(_linesOf, from, to);
            Wave(_marks.Marked.Where(m => m.Start < to && m.End > from));
            foreach (int i in folded) Hide(lines[i]);
        }));
        _listStands = null;
        LineUpColumns(lines);
        _relight = _lit; Light();
    }

    private List<MdLine> Lines()
    {
        var text = _box.Text;
        if (text != _linesOf) { _linesOf = text; _lines = MarkdownStyle.Of(text); }
        return _lines;
    }

    // Room in a table: left of the words (the grid stands that far before the pipes), above and below them in a cell, and around the whole table.
    private const int Left = 4, Pad = 3, Margin = 6;
    private static int Words(int level) => 32 + 28 * level;      // where the words of a list's items begin; before them the mark, and between that and the line of the level above the arrow (TextEditor.Folds)
    private int Twips(int px) => Px(px) * 1440 / DeviceDpi;
    private bool Measurable(MdLine row) => _box.GetPositionFromCharIndex(row.Start) != _box.GetPositionFromCharIndex(row.Start + row.Text.Length - 1);
    private static int TableIndent(MdLine l) => Left + 2 + (l.In > 0 ? Words(l.In - 1) : 0);

    // While the look is put on, what the box reports is neither typing nor the cursor moving.
    private void Painting(Action paint) => During(Own.Styling, paint);

    // Each table gets tab stops as wide as its widest cells: measured where the box has put the words.
    private void LineUpColumns(List<MdLine> lines)
    {
        var stops = new List<(MdLine Row, int[] At, int Room)>();
        // right after a repaint the box has not laid the text out and puts every character in one place: then it is made to paint first
        if (lines.Where((l, i) => l.Block == MdBlock.Table && l.Depth == 3 && !_folds.Hidden(i)).FirstOrDefault() is { } head && !Measurable(head)) _box.Refresh();
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Block != MdBlock.Table || lines[i].Depth != 3 || _folds.Hidden(i)) continue;
            var numbers = Enumerable.Range(i, lines.Count - i).TakeWhile(k => lines[k].Block == MdBlock.Table && lines[k].Depth > 0 && (k == i || lines[k].Depth != 3)).Where(k => lines[k].Depth != 2).ToList();
            var rows = lines.Skip(i).TakeWhile((l, k) => l.Block == MdBlock.Table && l.Depth > 0 && (k == 0 || l.Depth != 3)).Where(l => l.Depth != 2).ToList();
            var widths = new List<int>();
            foreach (var (row, n) in rows.Zip(numbers))
            {
                var bars = row.Runs.Where(r => r.Look == MdLook.Bar).Select(r => r.Start).ToList();
                for (int c = 0; c + 1 < bars.Count; c++)
                {
                    // from the pipe to the tab that ends the cell
                    int from = row.Start + bars[c], to = row.Start + Math.Max(bars[c] + 1, bars[c + 1] - 1);
                    // (tab stops are set for the ordinary size of the text)
                    int wide = (int)Math.Ceiling((_box.GetPositionFromCharIndex(to).X - _box.GetPositionFromCharIndex(from).X) * 100.0 / Zoom);
                    wide = Math.Max(wide, Px(ThumbsWide(n, c) + 2 * Left)) + Px(18);
                    while (widths.Count <= c) widths.Add(Px(40));
                    widths[c] = Math.Max(widths[c], wide);
                }
            }
            int at = Px(TableIndent(rows[0]));      // (tab stops count from the margin, not from a list's indent)
            var table = widths.Select(w => at += w).ToArray();
            foreach (var (row, n) in rows.Zip(numbers)) stops.Add((row, table, Room(n)));
        }
        if (stops.Count == 0) { _stops = ""; return; }
        if (!Measurable(stops[0].Row)) return;      // (nothing to measure by: the stops stay as they are)
        // selecting rows shows: only when a width or the set of rows changed
        var now = $"{lines.Count}:" + string.Join(";", stops.Select(s => $"{lines.IndexOf(s.Row)}={string.Join(",", s.At)}+{s.Room}"));
        if (now == _stops) return;
        _stops = now;
        Painting(() => _box.Quietly(() =>      // (the rows it selects are no places of the cursor)
        {
            for (int i = 0; i < stops.Count; i++)
            {
                var (row, at, room) = stops[i];
                bool first = row.Depth == 3, last = i + 1 >= stops.Count || stops[i + 1].Row.Depth == 3;
                _box.Select(row.Start, row.Text.Length);
                _box.SelectionTabs = at;
                _box.Around(Twips(first ? Pad + Margin : Pad), Twips((last ? Pad + Margin : Pad) + room));
            }
        }, frozen: false));
        _listStands = null;
        _box.Invalidate();      // (new tab stops alone are not repainted, and the grid is placed on a paint)
    }

    private ListLayer? _list;
    private List<MdLink> _links = new();      // of the lines _linksOf
    private List<int> _parents = new();       // and the items there that have others under them
    private List<MdLine>? _linksOf;
    private (List<MdLine> Lines, int Zoom, Color Back, Point First, Point Last)? _listStands;      // what the layer was made for (null: to be made anew)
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
                var p = _box.GetPositionFromCharIndex(at);
                if (p.Y > -Zoomed(30) && p.Y < _box.ClientSize.Height) wanted.Add((new(p.X, p.Y + Zoomed(9), Math.Max(0, width - p.X), thin), faint));
            }
            for (int n = 0; n < _lines.Count; n++)
            {
                var l = _lines[n];
                if (l.Block != MdBlock.Table || l.Depth == 0 || l.Depth == 2 || l.Start + l.Text.Length > length || _folds.Hidden(n)) continue;
                var top = _box.GetPositionFromCharIndex(l.Start);
                if (top.Y > _box.ClientSize.Height) break;
                // the first row reaches down over the hidden rule line to the second: one line between them, as between any two rows
                int next = l.Depth == 3 && n + 2 < _lines.Count && _lines[n + 2] is { Block: MdBlock.Table, Depth: 1 } ? n + 2 : n + 1;
                bool more = next < _lines.Count && _lines[next].Start <= length;
                // under the table's last row
                bool last = next >= _lines.Count || _lines[next] is not { Block: MdBlock.Table, Depth: 1 };
                // A position is the top of a row with its padding. The box puts the room of the line spacing under the words: the grid sits a little higher, so
                // that they stand in the middle of their cells.
                int margin = l.Depth == 3 ? Zoomed(Margin) : 0;
                int above = top.Y + margin - Zoomed(2);
                // (the next line's top; a table that ends the text ends where the text does, however many rows its last one has)
                int under = (more ? _box.GetPositionFromCharIndex(_lines[next].Start).Y : _box.Whole - _box.ScrollAt.Y) - Zoomed(last ? Margin + 2 : 2);
                if (under < 0) continue;
                var bars = l.Runs.Where(r => r.Look == MdLook.Bar).Select(r => l.Start + r.Start).ToList();
                if (bars.Count < 2) continue;
                int half = (_box.GetPositionFromCharIndex(bars[0] + 1).X - _box.GetPositionFromCharIndex(bars[0]).X) / 2;
                var across = bars.Select(b => _box.GetPositionFromCharIndex(b).X + half - Zoomed(Left)).ToList();
                foreach (var x in across) wanted.Add((new(x, above, thin, under - above), grid));
                wanted.Add((new(across[0], above, across[^1] - across[0] + thin, thin), grid));
                if (last) wanted.Add((new(across[0], under, across[^1] - across[0] + thin, thin), grid));
            }
        }
        PlaceList();
        PlaceThumbs();
        PlaceMissing();
        while (_box.Controls.Count - (_list == null ? 0 : 1) - _views.Count - _missing.Count < wanted.Count) _box.Controls.Add(new Control { Enabled = false });
        int n0 = 0;
        foreach (Control line in _box.Controls)
        {
            if (line == _list || line is ThumbView or MissingMark) continue;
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
        int margin = 2 * view.Height, top = _list?.Top ?? 0;
        var size = new Size(view.Width, view.Height + 2 * margin);
        if (_list == null || _list.Size != size || top > 0 || top + size.Height < view.Height) top = -margin;
        // only scrolled: its first and last item still stand where they did in it, and so does all between them (what restyles the text says so)
        (List<MdLine>, int, Color, Point, Point)? Stands()
        {
            if (_linesOf.Length != _box.TextLength || _listEnds.Last >= _lines.Count) return null;
            Point In(int n) { var p = _box.PlaceOf(_lines[n].Start); return new(p.X, p.Y - top); }
            return (_lines, Zoom, Theme.P.Back, In(_listEnds.First), In(_listEnds.Last));
        }
        if (_markdown && _list?.Top == top && _listStands != null && _listStands == Stands()) return;
        var area = new Rectangle(new Point(0, top), size);
        var parts = _markdown ? ListLines(area) : new();
        if (_list == null && parts.Count > 0) _box.Controls.Add(_list = new ListLayer { Enabled = false });
        _list?.Set(parts, Theme.Blend(Theme.P.Back, Theme.P.Text, 0.11), area);
        _listStands = _markdown && parts.Count > 0 ? Stands() : null;
    }

    // The lines from item to item of a list within `area`, counted from its corner: straight down to the next one of the level, down and round a corner to
    // the first one under an item. Past what is under an item the line to the next one is dotted. And the arrows of the items that can be folded.
    private List<(Rectangle At, Piece What, bool Lit)> ListLines(Rectangle area)
    {
        var parts = new List<(Rectangle At, Piece What, bool Lit)>();
        if (_linesOf.Length != _box.TextLength) return parts;
        if (_linksOf != _lines) (_linksOf, _links, _parents) = (_lines, MarkdownLinks.Of(_lines), Enumerable.Range(0, _lines.Count).Where(CanFold).ToList());
        if (_links.Count == 0) return parts;      // (nor is there anything to fold)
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
            if (link.To < first || link.From > last || _folds.Hidden(link.To)) continue;      // (what is under a folded item: both ends or the lower one)
            _listEnds = (Math.Min(_listEnds.First, link.From), Math.Max(_listEnds.Last, link.To));
            var (top, end) = (Mark(link.From), Mark(link.To));
            int x = link.Child ? top.X : end.X, y = top.Y + top.Room;
            bool lit = link.From >= _active && link.To <= activeEnd;
            if (!link.Child) { if (end.Y - end.Room > y) Add(new(x, y, thin, end.Y - end.Room - y), _parents.BinarySearch(link.From) >= 0 ? Piece.Dots : Piece.Bar, lit); continue; }
            int reach = HasArrow(link.To) ? Arrow(link.To).Left : end.X - end.Room, round = Math.Min(Zoomed(6), Math.Min(reach - x, end.Y - y));
            if (round <= 0) continue;
            if (end.Y - round > y) Add(new(x, y, thin, end.Y - round - y), Piece.Bar, lit);
            Add(new(x, end.Y - round, round, round + thin), Piece.Turn, lit);
            if (reach > x + round) Add(new(x + round, end.Y, reach - x - round, thin), Piece.Bar, lit);
        }
        foreach (int n in _parents)
        {
            if (n < first || n > last || _folds.Hidden(n)) continue;
            _listEnds = (Math.Min(_listEnds.First, n), Math.Max(_listEnds.Last, n));
            if (HasArrow(n)) Add(Arrow(n), _folds.Folded(n) ? Piece.Folded : Piece.Open);
        }
        return parts;
    }

    // Where an item's bullet, number or emoji stands: the middle of its mark, and how far from there the lines end.
    private (int X, int Y, int Room) Marked(MdLine l)
    {
        int words = MarkdownStyle.Item.Match(l.Text).Length;
        // a bullet (and an emoji for it) stands before the words, a number where its line begins
        var at = _box.PlaceOf(l.Start + (l.Block == MdBlock.Number ? l.Text.Length - l.Text.TrimStart().Length : l.Sign?.End ?? words));
        int x = l.Block == MdBlock.Number ? at.X + Zoomed(3.5f) : at.X - (int)Math.Round(Box.BulletMiddle * DeviceDpi / 96 * Zoom / 100);
        return (x, at.Y + Zoomed(9), Zoomed(l.Sign != null ? 9 : l.Block == MdBlock.Number ? 8 : 6));
    }

    // Bar: a straight line. Dots: a dotted one, down. Turn: a rounded corner from the line above to the one on the right. Open, Folded: the arrow of an item with others under it.
    private const int Step = 5, Ink = 2;      // from one dot to the next, and how much of it is inked
    private enum Piece { Bar, Dots, Turn, Open, Folded }

    // Of the lines under the item the cursor is on: the accent colour, as the cursor's row in the list, toned down like the other lines.
    internal static Color LitColor => Theme.Blend(Theme.P.Back, Theme.P.Accent, 0.48);

    // All the lines of the lists: one child over the box, cut to their shape, so that only they cover the text. It paints nothing but them, also into a picture (which knows nothing of the shape).
    private sealed class ListLayer : Control
    {
        private List<(Rectangle At, Piece What, bool Lit)> _parts = new();

        public ListLayer() { SetStyle(ControlStyles.Opaque, true); Visible = false; }

        public void Set(List<(Rectangle At, Piece What, bool Lit)> parts, Color color, Rectangle area)
        {
            bool same = color == ForeColor && area.Size == Size && parts.SequenceEqual(_parts);
            if (Bounds != area) Bounds = area;
            Visible = parts.Count > 0;
            if (same) return;
            (_parts, ForeColor) = (parts, color);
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
            // pixel by pixel, all of one shade at once: a picture drawn through the layer's shape takes ten times as long
            void Dots(Func<Piece, bool> which)
            {
                foreach (var shade in seen.Where(p => which(p.What)).SelectMany(p => Picture(p.What, p.At.Size, p.Lit).Select(d => (d.Color, At: new Rectangle(p.At.X + d.X, p.At.Y + d.Y, 1, 1)))).GroupBy(d => d.Color))
                {
                    using var ink = new SolidBrush(shade.Key);
                    e.Graphics.FillRectangles(ink, shade.Select(d => d.At).ToArray());
                }
            }
            var dotted = seen.Where(p => p.What == Piece.Dots).Select(p => p.At).ToArray();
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

        // The pixels of a corner or an arrow, remembered.
        private List<(int X, int Y, Color Color)> Picture(Piece what, Size size, bool lit)
        {
            var paper = Twin.Theme.P.Back;
            var line = lit ? LitColor : ForeColor;
            if (_pictures.TryGetValue((what, size, line, paper), out var dots)) return dots;
            using var picture = what == Piece.Turn ? CornerPicture(size, line, paper) : ArrowPicture(size, what == Piece.Folded, Twin.Theme.Blend(paper, Twin.Theme.P.Text, what == Piece.Folded ? 0.95 : 0.5), paper);
            dots = new();
            for (int y = 0; y < size.Height; y++) for (int x = 0; x < size.Width; x++) dots.Add((x, y, picture.GetPixel(x, y)));
            return _pictures[(what, size, line, paper)] = dots;
        }

        private readonly Dictionary<(Piece, Size, Color, Color), List<(int X, int Y, Color Color)>> _pictures = new();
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

    private static int LineAt(List<MdLine> lines, int at)
    {
        int i = lines.FindLastIndex(l => l.Start <= at);
        return Math.Max(0, i);
    }

    // The line with its line end selected.
    private void Whole(MdLine l) => _box.Select(l.Start, Math.Min(l.Text.Length + 1, _box.TextLength - l.Start));

    // A line under a folded item: its text and line end hidden, and what the box still keeps room for (the end of the whole text) as low as can be.
    private void Hide(MdLine l)
    {
        Whole(l);
        _box.SelectionBullet = false;
        _box.LineHeight(1, bare: true);
        _box.Format(null, 0, null, null, MdLook.Mark);
    }

    // `room`: below it, for thumbnails.
    private void Paint(MdLine l, bool reveal, int room)
    {
        var p = Theme.P;
        bool table = l.Block == MdBlock.Table && l.Depth > 0, rule = table && l.Depth == 2;
        float size = rule ? 1f : l.Block switch { MdBlock.Heading1 => 20f, MdBlock.Heading2 => 17f, MdBlock.Heading3 => 14f, _ => 13f };
        bool heading = l.Block is MdBlock.Heading1 or MdBlock.Heading2 or MdBlock.Heading3;
        bool mono = l.Block is MdBlock.Code or MdBlock.Fence || l.Block == MdBlock.Table && !table;
        var color = rule || l.Block == MdBlock.Rule && !reveal ? p.Back : l.Block is MdBlock.Quote or MdBlock.Rule or MdBlock.Comment ? p.Dim : p.Text;
        var back = l.Block == MdBlock.Code ? CodeBack : p.Back;

        Whole(l);
        _box.Format(mono ? "Consolas" : Ui.Text, size, color, back, heading ? MdLook.Bold : MdLook.None);
        bool dot = l.Block == MdBlock.Bullet && l.Sign == null;
        _box.SelectionBullet = dot;
        _box.LineHeight(rule ? 1 : 0, bare: !table || rule);      // (Markdown's line under the first row takes no room; a row's is set with its columns)
        if (room > 0 && !table) _box.Around(0, Twips(room));
        _box.SelectionIndent = Px(table ? TableIndent(l) : l.Block is MdBlock.Bullet or MdBlock.Number ? Words(l.Depth) - 16 : l.Block == MdBlock.Continuation ? Words(l.Depth) : l.Block == MdBlock.Quote ? 14 : 0);
        if (dot) _box.BulletIndent = Px(16);
        // a number or an emoji hangs before the column where the words of every item of this level begin, bulleted ones and further lines too
        int mark = l.Sign is { } sign ? SignWidth(l, sign, reveal) : l.Block == MdBlock.Number ? NumberWidth(l) : -1;
        if (mark >= 0)
        {
            int column = Px(Words(l.Depth)), first = Math.Max(0, column - mark);
            _box.SelectionIndent = first; _box.SelectionHangingIndent = column - first;
        }

        if (l.Block == MdBlock.Number && MarkdownStyle.Item.Match(l.Text) is var number)
        {
            _box.Select(l.Start + number.Groups[3].Index, number.Groups[3].Length);
            _box.Format(Gap, 0, null, null, MdLook.None);
        }

        foreach (var r in l.Runs)
        {
            if (r.Length == 0) continue;
            // behind the words of a link to a missing file: room for its mark (before the rest is hidden, the box selects nothing inside hidden text)
            if (r.Look == MdLook.Mark && Array.FindIndex(l.Hrefs, h => r.Start == MarkAt(h) && r.Start + r.Length == h.End) is var gone and >= 0 && !(reveal && (!table || gone == _opened)) && Missing(l.Hrefs[gone].Address))
            {
                _box.Select(l.Start + r.Start, MarkRoom);
                _box.Format("Consolas", 0, p.Back, null, MdLook.None);
                _box.Select(l.Start + r.Start + MarkRoom, r.Length - MarkRoom);
                _box.Format(null, 0, null, null, MdLook.Mark);
                continue;
            }
            _box.Select(l.Start + r.Start, r.Length);
            // a link in a table: its address is not there but for the cursor at it (the columns go by what is seen)
            if (table && r.Look == MdLook.Mark && Array.FindIndex(l.Hrefs, h => r.Start == h.Start || r.Start == h.Words + h.WordsLength && r.Start + r.Length == h.End) is var href and >= 0)
                _box.Format(null, 0, p.Dim, null, reveal && href == _opened ? MdLook.None : MdLook.Mark);
            // other marks in a table keep their room, so that a column does not jump when the cursor comes: they are painted out
            else if (r.Look == MdLook.Bar || table && (r.Look & MdLook.Mark) != 0 && (r.Look & MdLook.Stays) == 0) _box.Format(null, 0, r.Look != MdLook.Bar && reveal ? p.Dim : p.Back, null, MdLook.None);
            else if ((r.Look & MdLook.Mark) != 0) { if (reveal && (r.Look & MdLook.Stays) == 0) _box.Format(null, 0, p.Dim, null, MdLook.None); else _box.Format(null, 0, null, null, MdLook.Mark); }
            else if (r.Look == MdLook.Code) _box.Format("Consolas", 0, null, CodeBack, MdLook.None);
            else _box.Format(null, 0, r.Look == MdLook.Link ? p.Accent : null, null, r.Look | (heading ? MdLook.Bold : MdLook.None));
        }
    }

    private int Wide(string text, string face)
    {
        if (text.Length == 0) return 0;
        using var font = new Font(face, 13f * DeviceDpi / 96, GraphicsUnit.Pixel);
        return TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
    }

    private const string Gap = "Consolas";      // of the spaces behind a number: its space is twice as wide, so the number does not crowd the words

    // The number and the spaces behind it (what made the level is not seen).
    private int NumberWidth(MdLine l)
    {
        var item = MarkdownStyle.Item.Match(l.Text);
        return Wide(item.Groups[2].Value, Ui.Text) + Wide(item.Groups[3].Value, Gap);
    }

    // From the start of an item to its words: the emoji, the spaces behind it and, on the cursor's line, the marks before it.
    private int SignWidth(MdLine l, MdSign sign, bool reveal)
    {
        int item = MarkdownStyle.Item.Match(l.Text).Length;
        return Wide(l.Text.Substring(sign.Start, sign.Length), EmojiFont) + Wide(l.Text[(sign.Start + sign.Length)..sign.End], Ui.Text) + (reveal ? Wide(l.Text[item..sign.Start], Ui.Text) : 0);
    }

    private sealed partial class Box
    {
        // The look of the selection: only what is given changes. Mark = hidden.
        public void Format(string? face, float px, Color? color, Color? back, MdLook look)
        {
            var f = new CharFormat { Size = Marshal.SizeOf<CharFormat>(), Face = face ?? "" };
            // (the emoji font only as one of symbols: else the box puts its own choice in its place)
            if (face != null) { f.Mask |= 0x20000000 | 0x08000000 /* CFM_CHARSET */; f.Charset = (byte)(face == EmojiFont ? 2 : 1); }
            if (px > 0) { f.Mask |= 0x80000000; f.Height = (int)Math.Round(px * 15); }      // (pixels at 96 DPI to twips; Windows scales them)
            if (color is { } c) { f.Mask |= 0x40000000; f.Color = ColorTranslator.ToWin32(c); }
            if (back is { } b) { f.Mask |= 0x04000000; f.Back = ColorTranslator.ToWin32(b); }
            if (face != null && px > 0) { f.Mask |= 0x1 | 0x2 | 0x4 | 0x8 | 0x100; }      // a whole line starts plain
            if ((look & MdLook.Bold) != 0) { f.Mask |= 0x1; f.Effects |= 0x1; }
            if ((look & MdLook.Italic) != 0) { f.Mask |= 0x2; f.Effects |= 0x2; }
            if ((look & MdLook.Link) != 0) { f.Mask |= 0x4; f.Effects |= 0x4; }
            if ((look & MdLook.Strike) != 0) { f.Mask |= 0x8; f.Effects |= 0x8; }
            if (look == MdLook.Mark) { f.Mask |= 0x100; f.Effects |= 0x100; }
            SendMessageFormat(Handle, 0x444 /* EM_SETCHARFORMAT */, 1 /* the selection */, ref f);
        }

        // As GetPositionFromCharIndex, which copies the whole text at every call: for the many places asked while scrolling.
        public Point PlaceOf(int at)
        {
            var p = new Point();
            SendMessagePlace(Handle, 0xD6 /* EM_POSFROMCHAR */, ref p, at);
            return p;
        }

        // Nothing of the selection is hidden.
        public void ShowAll()
        {
            var f = new CharFormat { Size = Marshal.SizeOf<CharFormat>(), Face = "", Mask = 0x100 /* CFM_HIDDEN */ };
            SendMessageFormat(Handle, 0x444, 1, ref f);
        }

        private ITextDocument? Document()
        {
            var unknown = IntPtr.Zero;
            SendMessageOle(Handle, 0x43C /* EM_GETOLEINTERFACE */, 0, ref unknown);
            if (unknown == IntPtr.Zero) return null;
            try { return Marshal.GetObjectForIUnknown(unknown) as ITextDocument; }
            finally { Marshal.Release(unknown); }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    private struct CharFormat
    {
        public int Size; public uint Mask, Effects; public int Height, Offset, Color; public byte Charset, Pitch;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Face;
        public ushort Weight; public short Spacing; public int Back, Lcid, Reserved; public short Style; public ushort Kerning;
        public byte Underline, Animation, Author, UnderlineColor;
    }

    // Windows' text object model of the box, as far as it is used (the order of the methods is the interface).
    [ComImport, Guid("8CC497C0-A1DF-11CE-8098-00AA0047BE5D"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface ITextDocument
    {
        void GetName(); void GetSelection(); void GetStoryCount(); void GetStoryRanges(); void GetSaved(); void SetSaved(); void GetDefaultTabStop(); void SetDefaultTabStop();
        void New(); void Open(); void Save();
        [PreserveSig] int Freeze(IntPtr count); [PreserveSig] int Unfreeze(IntPtr count);
        void BeginEditCollection(); void EndEditCollection();
        [PreserveSig] int Undo(int count, IntPtr done);
        void Redo();
        [PreserveSig] int Range(int from, int to, out ITextRange range);
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessagePlace(IntPtr h, int msg, ref Point p, nint at);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessageFormat(IntPtr h, int msg, nint w, ref CharFormat f);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessagePoint(IntPtr h, int msg, nint w, ref Point p);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessageOle(IntPtr h, int msg, nint w, ref IntPtr o);
}
