namespace Twin;

// TextEditor: the emoji of EmojiMarks, by Ctrl+1 … 9 (the first nine) and by a button: with the cursor where an empty list item's words begin, its mark (bullet,
// emoji or number) becomes one (of an item with words only a click on the mark does) and opens the menu of the item: what can be done with it, bullet, number or one of them; Ctrl+Down where an empty item's
// words begin opens it too, Down as well on the last line. Another menu, Ctrl+. anywhere in Markdown that is edited, only puts in: a date, a table, a divider. The button stands where it covers no words, and never takes the focus.
internal sealed partial class TextEditor
{
    // Of the button over an item's mark and of the "+" alike, which has to fit the room at the end of its list.
    private const int ButtonSize = MarkdownSpacing.Space + MarkdownSpacing.Tail;
    private EmojiButton? _marker;
    private int _markClicked = -1;      // where the cursor stands after a click on an item's mark: the button stays there while it does (-1: none)

    public void PutEmoji(int which) => Mark(EmojiMarks.All[which].Emoji);

    private void Mark(string emoji)
    {
        if (Writable) Make(EmojiMarks.Put(_box.Text, _box.SelectionStart, _box.SelectionLength, emoji));
    }

    private void UpdateEmojiButton()
    {
        // (its button and a "+" are never seen together; not while the box is worked on: this comes again after it)
        if (MarkDue() != _markDue && !_styling && !_making && InStep) { _markDue = !_markDue; PlaceList(); PlacePluses(); }
        if (Marker() is not var (at, mark, number) || !_markDue) { _marker?.Hide(); return; }
        if (_marker == null) { Controls.Add(_marker = new EmojiButton { Visible = false }); _marker.Click += (_, _) => ShowEmojiMenu(); _marker.MouseLeave += (_, _) => Hover(); DragByButton(_marker); }
        if (_marker.Mark != mark || _marker.Number != number) { (_marker.Mark, _marker.Number) = (mark, number); _marker.Invalidate(); }
        if (_marker.Bounds != at) { _marker.Bounds = at; _marker.Invalidate(); }
        if (_marker.Visible) return;
        _marker.Show();
        _marker.BringToFront();
    }

    private bool _markDue;      // as the "+" were last placed

    // Is the button to be seen, but for a mouse button being down? (An item with words keeps its mark as it is until it is clicked: by the cursor alone no button comes.)
    private bool MarkDue() => MarkPlace() != null && (_box.SelectionStart == _markClicked || EmojiMarks.Empty(_lines, _box.SelectionStart));

    // Over the item's mark, showing it. Null: no button.
    private (Rectangle At, string? Mark, bool Number)? Marker() => _styling || _making || Box.Held ? null : MarkPlace();

    private (Rectangle At, string? Mark, bool Number)? MarkPlace()
    {
        if (!Writable || Finding || !_box.Focused || _box.SelectionLength > 0 || _drag != null) return null;
        if (_linesOf != _seen || EmojiMarks.At(_lines, _box.SelectionStart) is not { } item) return null;
        var at = OverMark(item.Words, item.Number);
        if (at.Top < _box.Top || at.Bottom > _box.Top + _box.ClientSize.Height) return null;
        return (at, item.Mark, item.Number >= 0);
    }

    // Where the button of an item stands, over its mark.
    private Rectangle OverMark(int itemWords, int itemNumber)
    {
        var words = _box.PlaceOf(itemWords);
        int size = Zoomed(ButtonSize), y = words.Y + MarkMiddle(itemWords) - size / 2;
        // a bullet's middle stands before the words; a number is text of its own, covered from its start to them
        int left = words.X - Zoomed(13) - size / 2, width = size;
        if (itemNumber >= 0)
        {
            int right = words.X - Zoomed(3);
            left = Math.Min(_box.PlaceOf(itemNumber).X - Zoomed(3), right - size);
            width = right - left;
        }
        return new Rectangle(Math.Max(0, _box.Left + left), _box.Top + y, width, size);
    }

    private void Number()
    {
        if (Writable && EmojiMarks.Number(_box.Text, _box.SelectionStart, _box.SelectionLength) is { } c) Make(c);
    }

