namespace Twin;

// TextEditor: while a tag is typed, the other tags of the text are offered in a list under it: Up / Down, Enter or Tab (or a click) takes one, Esc closes
// it. It opens with a typed "#" and never takes the focus. Where a tag can be typed and what is offered: MarkdownTags.
internal sealed partial class TextEditor
{
    private TagList? _suggest;
    private int _suggestLine = -1;      // the line the list is open for (-1: it is closed)
    private int _suggestFrom;           // where the tag being typed begins
    private Point _suggestAt;           // and where that was seen

    internal IReadOnlyList<string> Suggested => _suggestLine >= 0 ? _suggest!.Items : [];

    // The text has been typed into; `grew`: something came in.
    private void SuggestTyped(bool grew)
    {
        if (!_markdown || !Writable || _making || _undoing || _box.SelectionLength > 0) return;
        var lines = Lines();
        int at = _box.SelectionStart;
        if (MarkdownTags.Typing(lines, at) is not var (start, typed) || !(_suggestLine == LineAt(lines, start) || grew && typed == "#")) { CloseSuggestions(); return; }
        var offered = MarkdownTags.Offered(lines, start, typed);
        if (offered.Count == 0)
        {
            // (stays open out of sight: a letter deleted brings it back)
            _suggestLine = LineAt(lines, start);
            _suggest?.Hide();
            _suggest?.Set([]);
            return;
        }
        if (_suggest == null)
        {
            _suggest = new TagList { Visible = false };
            _suggest.Picked += TakeSuggestion;
            Controls.Add(_suggest);
        }
        _suggestLine = LineAt(lines, start);
        _suggestFrom = start;
        _suggestAt = _box.PlaceOf(start);
        _suggest.Set(offered);
        var size = _suggest.Wanted();
        // under the line if all of it fits there, else over it if it does, else on the roomier side with as many rows as fit: never cut off
        int under = _box.Top + _suggestAt.Y + Zoomed(22), over = _box.Top + _suggestAt.Y - Px(2);
        int below = Height - Px(4) - under, above = over - BarHeight;
        bool down = size.Height <= below || size.Height > above && below >= above;
        size.Height = _suggest.Fit(down ? below : above);
        int x = Math.Clamp(_box.Left + _suggestAt.X, 0, Math.Max(0, Width - size.Width));
        _suggest.Bounds = new(new Point(x, down ? under : over - size.Height), size);
        _suggest.Show();
        _suggest.BringToFront();
        _suggest.Invalidate();
    }

    private void SuggestMoved()
    {
        if (_suggestLine < 0 || _box.TextLength != _seen.Length) return;      // (typing: Typed comes)
        var lines = Lines();
        if (_box.SelectionLength > 0 || MarkdownTags.Typing(lines, _box.SelectionStart) is not var (start, _) || LineAt(lines, start) != _suggestLine) CloseSuggestions();
    }

    private void SuggestScrolled()
    {
        if (_suggest is { Visible: true } && _box.PlaceOf(Math.Min(_suggestFrom, _box.TextLength)) != _suggestAt) CloseSuggestions();
    }

    private void CloseSuggestions()
    {
        _suggestLine = -1;
        _suggest?.Hide();
        _suggest?.Set([]);
    }

    private bool SuggestKey(Keys key)
    {
        if (_suggest is not { Items.Count: > 0 } list || _suggestLine < 0) return false;
        switch (key)
        {
            case Keys.Up: list.Move(-1); return true;
            case Keys.Down: list.Move(1); return true;
            case Keys.Enter or Keys.Tab: TakeSuggestion(list.Items[list.Selected]); return true;
            case Keys.Escape: CloseSuggestions(); return true;
        }
        return false;
    }

    private void TakeSuggestion(string tag)
    {
        int at = _box.SelectionStart;
        var typing = MarkdownTags.Typing(Lines(), at);
        CloseSuggestions();
        if (typing is var (start, _)) Make(new(start, at - start, tag, start + tag.Length, 0));
    }

    private sealed class TagList : Control
    {
        public event Action<string>? Picked;
        public IReadOnlyList<string> Items { get; private set; } = [];
        public int Selected { get; private set; }
        private int _first;
        private const int Most = 8;
        private int _rows = Most;      // as many as are shown

        public TagList()
        {
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
        }

        private int Px(float v) => (int)Math.Round(v * DeviceDpi / 96f);
        private int RowHeight => Px(24);

        public void Set(IReadOnlyList<string> items)
        {
            Items = items;
            Selected = _first = 0;
            _rows = Most;
            Invalidate();
        }

        public Size Wanted()
        {
            using var font = Ui.Font(Px(13));
            int wide = Items.Max(t => TextRenderer.MeasureText(t, font, Size.Empty, TextFormatFlags.NoPrefix).Width) + Px(20);
            return new(Math.Clamp(wide, Px(140), Px(320)), Math.Min(Most, Items.Count) * RowHeight + Px(8));
        }

        // The height with whole rows that fits into `room` (one row at least).
        public int Fit(int room)
        {
            _rows = Math.Clamp((room - Px(8)) / RowHeight, 1, Math.Max(1, Math.Min(Most, Items.Count)));
            return _rows * RowHeight + Px(8);
        }

        public void Move(int by)
        {
            Selected = (Selected + by + Items.Count) % Items.Count;
            _first = Math.Clamp(_first, Math.Max(0, Selected - _rows + 1), Selected);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var p = Twin.Theme.P;
            g.Clear(p.Dialog);
            using var font = Ui.Font(Px(13));
            for (int i = _first; i < Math.Min(Items.Count, _first + _rows); i++)
            {
                var row = new Rectangle(Px(4), Px(4) + (i - _first) * RowHeight, Width - Px(8), RowHeight);
                if (i == Selected) Gfx.FillRound(g, Twin.Theme.Blend(p.Dialog, p.Accent, 0.3), row, Px(4));
                TextRenderer.DrawText(g, Items[i], font, Rectangle.FromLTRB(row.Left + Px(6), row.Top, row.Right, row.Bottom), p.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
            using var edge = new SolidBrush(Twin.Theme.Blend(p.Stroke, p.Text, 0.14));
            int thin = Math.Max(1, Px(1));
            g.FillRectangles(edge, new Rectangle[] { new(0, 0, Width, thin), new(0, Height - thin, Width, thin), new(0, 0, thin, Height), new(Width - thin, 0, thin, Height) });
        }

        private int RowAt(Point p) => p.Y < Px(4) ? -1 : _first + (p.Y - Px(4)) / RowHeight is var i && i < Math.Min(Items.Count, _first + _rows) ? i : -1;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (RowAt(e.Location) is var i and >= 0 && i != Selected) { Selected = i; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && RowAt(e.Location) is var i and >= 0) Picked?.Invoke(Items[i]);
        }
    }
}
