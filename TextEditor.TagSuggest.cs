namespace Twin;

// TextEditor: with the cursor behind a "#" or in a tag while editing, the text's other tags are offered in a list under it; it never takes the focus. Where
// that is and what is offered: MarkdownTags. A list that typing or a click opened has the keys: Up / Down, Enter or Tab takes one. One that the cursor only walked
// into by the keys leaves them to the text, so arrows pass through tags; Ctrl+Space or a click takes from it. Esc closes it until the cursor has left that tag.
internal sealed partial class TextEditor
{
    private TagList? _suggest;
    private bool _suggestKeys;          // the list has the keys (no row is lit when it has not)
    private int _suggestFrom;           // where the tag under the cursor begins
    private int _suggestCursor = -1;    // the cursor the list is for
    private int _suggestOff = -1;       // the tag Esc closed it for
    private Point _suggestAt;           // and where the tag was seen

    internal IReadOnlyList<string> Suggested => _suggest?.Items ?? [];
    internal int SuggestedRow => _suggest?.Selected ?? -1;      // the lit one (-1: none)

    // The text has been typed into.
    private void SuggestTyped()
    {
        if (!_making && !_undoing) Suggest(typed: true);
    }

    private void SuggestMoved()
    {
        if (_box.TextLength != _seen.Length || _box.SelectionStart == _suggestCursor && _box.SelectionLength == 0) return;      // (typing: Typed comes)
        Suggest(typed: false);
    }

