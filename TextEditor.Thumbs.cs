namespace Twin;

// TextEditor: a link to a picture or video has its thumbnail under the line it stands in, where the words of that line begin (in a table under the words of
// its cell). The text knows nothing of it: the line gets room below it, a look like any other, and there stand children of the box as the dividers do.
// Links to files that are not there are marked (Missing). A file is only looked at in the background, and only where LinkTarget.MayShow lets it.
internal sealed partial class TextEditor
{
    internal static Thumbnails Pictures = Thumbnails.Shared;      // (the tests have their own)
    private readonly Thumbnails _pictures = Pictures;

    private static readonly Size Most = new(240, 160), MostInCell = new(160, 110);      // (at 96 DPI and 100 %)
    private const int Above = 4, Under = 6, Between = 8;

    // One thumbnail. At: from the place where its line's thumbnails begin; Cell: of a table (else -1); Seen: where it was last put in the box.
    private sealed class MediaThumb
    {
        public required int Line, Cell;
        public required string Path;
        public required MdHref Href;
        public required Entry File;
        public Rectangle At, Seen;
    }

    private List<MediaThumb> _thumbs = new();
    private Dictionary<int, int> _rooms = new();      // the room below a line, of those that have any
    private readonly List<ThumbView> _views = new();
    private readonly Dictionary<string, string?> _leads = new();      // an address -> the file it leads to (null: none that is looked at)
    private readonly Dictionary<string, Found> _files = new(StringComparer.OrdinalIgnoreCase);      // what is known of them (nothing: not yet)
    private readonly HashSet<string> _due = new(StringComparer.OrdinalIgnoreCase);      // to be asked for, once the wait is over
    private HashSet<string> _linked = new(StringComparer.OrdinalIgnoreCase);      // the files the text has links to now
    private bool _lookingAgain;
    private int _asked;      // counts the texts: a late answer is dropped

    internal IReadOnlyList<(int Line, Rectangle Seen)> ThumbsShown => _thumbs.ConvertAll(t => (t.Line, t.Seen));

    private int Room(int line) => _rooms.GetValueOrDefault(line);

    // Another text, or files that have come: all is asked anew.
    private void ForgetThumbs()
    {
        _asked++;
        _leads.Clear(); _files.Clear(); _due.Clear(); _lookingAgain = false; _thumbs = new(); _rooms = new();
        _pictures.OnScreen(this, []);
    }

    private string? FileOf(string address)
    {
        if (_leads.TryGetValue(address, out var path)) return path;
        var (kind, target) = LinkTarget.Of(address, _path);
        return _leads[address] = kind == LinkKind.File && LinkTarget.MayShow(target, _path) ? target : null;
    }

    // The link leads to a file that is not there.
    internal bool Missing(string address) => FileOf(address) is { } path && _files.TryGetValue(path, out var f) && f.Missing;

