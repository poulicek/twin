namespace Twin;

// TextEditor: tags (MarkdownTags) stand in colour; a click on one, while reading and while editing, shows only the lines with it (MarkdownFilter),
// another one adds its lines, the same one again takes them away. The host's header has a button with a menu of the text's tags (ShowTagMenu). Esc clears
// the filter before it means anything else. While filtered the folds are not applied, and no change may take an unseen line with it.
internal sealed partial class TextEditor
{
    private readonly MarkdownFilter _filter = new();
    private List<string> _tagNames = new();      // of the text, and those chosen

    internal bool Filtered => _filter.On;
    public IReadOnlyList<string> FilterTags => _filter.Tags;
    public IReadOnlyList<string> TagNames => _tagNames;

    // Not seen: filtered out, or else folded.
    private bool Hidden(int line) => _filter.On ? _filter.Hidden(line) : _folds.Hidden(line);
    private bool AnyHidden => _filter.On || _folds.Any;

    // Folds and filter go with the text.
    private void FollowHidden(List<MdLine> lines)
    {
        _folds.Follow(lines);
        _filter.Follow(lines, _filter.On && lines.Count > 0 ? LineAt(lines, _box.SelectionStart) : -1);
    }

    // The host is told when its button is to come, go or look another way.
    private void UpdateTags()
    {
        var tags = _markdown && !_loading ? MarkdownTags.All(Lines(), _filter.Tags) : new();
        if (tags.SequenceEqual(_tagNames)) return;
        _tagNames = tags;
        StatusChanged?.Invoke();
    }

    // The text's tags with a check at the chosen ones; a pick adds or takes one.
    public void ShowTagMenu(Point screen)
    {
        using var menu = new NativeMenu();
        foreach (var tag in _tagNames)
        {
            var name = tag;
            menu.Add(name, () => { ToggleTag(name); _box.Focus(); }, isChecked: _filter.Chosen(name));
        }
        menu.AddSeparator();
        menu.Add("Clear filter\tEsc", () => { ClearFilter(); _box.Focus(); }, _filter.On);
        menu.Show(FindForm()?.Handle ?? Handle, screen);
    }

    internal void ToggleTag(string tag)
    {
        if (!_markdown || _loading) return;
        Filter(() => _filter.Toggle(Lines(), tag));
    }

    // False: there was none.
    public bool ClearFilter()
    {
        if (!_filter.On) return false;
        Filter(_filter.Clear);
        return true;
    }

    // Another filter: the cursor comes out of what is hidden, its line stays where it is seen if it can.
    private void Filter(Action change)
    {
        FollowHidden(Lines());
        int keep = LineAt(_lines, _box.SelectionStart);
        int y = _box.PlaceOf(_lines[keep].Start).Y;
        _box.Hold(true);
        try
        {
            if (_box.SelectionLength > 0) During(Own.Making, () => _box.Select(_box.SelectionStart, 0));
            change();
            if (OutOfFolds(_box.SelectionStart, true) is var to && to != _box.SelectionStart) During(Own.Making, () => _box.Select(_at = to, 0));
            _listStands = null; _linksOf = null;
            Restyle(true);
        }
        finally { _box.Hold(false); }
        Relook(Anew.Columns | Anew.Rules);
        if (keep < _lines.Count && !Hidden(keep) && y >= 0 && y < _box.ClientSize.Height) _box.GoTo(_box.ScrollAt.Y + _box.PlaceOf(_lines[keep].Start).Y - y);
        else _box.BringInSight();
        UpdateTags();
        CursorMoved();
        // once more: with a heading filtered out the box has been seen to draw the words after it at its size until they are painted again
        Restyle(true);
        Relook(Anew.Columns | Anew.Strip | Anew.Rules);
        StatusChanged?.Invoke();
    }