    private void Suggest(bool typed)
    {
        int at = _box.SelectionStart;
        _suggestCursor = at;
        if (!_markdown || !Edits || !Writable || _box.SelectionLength > 0 || MarkdownTags.Typing(Lines(), at) is not var (start, _, part))
        {
            CloseSuggestions();
            _suggestOff = -1;
            return;
        }
        if (start != _suggestOff) _suggestOff = -1;
        var offered = _suggestOff < 0 ? MarkdownTags.Offered(Lines(), start, part) : [];
        if (offered.Count == 0) { HideSuggestions(); return; }
        if (_suggest == null)
        {
            _suggest = new TagList { Visible = false };
            _suggest.Picked += TakeSuggestion;
            Controls.Add(_suggest);
        }
        // (put there by the mouse: nothing to walk on through, so the keys are the list's, as after typing)
        bool keys = typed || !_keyed && _clicked;
        _suggestKeys = keys;
        _suggestFrom = start;
        _suggestAt = _box.PlaceOf(start);
        _suggest.Set(offered, lit: keys);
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

    // A click where the cursor already stood moves nothing, but says the same: the list takes the keys.
    private void SuggestClicked()
    {
        if (!_keyed && !_suggestKeys && _suggest is { Items.Count: > 0 }) Suggest(typed: false);
    }

    private void SuggestScrolled()
    {
        if (_suggest is { Items.Count: > 0 } && _box.PlaceOf(Math.Min(_suggestFrom, _box.TextLength)) != _suggestAt) HideSuggestions();
    }

    private void HideSuggestions()
    {
        _suggestKeys = false;
        _suggest?.Hide();
        _suggest?.Set([], lit: false);
    }

    private void CloseSuggestions()
    {
        HideSuggestions();
        _suggestCursor = -1;
    }

    internal bool SuggestKey(Keys key)
    {
        // (also brings back a list that Esc or a scroll has taken)
        if (key == (Keys.Control | Keys.Space) && Edits && MarkdownTags.Typing(Lines(), _box.SelectionStart) != null)
        {
            _suggestOff = -1;
            Suggest(typed: true);
            return true;
        }
        if (_suggest is not { Items.Count: > 0 } list) return false;
        if (key == Keys.Escape)
        {
            _suggestOff = _suggestFrom;
            HideSuggestions();
            return true;
        }
        if (!_suggestKeys) return false;
        switch (key)
        {
            case Keys.Up: list.Move(-1); return true;
            case Keys.Down: list.Move(1); return true;
            case Keys.Enter or Keys.Tab: TakeSuggestion(list.Items[list.Selected]); return true;
        }
        return false;
    }

    // The whole of the tag under the cursor becomes the one taken.
    private void TakeSuggestion(string tag)
    {
        var typing = MarkdownTags.Typing(Lines(), _box.SelectionStart);
        HideSuggestions();
        if (typing is not var (start, length, _)) return;
        _suggestOff = start;      // (done with: nothing longer is offered at once)
        Make(new(start, length, tag, start + tag.Length, 0));
        _suggestCursor = _box.SelectionStart;
    }

    private sealed class TagList : Control
    {
        public event Action<string>? Picked;
        public IReadOnlyList<string> Items { get; private set; } = [];
        public int Selected { get; private set; }      // the lit row: the one under the mouse, else that of the keys (-1: none)
        private int _byKeys = -1;
        private int _first;
        private const int Most = 8;
        private int _rows = Most;      // as many as are shown

        public TagList()
        {
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Default;      // (as in a menu, not the I-beam of the text)
        }

        private int Px(float v) => (int)Math.Round(v * DeviceDpi / 96f);
        private int RowHeight => Px(MenuLook.Row);

        public void Set(IReadOnlyList<string> items, bool lit)
        {
            Items = items;
            _first = 0;
            Selected = _byKeys = lit ? 0 : -1;
            _rows = Most;
            Invalidate();
        }

        public Size Wanted()
        {
            using var font = MenuFont();
            int wide = Items.Max(t => TextRenderer.MeasureText(t[1..], font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width) + Px(2 * MenuLook.TextAt);
            return new(Math.Clamp(wide, Px(96), Px(320)), Math.Min(Most, Items.Count) * RowHeight + 2 * Px(MenuLook.Pad));
        }

        // The height with whole rows that fits into `room` (one row at least).
        public int Fit(int room)
        {
            _rows = Math.Clamp((room - 2 * Px(MenuLook.Pad)) / RowHeight, 1, Math.Max(1, Math.Min(Most, Items.Count)));
            return _rows * RowHeight + 2 * Px(MenuLook.Pad);
        }

        public void Move(int by)
        {
            Selected = _byKeys = (Selected + by + Items.Count) % Items.Count;
            _first = Math.Clamp(_first, Math.Max(0, Selected - _rows + 1), Selected);
            Invalidate();
        }

        private Font MenuFont() => new(SystemFonts.MenuFont!.FontFamily, Px(MenuLook.Font), GraphicsUnit.Pixel);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            MenuLook.Frame(g, ClientRectangle, Twin.Theme.P.Back, Px(8));
            using var font = MenuFont();
            for (int i = _first; i < Math.Min(Items.Count, _first + _rows); i++)
            {
                var row = new Rectangle(Px(MenuLook.Side), Px(MenuLook.Pad) + (i - _first) * RowHeight, Width - 2 * Px(MenuLook.Side), RowHeight);
                if (i == Selected) Gfx.FillRound(g, MenuLook.Lit, row, MenuLook.Round);
                TextRenderer.DrawText(g, Items[i][1..], font, Rectangle.FromLTRB(Px(MenuLook.TextAt), row.Top, Width - Px(MenuLook.TextAt), row.Bottom), MenuLook.Text, TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
        }

        private int RowAt(Point p) => p.Y < Px(MenuLook.Pad) ? -1 : _first + (p.Y - Px(MenuLook.Pad)) / RowHeight is var i && i < Math.Min(Items.Count, _first + _rows) ? i : -1;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (RowAt(e.Location) is var i and >= 0 && i != Selected) { Selected = i; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (Selected != _byKeys) { Selected = _byKeys; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && RowAt(e.Location) is var i and >= 0) Picked?.Invoke(Items[i]);
        }
    }
}
