namespace Twin;

// TextEditor: the scroll bar is a thumb alone, as in the list. Windows' own bar of the box stays (it does the scrolling) just outside the editor, unseen.
internal sealed partial class TextEditor
{
    private bool _hoverThumb;
    private int _grab = -1;      // where in the thumb it is held (-1 = it is not)

    private Rectangle Strip => new(Width - Px(12), BarHeight, Px(12), Height - BarHeight);

    internal Rectangle Thumb()
    {
        if (!_box.IsHandleCreated) return Rectangle.Empty;
        int page = _box.ClientSize.Height, track = Strip.Height - Px(8);
        if (page <= 0 || track <= Px(28)) return Rectangle.Empty;
        var (at, h) = ScrollThumb.Of(_box.Whole, page, _box.ScrollAt.Y, track, Px(28));
        if (h == 0) return Rectangle.Empty;
        int y = Strip.Top + Px(4) + at;
        int w = _hoverThumb || _grab >= 0 ? Px(8) : Px(4);
        return new Rectangle(Width - Px(2) - w, y, w, h);
    }

    private Rectangle _drawn;      // the thumb as it was last shown

    // The thumb goes with the text, at once: a paint that waits its turn comes only when the wheel rests, and the thumb would jump.
    private void MoveThumb()
    {
        var now = Thumb();
        if (now == _drawn) return;
        _drawn = now;      // (not noted when painting: a paint may be of another part only)
        Invalidate(Strip);
        if (!_filling && !_styling) Update();
    }