    // Down has nowhere to go from the last line: at the start of an item's words there it opens the menu.
    private bool MenuByDown()
    {
        if (Marker() == null || _box.GetLineFromCharIndex(_box.SelectionStart) != _box.GetLineFromCharIndex(_box.TextLength)) return false;
        ShowEmojiMenu(byKeys: true);
        return true;
    }

    // At the start of an empty item's words.
    private bool MenuByCtrlDown()
    {
        if (!Writable || _box.SelectionLength > 0 || !EmojiMarks.Empty(Lines(), _box.SelectionStart)) return false;
        ShowEmojiMenu(byKeys: true);
        return true;
    }

    // Of what can be put in, under the cursor.
    private bool MenuByKey()
    {
        if (!Writable || _box.SelectionLength > 0) return false;
        using var menu = new NativeMenu();
        AddInserting(menu);
        _box.Focus();
        var cursor = _box.GetPositionFromCharIndex(_box.SelectionStart);
        menu.Show(FindForm()?.Handle ?? Handle, _box.PointToScreen(new Point(cursor.X, cursor.Y + Zoomed(22))), byKeys: true);
        return true;
    }

    private void ShowEmojiMenu(bool byKeys = false)
    {
        if (EmojiMarks.At(Lines(), _box.SelectionStart) is not { } item) return;      // (not where an item's words begin)
        using var menu = new NativeMenu();
        using var bullet = Sign(Px(16), MdCmd.Bullet);
        using var one = Sign(Px(16), MdCmd.Number);
        using var add = Glyph(Px(16), "\uE710");
        using var under = Sign(Px(16), MdCmd.Indent);
        using var select = Glyph(Px(16), "\uE8B3");
        using var none = Letters(Px(16), Theme.P.Text, "\u00D7");
        using var remove = Glyph(Px(16), "\uE74D");
        menu.Add("New item", () => NewItem(under: false), icon: add);
        menu.Add("New sub-item", () => NewItem(under: true), icon: under);
        AddSelectBranch(menu, select);
        if (Writable && MarkdownEdit.Remove(_box.Text, _box.SelectionStart) is { } gone) menu.Add("Remove", () => Make(gone), icon: remove);
        AddMarks(menu, bullet, one, none);
        _box.Focus();
        // under the item's mark (where the button is, or would be)
        var over = OverMark(item.Words, item.Number);
        MenuOpener.Lit(on => { if (_marker != null) _marker.Open = on; }, () => menu.Show(FindForm()?.Handle ?? Handle, PointToScreen(new Point(over.Left, over.Bottom + Px(2))), byKeys));
    }

    // What can be put in at the cursor; a table or a divider not where the command does nothing (in code, in a table).
    private void AddInserting(NativeMenu menu)
    {
        bool Takes(MdCmd cmd) => MarkdownEdit.Apply(_box.Text, _box.SelectionStart, _box.SelectionLength, cmd) != null;
        using var date = Glyph(Px(16), "\uE787");      // a calendar
        using var table = Sign(Px(16), MdCmd.Table);
        using var divider = Sign(Px(16), MdCmd.Divider);
        menu.Add("Date…", InsertDate, icon: date);
        menu.Add("Table", () => _ = Format(MdCmd.Table), Takes(MdCmd.Table), icon: table);
        menu.Add("Horizontal divider\tCtrl+Shift+H", () => _ = Format(MdCmd.Divider), Takes(MdCmd.Divider), icon: divider);
    }

    // The bullet, the numbered list, none and the emoji, for the item whose words the cursor is at.
    private void AddMarks(NativeMenu menu, Bitmap bullet, Bitmap one, Bitmap none)
    {
        void Apply(MdChange? c) { if (Writable && c is { } made) Make(made); }
        menu.AddSeparator();
        menu.Add("Bullet\tCtrl+Shift+8", () => Mark(EmojiMarks.Bullet), icon: bullet);
        menu.Add("Numbered list\tCtrl+Shift+7", Number, icon: one);
        // (Backspace does the same only at the first level: further in it goes a level back)
        var line = Lines()[MarkdownStyle.LineAt(Lines(), _box.SelectionStart)];
        menu.Add(line.Depth == 0 ? "No list\tBackspace" : "No list", () => Apply(MarkdownEdit.Plain(_box.Text, _box.SelectionStart)), icon: none);
        menu.AddSeparator();
        for (int i = 0; i < EmojiMarks.All.Length; i++)
        {
            var (emoji, label) = EmojiMarks.All[i];
            var glyph = ColorEmoji.Get(emoji, Px(16), Px(16), Theme.P.Text);
            int which = i;
            var key = i < 9 ? $"\tCtrl+{i + 1}" : "";
            menu.Add($"{(glyph == null ? emoji + "  " : "")}{label}{key}", () => PutEmoji(which), icon: glyph?.Picture);
        }
    }

