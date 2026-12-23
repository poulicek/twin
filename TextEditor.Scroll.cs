using System.Runtime.InteropServices;

namespace Twin;

// TextEditor: the scroll bar is a thumb alone, as in the list. Windows' own bar of the box stays (it does the scrolling) just outside the editor, unseen.
internal sealed partial class TextEditor
{
    private bool _hoverThumb;
    private int _grab = -1;      // where in the thumb it is held (-1 = it is not)

    private Rectangle Strip => new(Width - Px(12), BarHeight, Px(12), Height - BarHeight);

    private ScrollInfo Info() => InfoOf(_box);

    private static ScrollInfo InfoOf(Control box)
    {
        var i = new ScrollInfo { Size = Marshal.SizeOf<ScrollInfo>(), Mask = 0x17 /* SIF_ALL */ };
        if (box.IsHandleCreated) GetScrollInfo(box.Handle, 1 /* SB_VERT */, ref i);
        return i;
    }

    private Rectangle Thumb()
    {
        var i = Info();
        long range = (long)i.Max - i.Min + 1, page = i.Page, track = Strip.Height - Px(8);
        if (page <= 0 || page >= range || track <= Px(28)) return Rectangle.Empty;
        int h = (int)Math.Max(Px(28), track * page / range);
        int y = Strip.Top + Px(4) + (int)((track - h) * Math.Clamp(i.Pos, 0, range - page) / (range - page));
        int w = _hoverThumb || _grab >= 0 ? Px(8) : Px(4);
        return new Rectangle(Width - Px(2) - w, y, w, h);
    }

    private void ScrollTo(int thumbTop)
    {
        var i = Info(); var t = Thumb();
        int room = Strip.Height - Px(8) - t.Height;
        if (t.IsEmpty || room <= 0) return;
        var p = new Point(0, (int)((long)Math.Clamp(thumbTop - Strip.Top - Px(4), 0, room) * (i.Max - i.Min + 1 - i.Page) / room));
        SendMessagePoint(_box.Handle, 0x4DE /* EM_SETSCROLLPOS */, 0, ref p);
        Invalidate(Strip);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var t = Thumb();
        if (t.IsEmpty) return;
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Gfx.FillRound(e.Graphics, _hoverThumb || _grab >= 0 ? Twin.Theme.P.ThumbHot : Twin.Theme.P.Thumb, t, t.Width / 2);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var t = Thumb();
        if (e.Button != MouseButtons.Left || t.IsEmpty || !Strip.Contains(e.Location)) return;
        if (e.Y >= t.Top && e.Y < t.Bottom) _grab = e.Y - t.Top;
        else Page(e.Y < t.Top ? -1 : 1);
        Invalidate(Strip);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_grab >= 0) ScrollTo(e.Y - _grab);
        bool over = Strip.Contains(e.Location);
        if (over != _hoverThumb) { _hoverThumb = over; Invalidate(Strip); }
    }

    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _grab = -1; Invalidate(Strip); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hoverThumb = false; Invalidate(Strip); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); SendMessage(_box.Handle, 0x20A /* WM_MOUSEWHEEL */, (nint)(e.Delta << 16), null); }

    private sealed partial class Box
    {
        private int _wheel;      // what of the wheel's turning has not moved the text yet (a touchpad turns it in small steps)

        // As many lines per notch as Windows is set to (or a page), without gliding.
        public void Wheel(int delta)
        {
            int line = Row, lines = SystemInformation.MouseWheelScrollLines;
            int notch = lines < 0 ? Math.Max(line, ClientSize.Height - line) : lines * line;
            _wheel += delta * notch;
            int by = _wheel / 120;
            _wheel -= by * 120;
            if (by == 0) return;
            var at = ScrollAt;
            int to = Math.Clamp(at.Y - by, 0, Math.Max(Most(), by > 0 ? at.Y : 0));
            if (to == at.Y) return;
            ScrollAt = new(at.X, to);
            Scrolled?.Invoke();
        }

        // Where the shown part begins in the whole text, in pixels.
        public Point ScrollAt
        {
            get { var p = new Point(); SendMessagePoint(Handle, 0x4DD /* EM_GETSCROLLPOS */, 0, ref p); return p; }
            set { if (value != ScrollAt) SendMessagePoint(Handle, 0x4DE /* EM_SETSCROLLPOS */, 0, ref value); }
        }

        // (for the wheel's step only: the rows of a text are of many heights)
        private int Row => (int)Math.Round(20 * DeviceDpi / 96.0);

        // How high the whole text is, as the box has laid it out.
        private int Whole => InfoOf(this).Max;

        // The box does not stop at the end by itself: not further than the last line, whole, at the bottom. Stopping short of it, a click on that line
        // would make the box scroll.
        private int Most() => Math.Max(0, Whole - ClientSize.Height);

        // What stays where it is seen when the look changes the height of lines: the beginning of the cursor's line (it may be broken into several rows),
        // or what is at the top when the cursor is out of sight.
        private int Anchor()
        {
            int at = SelectionStart, y = GetPositionFromCharIndex(at).Y;
            if (y < 0 || y >= ClientSize.Height) return GetCharIndexFromPosition(new Point(1, 1));
            return at == 0 ? 0 : Text.LastIndexOf('\n', at - 1) + 1;
        }

        // The text is scrolled so that the character stands `y` pixels below the top again.
        private void PutBack(Point scroll, int anchor, int y)
        {
            ScrollAt = scroll;
            int moved = GetPositionFromCharIndex(anchor).Y - y;
            if (moved != 0) ScrollAt = new(scroll.X, Math.Clamp(scroll.Y + moved, 0, Most()));
        }

        // The selection's rows are seen whole; where they are already, nothing moves (the box's own ScrollToCaret goes to and fro near the end).
        // `far`: what was out of sight comes to the upper third, with something around it; else only as far as it has to.
        public void BringInSight(bool far = true)
        {
            int from = SelectionStart, to = from + SelectionLength;
            int next = GetFirstCharIndexFromLine(GetLineFromCharIndex(to) + 1);
            int top = GetPositionFromCharIndex(from).Y, bottom = next > to ? GetPositionFromCharIndex(next).Y : Whole - ScrollAt.Y;
            if (top >= 0 && bottom <= ClientSize.Height) return;
            var at = ScrollAt;
            int by = far ? top - ClientSize.Height / 3 : top < 0 || bottom - top > ClientSize.Height ? top : bottom - ClientSize.Height;
            ScrollAt = new(at.X, Math.Clamp(at.Y + by, 0, Math.Max(Most(), far ? 0 : at.Y + by)));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScrollInfo { public int Size; public uint Mask; public int Min, Max, Page, Pos, TrackPos; }
    [DllImport("user32.dll")] private static extern bool GetScrollInfo(IntPtr h, int bar, ref ScrollInfo info);
}