    private void ScrollTo(int thumbTop)
    {
        var t = Thumb();
        int room = Strip.Height - Px(8) - t.Height;
        if (t.IsEmpty || room <= 0) return;
        _box.GoTo((int)ScrollThumb.PosAt(thumbTop - Strip.Top - Px(4), room, _box.Whole - _box.ClientSize.Height));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        DrawHits(e.Graphics);      // (the thumb covers them)
        DrawChanges(e.Graphics, ChangeMarks());
        DrawChanges(e.Graphics, ChangeOverview());      // (the thumb covers them)
        if (HotMark is { } hot) { using var ink = new SolidBrush(hot.Color); e.Graphics.FillRectangle(ink, hot.At); }
        var t = Thumb();
        if (t.IsEmpty) return;
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Gfx.FillRound(e.Graphics, _hoverThumb || _grab >= 0 ? Twin.Theme.P.ThumbHot : Twin.Theme.P.Thumb, t, t.Width / 2);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        // left of the text: the paragraph there (a change's bar keeps its click, TextEditor.Changes)
        if (e.Button == MouseButtons.Left && e.X < _box.Left && ChangesBeside(e.Location).Count == 0) SelectParagraphAt(e.Y);
        var t = Thumb();
        if (e.Button != MouseButtons.Left || t.IsEmpty || !Strip.Contains(e.Location)) return;
        if (e.Y >= t.Top && e.Y < t.Bottom) _grab = e.Y - t.Top;
        else if (HitMarkAt(e.Location) is var hit and >= 0) ShowHit(hit);
        else if (ChangeAt(e.Location) is { } change) { GoToChange(change.At); HoverChange(e.Location); }
        else Page(e.Y < t.Top ? -1 : 1);
        Invalidate(Strip);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_grab >= 0) ScrollTo(e.Y - _grab);
        if (DraggingParagraphs) { if (e.Button == MouseButtons.Left) { DragParagraphsTo(e.Y); return; } EndParagraphDrag(); }
        HoverChange(e.Location);
        if (HitMarkAt(e.Location) >= 0) Cursor = Cursors.Hand;
        else if (e.X < _box.Left && e.Y >= _box.Top && ChangesBeside(e.Location).Count == 0) Cursor = MarginCursor;
        bool over = Strip.Contains(e.Location);
        if (over != _hoverThumb) { _hoverThumb = over; Invalidate(Strip); }
    }

    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _grab = -1; Invalidate(Strip); if (DraggingParagraphs) EndParagraphDrag(); else if (e.Button == MouseButtons.Left) ShowChangeMenu(e.Location); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); HoverChange(null); _hoverThumb = false; Invalidate(Strip); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); if ((ModifierKeys & Keys.Control) != 0) ZoomWheel(e.Delta); else _box.Wheel(e.Delta); }

    // Where the view stands is told and changed here alone: nothing else sends the box a scroll message, and none of them goes by the box's own scroll range
    // (which stays that of a longer text when the next one fits in the view).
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
            if (by != 0) GoTo(ScrollAt.Y - by);
        }

        // To this many pixels from the top of the text, within its ends. (Past the end already, after a change: going up does not jump back to it.)
        public void GoTo(int y)
        {
            var at = ScrollAt;
            int to = Math.Clamp(y, 0, Math.Max(Most(), y < at.Y ? at.Y : 0));
            if (to == at.Y) return;
            ScrollAt = new(at.X, to);
            Scrolled?.Invoke();
        }

        // As GoTo, past the end too.
        public void StayAt(int y)
        {
            var at = ScrollAt;
            if (Math.Max(0, y) == at.Y) return;
            ScrollAt = new(at.X, Math.Max(0, y));
            Scrolled?.Invoke();
        }

        public void Page(int by) => GoTo(ScrollAt.Y + by * Math.Max(Row, ClientSize.Height - Row));
        public void ToEnd(bool end = true) => GoTo(end ? Most() : 0);

        // The characters in sight, the first and the one behind the last.
        // (asked of the box itself: GetCharIndexFromPosition copies the whole text at every call)
        public (int From, int To) InSight() => (CharAt(new Point(1, 1)),
            Math.Min(TextLength, CharAt(new Point(Math.Max(1, ClientSize.Width - 1), Math.Max(1, ClientSize.Height - 1))) + 1));

        public int CharAt(Point p) => (int)SendMessagePoint(Handle, 0xD7 /* EM_CHARFROMPOS */, 0, ref p);

        // Under the row the character is on: the top of the next one, at the last the end of the text.
        public int Below(int at)
        {
            int next = GetFirstCharIndexFromLine(GetLineFromCharIndex(at) + 1);
            return next > at ? GetPositionFromCharIndex(next).Y : Whole - ScrollAt.Y;
        }

        // Where the shown part begins in the whole text, in pixels.
        public Point ScrollAt
        {
            get { var p = new Point(); SendMessagePoint(Handle, 0x4DD /* EM_GETSCROLLPOS */, 0, ref p); return p; }
            set { if (value != ScrollAt) SendMessagePoint(Handle, 0x4DE /* EM_SETSCROLLPOS */, 0, ref value); }
        }

        // (for the wheel's step only: the rows of a text are of many heights)
        private int Row => Math.Max(1, (int)Math.Round(20 * DeviceDpi / 96.0 * ZoomFactor));

        private int _whole;
        protected override void OnContentsResized(ContentsResizedEventArgs e) { _whole = e.NewRectangle.Height; base.OnContentsResized(e); }

        // How high the whole text is, as the box has laid it out (asked anew).
        public int Whole { get { SendMessage(Handle, 0x441 /* EM_REQUESTRESIZE */, 0, null); return _whole; } }

        // The box does not stop at the end by itself: not further than the last line, whole, at the bottom. Stopping short of it, a click on that line
        // would make the box scroll.
        private int Most() => Math.Max(0, Whole - ClientSize.Height);

        // What stays where it is seen when the look changes the height of lines: the beginning of the cursor's line (it may be broken into several rows),
        // or what is at the top when the cursor is out of sight.
        private new int Anchor()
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
            int top = GetPositionFromCharIndex(from).Y, bottom = Below(to);
            if (top >= 0 && bottom <= ClientSize.Height) return;
            var at = ScrollAt;
            int by = far ? top - ClientSize.Height / 3 : top < 0 || bottom - top > ClientSize.Height ? top : bottom - ClientSize.Height;
            ScrollAt = new(at.X, Math.Clamp(at.Y + by, 0, Math.Max(Most(), far ? 0 : at.Y + by)));
        }
    }
}
