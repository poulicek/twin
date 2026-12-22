namespace Twin;

// TextEditor: the bar over selected text, a button for each formatting command (and the levels, in a list). It never takes the focus.
internal sealed partial class TextEditor
{
    private FormatBar? _bar;

    private void UpdateBar()
    {
        bool wanted = Writable && !_styling && _box.Focused && _box.SelectionLength > 0 && !Box.Held;
        if (!wanted) { _bar?.Hide(); return; }
        if (_bar == null) { _bar = new FormatBar(c => _ = Format(c)) { Visible = false }; Controls.Add(_bar); }
        _bar.Fill(TouchesItem(), Width - Px(16));
        // over the start of the selection; with no room there, under its end
        var from = _box.GetPositionFromCharIndex(_box.SelectionStart);
        var to = _box.GetPositionFromCharIndex(_box.SelectionStart + _box.SelectionLength);
        int y = _box.Top + from.Y - _bar.Height - Px(4);
        if (y < 0) y = _box.Top + Math.Max(to.Y, 0) + Px(28);
        _bar.Location = new Point(Math.Clamp(_box.Left + from.X - Px(8), Px(4), Math.Max(Px(4), Width - _bar.Width - Px(12))), Math.Clamp(y, 0, Math.Max(0, Height - _bar.Height)));
        _bar.Show();
        _bar.BringToFront();
    }

    private bool TouchesItem()
    {
        var lines = Lines();
        if (lines.Count == 0) return false;
        int a = LineAt(lines, _box.SelectionStart), b = LineAt(lines, _box.SelectionStart + Math.Max(0, _box.SelectionLength - 1));
        return lines.Skip(a).Take(b - a + 1).Any(l => l.Block is MdBlock.Bullet or MdBlock.Number or MdBlock.Continuation);
    }

    private sealed class FormatBar : Control
    {
        // what stands on a button: a letter in its own look, or a sign of Windows' icon font
        private static (string Sign, FontStyle Style, bool Icon) Face(MdCmd cmd) => cmd switch
        {
            MdCmd.Bold => ("B", FontStyle.Bold, false), MdCmd.Italic => ("I", FontStyle.Italic, false), MdCmd.Strike => ("S", FontStyle.Strikeout, false),
            MdCmd.Code => ("\uE943", FontStyle.Regular, true), MdCmd.Link => ("\uE71B", FontStyle.Regular, true),
            MdCmd.Heading1 => ("H1", FontStyle.Regular, false), MdCmd.Heading2 => ("H2", FontStyle.Regular, false), MdCmd.Heading3 => ("H3", FontStyle.Regular, false),
            MdCmd.Bullet => ("\uE8FD", FontStyle.Regular, true), MdCmd.Number => ("1.", FontStyle.Regular, false), MdCmd.Quote => ("\u201D", FontStyle.Bold, false),
            MdCmd.Divider => ("\u2015", FontStyle.Regular, false), MdCmd.Table => ("\uE80A", FontStyle.Regular, true), MdCmd.Outdent => ("\u21E4", FontStyle.Regular, false), _ => ("\u21E5", FontStyle.Regular, false),
        };

        private readonly Action<MdCmd> _run;
        private readonly ToolTip _tip = new() { InitialDelay = 300, ReshowDelay = 100 };
        private readonly List<(MdCmd Cmd, string Tip, Rectangle At)> _buttons = new();
        private int _hover = -1;

        public FormatBar(Action<MdCmd> run)
        {
            _run = run;
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            Cursor = Cursors.Default;
            Gfx.StyleTip(_tip, () => Ui.Font(Px(12)), Px);
        }

        private int Px(float v) => (int)Math.Round(v * DeviceDpi / 96f);

        // The buttons in as many rows as `room` asks for.
        public void Fill(bool list, int room)
        {
            var wanted = Formats.Select(f => (f.Cmd, $"{f.Label} ({f.Shown})", f.Group)).ToList();
            if (list) { wanted.Add((MdCmd.Outdent, "Decrease indent (Shift+Tab)", 2)); wanted.Add((MdCmd.Indent, "Increase indent (Tab)", 2)); }
            _buttons.Clear();
            int size = Px(28), pad = Px(4), x = pad, y = pad, wide = 0, group = 0;
            foreach (var (cmd, tip, g) in wanted)
            {
                if (g != group) { x += Px(9); group = g; }
                if (x + size + pad > room && x > pad) { x = pad; y += size; }
                _buttons.Add((cmd, tip, new Rectangle(x, y, size, size)));
                x += size;
                wide = Math.Max(wide, x);
            }
            Size = new Size(wide + pad, y + size + pad);
            using var path = Gfx.Round(new Rectangle(0, 0, Width, Height), Px(8));
            var old = Region; Region = new Region(path); old?.Dispose();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var p = Twin.Theme.P;
            g.Clear(Twin.Theme.Blend(p.Dialog, p.Text, 0.05));
            Gfx.StrokeRound(g, Twin.Theme.Blend(p.Stroke, p.Text, 0.14), new Rectangle(0, 0, Width - 1, Height - 1), Px(8));
            for (int i = 0; i < _buttons.Count; i++)
            {
                var (cmd, _, at) = _buttons[i];
                if (i == _hover) Gfx.FillRound(g, Twin.Theme.Blend(p.Dialog, p.Text, 0.14), Rectangle.Inflate(at, -1, -1), Px(5));
                var (sign, style, icon) = Face(cmd);
                using var font = icon ? Ui.IconFont(Px(14)) : new Font(Ui.Text, Px(14), style, GraphicsUnit.Pixel);
                TextRenderer.DrawText(g, sign, font, at, p.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int over = _buttons.FindIndex(b => b.At.Contains(e.Location));
            if (over == _hover) return;
            _hover = over;
            _tip.SetToolTip(this, over < 0 ? null : _buttons[over].Tip);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int over = _buttons.FindIndex(b => b.At.Contains(e.Location));
            if (e.Button == MouseButtons.Left && over >= 0) { _tip.Hide(this); _run(_buttons[over].Cmd); }
        }

        protected override void Dispose(bool disposing) { if (disposing) _tip.Dispose(); base.Dispose(disposing); }
    }
}