    // The plain bullet's picture, as large as those of the emoji, or with a dot `wide` across. Each pixel is as inked as much of it lies in the circle, so
    // that the dot is the same from all four sides (Windows' own smoothing is not).
    private static Bitmap Dot(int size, Color color, float wide = 0)
    {
        var dot = new Bitmap(size, size);
        float middle = size / 2f, radius = (wide > 0 ? wide : size * 0.375f) / 2;
        const int Parts = 8;
        for (int x = 0; x < size; x++)
            for (int y = 0; y < size; y++)
            {
                int inside = 0;
                for (int i = 0; i < Parts; i++)
                    for (int j = 0; j < Parts; j++)
                    {
                        float dx = x + (i + 0.5f) / Parts - middle, dy = y + (j + 0.5f) / Parts - middle;
                        if (dx * dx + dy * dy <= radius * radius) inside++;
                    }
                if (inside > 0) dot.SetPixel(x, y, Color.FromArgb(255 * inside / (Parts * Parts), color));
            }
        return dot;
    }

    // A command's sign as the bar over a selection shows it, and one of Windows' icon font.
    private static Bitmap Sign(int size, MdCmd cmd)
    {
        var (sign, _, icon) = FormatBar.Face(cmd);
        return icon ? Glyph(size, sign) : Letters(size, Theme.P.Text, sign);
    }

    private static Bitmap Glyph(int size, string sign) => Letters(size, Theme.P.Text, sign, Ui.Icons);

    // Letters as a picture: of the numbered list, the divider, of none.
    private static Bitmap Letters(int size, Color color, string letters, string? face = null)
    {
        var one = new Bitmap(size, size);
        using var g = Graphics.FromImage(one);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var font = new Font(face ?? Ui.Text, size * (face == null ? 0.75f : 0.875f), GraphicsUnit.Pixel);
        using var fill = new SolidBrush(color);
        using var middle = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(letters, font, fill, new RectangleF(0, 0, size, size), middle);
        return one;
    }

    private sealed class EmojiButton : Control
    {
        private bool _over, _open;
        public bool Open { get => _open; set { _open = value; Invalidate(); } }      // its menu is there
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
            var all = ClientRectangle;      // (the frame is the whole button, so that what stands in its middle stands in that of the frame)
            Gfx.FillRound(g, Twin.Theme.Blend(p.Dialog, p.Text, _over || _open ? 0.14 : 0.05), all, Px(5));
            Gfx.StrokeRound(g, Twin.Theme.Blend(p.Stroke, p.Text, 0.14), all, Px(5));
            const TextFormatFlags Middle = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            if (Number)
            {
                using var font = new Font(Ui.Text, Height * 0.8f, GraphicsUnit.Pixel);      // (as large as the text's)
                TextRenderer.DrawText(g, Mark, font, ClientRectangle with { Y = -Px(1) }, p.Text, Middle);      // (on the line of the text's own number)
            }
            else if (Mark != null && ColorEmoji.Get(Mark, Width - Px(2), Height - Px(2), p.Text) is { } glyph)
                g.DrawImageUnscaled(glyph.Picture, (Width - glyph.Picture.Width) / 2, (Height - glyph.Picture.Height) / 2);
            else
            {
                using var dot = Dot(Height, p.Text, Height * 5 / 16f);      // (round the very middle, whether the side is even or odd)
                g.DrawImageUnscaled(dot, (Width - Height) / 2, 0);            }
        }

        protected override void OnMouseEnter(EventArgs e) { _over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _over = false; Invalidate(); base.OnMouseLeave(e); }
    }
}