    // The tag at a point of the box.
    internal string? TagAt(Point p)
    {
        if (!_markdown || _linesOf.Length != _box.TextLength || !_box.ClientRectangle.Contains(p) || LineOver(p) is not (var n and >= 0) || Hidden(n)) return null;
        var l = _lines[n];
        foreach (var t in MarkdownTags.Of(l))
            for (int i = l.Start + t.Start; i < l.Start + t.Start + t.Length; i++)
            {
                Point from = _box.PlaceOf(i), to = _box.PlaceOf(i + 1);
                int right = to.Y == from.Y && to.X > from.X ? to.X : from.X + Zoomed(8);      // (the last one before a wrap)
                if (p.X >= from.X && p.X < right && p.Y >= from.Y && p.Y < from.Y + Zoomed(MarkdownLayout.ClickRow(l.Block))) return t.Name;
            }
        return null;
    }

    private bool PressedTag(Point p)
    {
        if (TagAt(p) is not { } tag) return false;
        _box.Focus();
        _clicked = true;
        ToggleTag(tag);
        return true;
    }

    // May the selection (or a stretch) be replaced by `with` without taking an unseen line with it? Says why not.
    private bool Allowed(int start, int length, string with)
    {
        if (!_filter.On) return true;
        FollowHidden(Lines());
        if (MarkdownFilter.Keeps(_box.Text, n => _filter.Hidden(n), start, length, with)) return true;
        Say("That would change hidden lines: clear the filter (Esc) first");
        return false;
    }

    // The selection without the unseen lines at its ends (the box widens a selection over them).
    private (int Start, int Length) SeenSelection()
    {
        var lines = Lines();
        FollowHidden(lines);
        int start = _box.SelectionStart, end = start + _box.SelectionLength;
        for (int n = LineAt(lines, start); start < end && Hidden(n) && n + 1 < lines.Count; n++) start = Math.Min(end, lines[n + 1].Start);
        while (start < end && LineAt(lines, end - 1) is var last && Hidden(last)) end = Math.Max(start, lines[last].Start);
        return (start, end - start);
    }

    // Keys beside lines filtered out: nothing unseen is deleted or joined to what is seen.
    private bool FilterKey(Keys key)
    {
        if (!_filter.On || !Writable) return false;
        var code = key & Keys.KeyCode;
        if (code is not (Keys.Back or Keys.Delete or Keys.Enter) || (key & Keys.Alt) != 0 || (key & Keys.Shift) != 0 && code != Keys.Enter) return false;
        int at = _box.SelectionStart;
        if (_box.SelectionLength > 0)
        {
            var (start, length) = SeenSelection();
            var with = code == Keys.Enter ? "\n" : "";
            if (length > 0 && Allowed(start, length, with)) Make(new(start, length, with, start + with.Length, 0));
            return true;
        }
        var lines = Lines();
        FollowHidden(lines);
        int n = LineAt(lines, at);
        var l = lines[n];
        int begin = _markdown ? MarkdownKeys.Place(_box.Text, lines, l.Start) : l.Start;
        if (code == Keys.Back && at <= begin && Hidden(n - 1)) return true;
        if (at != EndOf(n) || !Hidden(n + 1)) return false;
        if (code == Keys.Delete) return true;
        if (code != Keys.Enter) return false;
        Make((key == Keys.Enter ? MarkdownEdit.NewItem(_box.Text, at, under: false) : null) ?? new(at, 0, "\n", at + 1, 0));
        return true;
    }

    // What the box did by itself (text dragged about) and took unseen lines with it is taken back.
    private void GuardHidden(List<MdLine> before, string was, string now)
    {
        if (!_filter.On || _making || _undoing || was != _linesOf || !ReferenceEquals(before, _lines) || !IsHandleCreated) return;
        if (!MarkdownFilter.Keeps(was, n => _filter.Hidden(n), 0, was.Length, now)) BeginInvoke(() => { UndoRedo(_box.Undo); Say("That would change hidden lines: clear the filter (Esc) first"); });
    }

    private static Color TagBack => Theme.Blend(Theme.P.Back, Theme.P.Accent, 0.16);

    // The tags of a painted line.
    private void PaintTags(MdLine l)
    {
        foreach (var t in MarkdownTags.Of(l))
        {
            _box.Select(l.Start + t.Start, t.Length);
            _box.Format(null, 0, Theme.P.Accent, TagBack, MdLook.None);
        }
    }

    // The tags of the text as buttons in a row; those chosen are lit. What has no room is in the menu behind "…".
    internal sealed class TagBar : Control
    {
        public event Action<string>? Picked;
        public event Action? Cleared;

