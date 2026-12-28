namespace Twin;

// TextEditor: the emoji of EmojiMarks, by Ctrl+1 … 9 (the first nine) and by a button: with the cursor where a list item's words begin, its mark (bullet,
// emoji or number) becomes one and opens a menu: bullet, number or one of them. Ctrl+Down opens it anywhere in Markdown that is edited, Down too on the
// last line. It puts in a date, a table and a divider everywhere; the lists and emoji are offered at the start of an item's words or of a line (EmojiMarks.Lists). The button stands where it covers no words, and never takes the focus.
internal sealed partial class TextEditor
{
    private EmojiButton? _marker;

    public void PutEmoji(int which) => Mark(EmojiMarks.All[which].Emoji);

    private void Mark(string emoji)
    {
        if (Writable) Make(EmojiMarks.Put(_box.Text, _box.SelectionStart, _box.SelectionLength, emoji, _markdown));
    }

    private void UpdateEmojiButton()
    {
        if (Marker() is not var (at, mark, number)) { _marker?.Hide(); return; }
        if (_marker == null) { Controls.Add(_marker = new EmojiButton { Visible = false }); _marker.Click += (_, _) => ShowEmojiMenu(); _marker.MouseLeave += (_, _) => Hover(); }
        if (_marker.Mark != mark || _marker.Number != number) { (_marker.Mark, _marker.Number) = (mark, number); _marker.Invalidate(); }
        if (_marker.Bounds != at) { _marker.Bounds = at; _marker.Invalidate(); }
        if (_marker.Visible) return;
        _marker.Show();
        _marker.BringToFront();
    }

    // Over the item's mark, showing it. Null: no button.
    private (Rectangle At, string? Mark, bool Number)? Marker()
    {
        if (!_markdown || !Writable || Finding || _styling || _making || !_box.Focused || _box.SelectionLength > 0 || Box.Held) return null;
        if (_linesOf != _seen || EmojiMarks.At(_lines, _box.SelectionStart) is not { } item) return null;
        var words = _box.PlaceOf(item.Words);
        int size = Zoomed(20), y = words.Y + (Zoomed(19) - size) / 2;
        if (y < 0 || y + size > _box.ClientSize.Height) return null;
        // a bullet's middle stands before the words; a number is text of its own, covered from its start to them
        int left = words.X - Zoomed(13) - size / 2, width = size;
        if (item.Number >= 0)
        {
            int right = words.X - Zoomed(3);
            left = Math.Min(_box.PlaceOf(item.Number).X - Zoomed(3), right - size);
            width = right - left;
        }
        return (new Rectangle(Math.Max(0, _box.Left + left), _box.Top + y, width, size), item.Mark, item.Number >= 0);
    }

    private void Number()
    {
        if (Writable && EmojiMarks.Number(_box.Text, _box.SelectionStart, _box.SelectionLength) is { } c) Make(c);
    }

    // Down has nowhere to go from the last line: with the button there it opens the menu.
    private bool MenuByDown()
    {
        if (_marker is not { Visible: true } || _box.GetLineFromCharIndex(_box.SelectionStart) != _box.GetLineFromCharIndex(_box.TextLength)) return false;
        ShowEmojiMenu(byKeys: true);
        return true;
    }

    private bool MenuByCtrlDown()
    {
        if (!_markdown || !Writable || _box.SelectionLength > 0) return false;
        ShowEmojiMenu(byKeys: true);
        return true;
    }

    private void ShowEmojiMenu(bool byKeys = false)
    {
        var item = EmojiMarks.At(Lines(), _box.SelectionStart);      // (null: not where an item's words begin)
        bool lists = EmojiMarks.Lists(Lines(), _box.SelectionStart);
        using var menu = new NativeMenu();
        using var dot = Dot(Px(16), Theme.P.Text);
        using var one = Letters(Px(16), Theme.P.Text, "1.");
        using var none = Letters(Px(16), Theme.P.Text, "\u00D7");
        if (item != null)
        {
            menu.Add("New item", () => NewItem(under: false));
            menu.Add("New sub-item", () => NewItem(under: true));
            AddSelectBranch(menu);
            menu.AddSeparator();
        }
        AddInserting(menu);
        if (lists) AddMarks(menu, item != null, dot, one, none);
        _box.Focus();
        // under the button, or under the cursor's line where there is none
        var cursor = _box.GetPositionFromCharIndex(_box.SelectionStart);
        var at = item != null && _marker is { Visible: true } ? _marker.PointToScreen(new Point(0, _marker.Height + Px(2))) : _box.PointToScreen(new Point(cursor.X, cursor.Y + Zoomed(22)));
        menu.Show(FindForm()?.Handle ?? Handle, at, byKeys);
    }