    // Which thumbnails there are and the room they take, for Restyle. What is not known yet is asked for, and the text styled again when it is.
    private void PlanThumbs(List<MdLine> lines)
    {
        var were = _thumbs;
        _thumbs = new(); _rooms = new();
        _linked = new(StringComparer.OrdinalIgnoreCase);
        if (_path.Length == 0) return;
        int wide = (int)((_box.Width - SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi) - Px(8)) * 96.0 / DeviceDpi * 100 / Zoom);
        for (int n = 0; n < lines.Count; n++)
        {
            var l = lines[n];
            if (l.Hrefs.Length == 0 || _folds.Hidden(n)) continue;
            bool table = l.Block == MdBlock.Table && l.Depth > 0;
            var here = new List<MediaThumb>();
            foreach (var h in l.Hrefs)
            {
                if (FileOf(h.Address) is not { } path) continue;
                _linked.Add(path);
                if (!_files.TryGetValue(path, out var known)) { _files[path] = default; _due.Add(path); LookFor(); continue; }
                if (known.File is { } file && LinkTarget.IsMedia(path)) here.Add(new() { Line = n, Path = path, Href = h, File = file, Cell = table ? l.Runs.Count(r => r.Look == MdLook.Bar && r.Start < h.Start) - 1 : -1 });
            }
            foreach (var cell in here.GroupBy(t => t.Cell))
            {
                var most = table ? MostInCell : new Size(Math.Clamp(wide - Indent(l), 60, Most.Width), Most.Height);
                var (at, whole) = ThumbRow.Flow(cell.Select(t => ThumbRow.Fit(t.File.Width, t.File.Height, most)), table ? MostInCell.Width : Math.Max(60, wide - Indent(l)), Between);
                foreach (var (t, r) in cell.Zip(at)) t.At = r;
                _rooms[n] = Math.Max(Room(n), Above + whole.Height + Under);
            }
            _thumbs.AddRange(here);
        }
        // where they stand is asked anew at the next paint; until then a click finds them where they are seen
        if (were.Count == _thumbs.Count) foreach (var (old, t) in were.Zip(_thumbs)) if (old.Path == t.Path && old.At.Size == t.At.Size) t.Seen = old.Seen;
    }

    private async void LookFor()
    {
        if (_due.Count > 1) return;      // (under way)
        int asked = _asked;
        await Task.Delay(OnlinePath.Is(_path) ? 700 : 1);      // (all links of the text together; an address being typed is not a question for every letter)
        if (asked != _asked || IsDisposed) return;
        foreach (var p in _due) if (!_linked.Contains(p)) _files.Remove(p);
        var paths = _due.Where(_linked.Contains).ToList();
        _due.Clear();
        if (paths.Count > 0) await Look(paths);
    }

    // The files may have changed: those of this PC are looked at again (the listing says so often: not every time).
    public async void LookAgain()
    {
        if (_lookingAgain || _files.Count == 0 || OnlinePath.Is(_path)) return;
        _lookingAgain = true;
        int asked = _asked;
        await Task.Delay(400);
        if (asked != _asked || IsDisposed) return;
        _lookingAgain = false;
        await Look(_linked.Where(p => !_due.Contains(p)).ToList());
    }

    private async Task Look(List<string> paths)
    {
        int asked = _asked;
        var found = await Task.Run(() => Attachments.Find(paths));
        if (asked != _asked || IsDisposed) return;
        // what is as it was keeps its entry, whose shape is known
        foreach (var (p, f) in found.ToList()) if (_files.TryGetValue(p, out var was) && was.File is { } a && f.File is { } b && a.Size == b.Size && a.Time == b.Time) found[p] = was;
        await _pictures.ReadShapes(found.Where(f => f.Value.File != null && LinkTarget.IsMedia(f.Key)).Select(f => (f.Value.File!, f.Key)).ToList());      // (first, so that the text moves once)
        if (asked != _asked || IsDisposed) return;
        bool news = false;
        foreach (var (p, f) in found) { news |= !_files.TryGetValue(p, out var was) || was != f; _files[p] = f; }
        if (news) { Restyle(); PlaceRules(); Invalidate(Strip); }
    }

    // Something has loaded: the pictures, and the shapes of those that were not known before.
    private void ThumbsLoaded()
    {
        if (_thumbs.Count == 0 || IsDisposed || !_box.IsHandleCreated || _styling || _filling || _making) return;
        Restyle();
        PlaceThumbs();
    }

    private static int Indent(MdLine l) => l.Block switch { MdBlock.Bullet or MdBlock.Number or MdBlock.Continuation => Words(l.Depth), MdBlock.Quote => 14, _ => 0 };

    // The width a table's column needs for them.
    private int ThumbsWide(int line, int cell) => _thumbs.Where(t => t.Line == line && t.Cell == cell).Select(t => t.At.Right).DefaultIfEmpty(0).Max();

    private void PlaceThumbs()
    {
        int used = 0;
        var view = _box.ClientSize;
        var near = new Rectangle(0, -view.Height, view.Width, 3 * view.Height);      // (what comes in sight by scrolling is there already)
        if (_thumbs.Count > 0 && _linesOf.Length == _box.TextLength)
        {
            foreach (var line in _thumbs.GroupBy(t => t.Line))
            {
                int n = line.Key;
                var l = _lines[n];
                int start = _box.PlaceOf(l.Start).Y;
                if (start > near.Bottom) { foreach (var t in line) t.Seen = Rectangle.Empty; continue; }
                bool table = l.Block == MdBlock.Table && l.Depth > 0;
                // the line ends where the next one that is seen begins; its room is the last of it
                int next = table && l.Depth == 3 && n + 2 < _lines.Count && _lines[n + 2] is { Block: MdBlock.Table, Depth: 1 } ? n + 2 : n + 1;
                bool last = table && (next >= _lines.Count || _lines[next] is not { Block: MdBlock.Table, Depth: 1 });
                while (next < _lines.Count && _folds.Hidden(next)) next++;
                int end = next < _lines.Count ? _box.PlaceOf(_lines[next].Start).Y : _box.Whole - _box.ScrollAt.Y;
                int top = end - Zoomed(Room(n) - Above + (table ? Pad + (last ? Margin : 0) : 0));
                foreach (var t in line)
                {
                    int left = Zoomed(Indent(l)) + Px(1);
                    if (t.Cell >= 0) left = _box.PlaceOf(l.Start + l.Runs.Where(r => r.Look == MdLook.Bar).Select(r => r.Start).Order().ElementAt(t.Cell) + 2).X;
                    t.Seen = new(left + Zoomed(t.At.X), top + Zoomed(t.At.Y), Zoomed(t.At.Width), Zoomed(t.At.Height));
                }
            }
            var shown = _thumbs.FindAll(t => t.Seen.IntersectsWith(near));
            _pictures.OnScreen(this, shown.Select(t => (t.File, t.Path, Math.Max(t.Seen.Width, t.Seen.Height))));
            foreach (var t in shown)
            {
                if (used == _views.Count) { var made = new ThumbView { Enabled = false, Visible = false }; _views.Add(made); _box.Controls.Add(made); }
                _views[used++].Show(t.File, _pictures.For(t.File, t.Path, Math.Max(t.Seen.Width, t.Seen.Height), Use.Tile), t.Seen);
            }
        }
        for (int i = used; i < _views.Count; i++) if (_views[i].Visible) _views[i].Visible = false;
    }

    // It is disabled, so that the box gets the mouse: LinkAt knows where it stands.
    private sealed class ThumbView : Control
    {
        private Entry? _file;
        private Picture? _picture;
        private Color _paper;

        public ThumbView() => SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);

        public void Show(Entry file, Picture? picture, Rectangle at)
        {
            bool same = file == _file && picture?.Bmp == _picture?.Bmp && picture?.Turn == _picture?.Turn && _paper == Twin.Theme.P.Back && at.Size == Size;
            (_file, _picture, _paper) = (file, picture, Twin.Theme.P.Back);
            if (Bounds != at) Bounds = at;
            if (!Visible) Visible = true;
            if (!same) Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var p = Twin.Theme.P;
            int Px(float v) => (int)Math.Round(v * DeviceDpi / 96f);
            g.Clear(p.Back);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            using var path = Gfx.Round(ClientRectangle, Math.Min(Px(6), Math.Min(Width, Height) / 4));
            if (_picture == null) using (var b = new SolidBrush(Twin.Theme.Blend(p.Back, p.Text, 0.06))) g.FillPath(b, path);
            else _picture.Fill(g, path, ClientRectangle);
            bool video = _file != null && Media.IsVideo(_file);
            int size = Px(24);
            if (_picture != null && !video || Width < size || Height < size) return;
            using var icons = new Font(Ui.Icons, Px(_picture == null ? 18 : 12), GraphicsUnit.Pixel);
            var mark = _picture == null ? ClientRectangle : new Rectangle(Width - size - Px(6), Height - size - Px(6), size, size);
            if (_picture != null) using (var b = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillEllipse(b, mark);
            Gfx.Glyph(g, _picture != null ? "\uE768" : video ? "\uE714" : "\uE91B", icons, mark, _picture != null ? Color.White : p.Dim);
        }
    }
}