        private List<string> _tags = new(), _chosen = new();
        private readonly List<(Rectangle At, string? Tag, string Text, bool Lit)> _chips = new();      // Tag null: "…" or "Show all"
        private int _over = -1;

        public TagBar()
        {
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Default;
            Twin.Theme.Changed += Invalidate;
        }

        protected override void Dispose(bool disposing) { if (disposing) Twin.Theme.Changed -= Invalidate; base.Dispose(disposing); }

        private int Px(float v) => (int)Math.Round(v * DeviceDpi / 96f);

        public void Set(IReadOnlyList<string> tags, IReadOnlyList<string> chosen)
        {
            if (_tags.SequenceEqual(tags) && _chosen.SequenceEqual(chosen)) return;
            (_tags, _chosen) = (tags.ToList(), chosen.ToList());
            Place();
        }

        internal IEnumerable<(string Text, bool Lit)> Shown => _chips.Select(c => (c.Text, c.Lit));

        private const TextFormatFlags Flat = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        private void Place()
        {
            _chips.Clear(); _over = -1;
            using var font = Ui.Font(Px(12));
            int Wide(string s) => TextRenderer.MeasureText(s, font, Size.Empty, Flat).Width + Px(16);
            int x = Px(8), y = Px(4), high = Px(22), gap = Px(6);
            const string All = "Show all", More = "…";
            int right = Width - Px(8) - (_chosen.Count > 0 ? Wide(All) + gap : 0);
            bool Lit(string t) => _chosen.Contains(t, MarkdownTags.Same);
            for (int i = 0; i < _tags.Count; i++)
            {
                int w = Wide(_tags[i]);
                if (x + w > right - (i + 1 < _tags.Count ? Wide(More) + gap : 0)) { _chips.Add((new(x, y, Wide(More), high), null, More, _tags.Skip(i).Any(Lit))); x += Wide(More) + gap; break; }
                _chips.Add((new(x, y, w, high), _tags[i], _tags[i], Lit(_tags[i])));
                x += w + gap;
            }
            if (_chosen.Count > 0) _chips.Add((new(Math.Max(x, right + gap), y, Wide(All), high), null, All, false));
            Invalidate();
        }

        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Place(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var p = Twin.Theme.P;
            g.Clear(p.Back);
            using var font = Ui.Font(Px(12));
            for (int i = 0; i < _chips.Count; i++)
            {
                var (at, _, text, lit) = _chips[i];
                var all = new Rectangle(at.X, at.Y, at.Width - 1, at.Height - 1);
                var fill = lit ? Twin.Theme.Blend(p.Back, p.Accent, i == _over ? 0.5 : 0.38) : Twin.Theme.Blend(p.Dialog, p.Text, i == _over ? 0.14 : 0.05);
                Gfx.FillRound(g, fill, all, Px(11));
                Gfx.StrokeRound(g, lit ? p.Accent : Twin.Theme.Blend(p.Stroke, p.Text, 0.14), all, Px(11));
                TextRenderer.DrawText(g, text, font, at, p.Text, Flat | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            Gfx.Line(g, p.Stroke, 0, Height - 1, Width, Height - 1);
        }

        private int At(Point p) => _chips.FindIndex(c => c.At.Contains(p));

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int now = At(e.Location);
            if (now == _over) return;
            _over = now; Cursor = now >= 0 ? Cursors.Hand : Cursors.Default; Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _over = -1; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) Press(At(e.Location));
        }

        private void Press(int i)
        {
            if (i < 0) return;
            var (at, tag, text, _) = _chips[i];
            if (tag != null) Picked?.Invoke(tag);
            else if (text != "…") Cleared?.Invoke();
            else
            {
                using var menu = new NativeMenu();
                foreach (var t in _tags.Where(t => !_chips.Exists(c => c.Tag == t)))
                {
                    var name = t;
                    menu.Add(name.Replace("&", "&&"), () => Picked?.Invoke(name), isChecked: _chosen.Contains(name, MarkdownTags.Same));
                }
                menu.Show(FindForm()?.Handle ?? Handle, PointToScreen(new Point(at.X, at.Bottom + Px(2))));
            }
        }
    }
}