    // What can be put in at the cursor; a table or a divider not where the command does nothing (in code, in a table).
    private void AddInserting(NativeMenu menu)
    {
        bool Takes(MdCmd cmd) => MarkdownEdit.Apply(_box.Text, _box.SelectionStart, _box.SelectionLength, cmd) != null;
        menu.Add("Date…", InsertDate);
        menu.Add("Table", () => _ = Format(MdCmd.Table), Takes(MdCmd.Table));
        menu.Add("Horizontal divider\tCtrl+Shift+H", () => _ = Format(MdCmd.Divider), Takes(MdCmd.Divider));
    }

    // The bullet, the numbered list, none and the emoji. `item`: the cursor is where an item's words begin, else a line of plain words.
    private void AddMarks(NativeMenu menu, bool isItem, Bitmap dot, Bitmap one, Bitmap none)
    {
        void Apply(MdChange? c) { if (Writable && c is { } made) Make(made); }
        menu.AddSeparator();
        menu.Add("Bullet\tCtrl+Shift+8", () => { if (!isItem) Apply(EmojiMarks.Begin(_box.Text, _box.SelectionStart, EmojiMarks.Bullet)); else Mark(EmojiMarks.Bullet); }, icon: dot);
        menu.Add("Numbered list\tCtrl+Shift+7", Number, icon: one);
        if (isItem)
        {
            // (Backspace does the same only at the first level: further in it goes a level back)
            var line = Lines()[LineAt(Lines(), _box.SelectionStart)];
            menu.Add(line.Depth == 0 ? "No list\tBackspace" : "No list", () => Apply(MarkdownEdit.Plain(_box.Text, _box.SelectionStart)), icon: none);
        }
        menu.AddSeparator();
        for (int i = 0; i < EmojiMarks.All.Length; i++)
        {
            var (emoji, label) = EmojiMarks.All[i];
            var glyph = ColorEmoji.Get(emoji, Px(16), Px(16), Theme.P.Text);
            int which = i;
            var key = isItem && i < 9 ? $"\tCtrl+{i + 1}" : "";      // (in a line of plain words the key types the emoji)
            menu.Add($"{(glyph == null ? emoji + "  " : "")}{label}{key}",
                () => { if (!isItem) Apply(EmojiMarks.Begin(_box.Text, _box.SelectionStart, emoji)); else PutEmoji(which); }, icon: glyph?.Picture);
        }
    }

    // The plain bullet's picture, as large as those of the emoji.
    private static Bitmap Dot(int size, Color color)
    {
        var dot = new Bitmap(size, size);
        using var g = Graphics.FromImage(dot);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var fill = new SolidBrush(color);
        float wide = size * 0.375f;
        g.FillEllipse(fill, (size - wide) / 2, (size - wide) / 2, wide, wide);
        return dot;
    }

    // And those of the numbered list and of none.
    private static Bitmap Letters(int size, Color color, string letters)
    {
        var one = new Bitmap(size, size);
        using var g = Graphics.FromImage(one);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var font = new Font(Ui.Text, size * 0.75f, GraphicsUnit.Pixel);
        using var fill = new SolidBrush(color);
        using var middle = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(letters, font, fill, new RectangleF(0, 0, size, size), middle);
        return one;
    }

    private sealed class EmojiButton : Control
    {
        private bool _over;
        public string? Mark;      // of the item: its emoji or number; null: the plain bullet
        public bool Number;

        public EmojiButton()
        {
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            Cursor = Cursors.Hand;
        }

        private int Px(float v) => (int)Math.Round(v * DeviceDpi / 96f);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var p = Twin.Theme.P;
            g.Clear(p.Back);
            var all = new Rectangle(0, 0, Width - 1, Height - 1);
            Gfx.FillRound(g, Twin.Theme.Blend(p.Dialog, p.Text, _over ? 0.14 : 0.05), all, Px(5));
            Gfx.StrokeRound(g, Twin.Theme.Blend(p.Stroke, p.Text, 0.14), all, Px(5));
            const TextFormatFlags Middle = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            if (Number)
            {
                using var font = new Font(Ui.Text, Height * 0.65f, GraphicsUnit.Pixel);      // (as large as the text's)
                TextRenderer.DrawText(g, Mark, font, ClientRectangle, p.Text, Middle);
            }
            else if (Mark != null && ColorEmoji.Get(Mark, Width - Px(4), Height - Px(4), p.Text) is { } glyph)
                g.DrawImageUnscaled(glyph.Picture, (Width - glyph.Picture.Width) / 2, (Height - glyph.Picture.Height) / 2);
            else
            {
                using var dot = Dot(Height * 2 / 3, p.Text);
                g.DrawImageUnscaled(dot, (Width - dot.Width) / 2, (Height - dot.Height) / 2);
            }
        }

        protected override void OnMouseEnter(EventArgs e) { _over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _over = false; Invalidate(); base.OnMouseLeave(e); }
    }
}
