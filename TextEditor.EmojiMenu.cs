namespace Twin;

// TextEditor: the emoji of EmojiMarks, by Ctrl+1 … 9 (the first nine) and by a button: with the cursor where a bulleted item's words begin, its bullet (or the emoji
// there) becomes one and opens a menu: bullet, number or one of them; on the last line Down opens it, too. The button stands where it covers no words,
// and never takes the focus.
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
        if (Marker() is not var (at, emoji)) { _marker?.Hide(); return; }
        if (_marker == null) { Controls.Add(_marker = new EmojiButton { Visible = false }); _marker.Click += (_, _) => ShowEmojiMenu(); }
        if (_marker.Emoji != emoji) { _marker.Emoji = emoji; _marker.Invalidate(); }
        if (_marker.Bounds != at) { _marker.Bounds = at; _marker.Invalidate(); }
        if (_marker.Visible) return;
        _marker.Show();
        _marker.BringToFront();
    }

    // Over the bullet, with the emoji that stands there. Null: no button.
    private (Rectangle At, string? Emoji)? Marker()
    {
        if (!_markdown || !Writable || Finding || _styling || _making || !_box.Focused || _box.SelectionLength > 0 || Box.Held) return null;
        if (_linesOf != _seen || EmojiMarks.At(_lines, _box.SelectionStart) is not { } item) return null;
        var words = _box.GetPositionFromCharIndex(item.Words);
        int size = Zoomed(20), y = words.Y + (Zoomed(19) - size) / 2;
        if (y < 0 || y + size > _box.ClientSize.Height) return null;
        return (new Rectangle(Math.Max(0, _box.Left + words.X - Zoomed(13) - size / 2), _box.Top + y, size, size), item.Emoji);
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

    private void ShowEmojiMenu(bool byKeys = false)
    {
        if (_marker == null) return;
        using var menu = new NativeMenu();
        using var dot = Dot(Px(16), Theme.P.Text);
        using var one = One(Px(16), Theme.P.Text);
        menu.Add("Bullet", () => Mark(EmojiMarks.Bullet), icon: dot);
        menu.Add("Numbered list\tCtrl+Shift+7", Number, icon: one);
        menu.AddSeparator();
        for (int i = 0; i < EmojiMarks.All.Length; i++)
        {
            var (emoji, label) = EmojiMarks.All[i];
            var glyph = ColorEmoji.Get(emoji, Px(16), Px(16), Theme.P.Text);
            int which = i;
            var key = i < 9 ? $"\tCtrl+{i + 1}" : "";
            menu.Add($"{(glyph == null ? emoji + "  " : "")}{label}{key}", () => PutEmoji(which), icon: glyph?.Picture);
        }
        _box.Focus();
        menu.Show(FindForm()?.Handle ?? Handle, _marker.PointToScreen(new Point(0, _marker.Height + Px(2))), byKeys);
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

    // And the numbered list's.
    private static Bitmap One(int size, Color color)
    {
        var one = new Bitmap(size, size);
        using var g = Graphics.FromImage(one);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var font = new Font(Ui.Text, size * 0.75f, GraphicsUnit.Pixel);
        using var fill = new SolidBrush(color);
        using var middle = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString("1.", font, fill, new RectangleF(0, 0, size, size), middle);
        return one;
    }

    private sealed class EmojiButton : Control
    {
        private bool _over;
        public string? Emoji;      // of the item; none: a face of Windows' icon font offers one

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
            if (Emoji != null && ColorEmoji.Get(Emoji, Width - Px(4), Height - Px(4), p.Text) is { } glyph)
            {
                g.DrawImageUnscaled(glyph.Picture, (Width - glyph.Picture.Width) / 2, (Height - glyph.Picture.Height) / 2);
                return;
            }
            using var font = Ui.IconFont(Width * 3 / 5);
            TextRenderer.DrawText(g, "\uE76E", font, ClientRectangle, p.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        protected override void OnMouseEnter(EventArgs e) { _over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _over = false; Invalidate(); base.OnMouseLeave(e); }
    }
}
