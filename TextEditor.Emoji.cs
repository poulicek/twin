using System.Runtime.InteropServices;

namespace Twin;

// TextEditor: emoji in colour. The box itself draws only their outlines (GDI); in the same places the coloured pictures (ColorEmoji) are put. The box
// never gets to draw an outline on the screen, so nothing flashes: its emoji are taken out of what it has to paint, and each place comes ready from a
// picture in memory. Text, look and undo history know nothing of it.
internal sealed partial class TextEditor
{
    // The emoji in sight, but not those painted out in a table. Words: of one in place of a bullet, where the item's words begin (else -1).
    private List<(int Start, int Length, string Text, int Words)> EmojiSeen()
    {
        if (_filling || _making) return new();
        var text = _seen.Length == _box.TextLength ? _seen : _box.Text;      // (while typing the box paints before it tells)
        var (from, to) = _box.InSight();
        var found = EmojiText.In(text, from, to);
        if (found.Count > 0 && _markdown && text == _linesOf) found.RemoveAll(e => PaintedOut(_lines, e.Start, e.Length));
        bool known = _markdown && text == _linesOf;
        return found.ConvertAll(e => (e.Start, e.Length, text.Substring(e.Start, e.Length), known ? WordsBehind(e.Start) : -1));
    }

    private int WordsBehind(int at)
    {
        int n = LineAt(_lines, at);
        // (marks seen before the emoji, on the cursor's line, take the bullet's place)
        return _lines[n] is { Sign: { } sign } l && l.Start + sign.Start == at && (n != _revealed || sign.Start == MarkdownStyle.Item.Match(l.Text).Length) ? l.Start + sign.End : -1;
    }

    private const string EmojiFont = "Segoe UI Emoji";

    // Short emoji (✅ ⏳: one character, without U+FE0F) the box takes from its symbol font, where they are narrower: they get the emoji font, so that their
    // pictures are as large as the others. In Markdown those of two (🟡) get it, too: the box
    // does the same to them in bold. Never longer ones: a joined emoji (👨‍👩‍👧) would fall apart. Moves the selection: only inside Quietly or while filling.
    private void WidenEmoji(string text, int from, int to)
    {
        foreach (var (start, length) in EmojiText.In(text, from, to).Where(e => e.Length <= (_markdown ? 2 : 1))) { _box.Select(start, length); _box.Format(EmojiFont, 0, null, null, MdLook.None); }
    }

    // Digits of one width, as in the names of the file list (NameText): those of the text's own font are not. Code keeps its font. Moves the selection, as above.
    private void EvenDigits(string text, int from, int to)
    {
        foreach (var (run, digits) in NameText.Runs(text[from..to]))
        {
            if (digits) { _box.Select(from, run.Length); _box.Format(NameText.Tabular, 0, null, null, MdLook.None); }
            from += run.Length;
        }
    }

    // Both in the changed lines of a plain text (Markdown is styled anew by Restyle); what is typed behind such a character does not keep its font.
    private void FontTyped(string before, string now)
    {
        if (_markdown) return;
        var c = MarkdownEdit.Change(before, now, 0, 0);
        int from = c.Start > 0 ? now.LastIndexOf('\n', c.Start - 1) + 1 : 0, to = now.IndexOf('\n', c.Start + c.Text.Length);
        if (to < 0) to = now.Length;
        if (_box.SelectionFont?.Name == Ui.Text && !now[from..to].Any(char.IsAsciiDigit) && !EmojiText.In(now, from, to).Any(e => e.Length == 1)) return;
        Painting(() => _box.Quietly(() =>
        {
            _box.Select(from, to - from); _box.Format(Ui.Text, 0, null, null, MdLook.None);
            EvenDigits(now, from, to);
            WidenEmoji(now, from, to);
        }));
    }

    private sealed partial class Box
    {
        public Func<List<(int Start, int Length, string Text, int Words)>>? EmojiSeen;      // (set by the editor)

        public const float BulletMiddle = 13.3f;      // of the drawn bullet, before the item's words

        // One emoji in the window: its place, the middle and the line its picture stands on, and the picture.
        private readonly record struct Emoji(int Start, Point From, Rectangle At, int Middle, int Baseline, ColorEmoji.Glyph Glyph);

        // Emoji get the width of their own font, not that of an outline in another one. (An option Windows does not document; without it the pictures
        // are only smaller.)
        private void EmojiWidths() => SendMessageNumber(Handle, 0x4CA /* EM_SETTYPOGRAPHYOPTIONS */, 0x1000, 0x1000);

        // What lies over the box's own painting (the emoji here, the pills of TagPills) is left out of what it paints and comes ready from memory.
        private void PaintWithEmoji(ref Message m)
        {
            var before = Emojis();
            var pills = Pills();
            // (where a pill was and is no more, the box paints again)
            foreach (var old in _drawnPills.Except(pills)) { Rect r = old; InvalidateRect(Handle, ref r, false); }
            _drawnPills = pills;
            if (before.Count == 0 && pills.Count == 0)
            {
                base.WndProc(ref m);
                (before, _drawnPills) = (Emojis(), pills = Pills());
                if (before.Count > 0 || pills.Count > 0) Draw(before, pills);
                return;
            }
            var due = CreateRectRgn(0, 0, 0, 0);
            GetUpdateRgn(Handle, due, false);
            bool Due(Rectangle at) { Rect r = at; return RectInRegion(due, ref r); }
            var asked = before.FindAll(e => Due(e.At));
            var round = pills.FindAll(Due);
            DeleteObject(due);
            foreach (var at in asked.Select(e => e.At).Concat(round)) { Rect r = at; ValidateRect(Handle, ref r); }
            base.WndProc(ref m);
            // painting may have laid the text out anew: then the first or the last one stands elsewhere
            var now = Pills();
            if ((before.Count == 0 || Stands(before[0]) && Stands(before[^1])) && now.SequenceEqual(pills)) Draw(asked, round);
            else { Draw(Emojis(), _drawnPills = now); Invalidate(); }
        }

        private List<Emoji>? _due;      // being drawn: their places are known already
        private List<Rectangle>? _duePills;

        private bool Stands(Emoji e) => GetPositionFromCharIndex(e.Start) == e.From;

        // The box paints into a picture (WM_PRINTCLIENT, where WndProc lays the pills and emoji over it), of which only their places go to the screen.
        private void Draw(List<Emoji> emoji, List<Rectangle> pills)
        {
            if (emoji.Count == 0 && pills.Count == 0) return;
            (_due, _duePills) = (emoji, pills);
            var all = emoji.Select(e => e.At).Concat(pills).ToList();
            var screen = GetDC(Handle);
            var dc = CreateCompatibleDC(screen);
            var bitmap = CreateCompatibleBitmap(screen, Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height));
            var old = SelectObject(dc, bitmap);
            var places = CreateRectRgn(0, 0, 0, 0);
            foreach (var at in all)
            {
                var one = CreateRectRgn(at.Left, at.Top, at.Right, at.Bottom);
                CombineRgn(places, places, one, 2 /* both */);
                DeleteObject(one);
            }
            SelectClipRgn(dc, places);
            SendMessageNumber(Handle, 0x318 /* WM_PRINTCLIENT */, dc, 4 | 8 /* the client area with its background */);
            (_due, _duePills) = (null, null);
            SelectClipRgn(dc, 0);
            HideCaret(Handle);
            foreach (var at in all) BitBlt(screen, at.Left, at.Top, at.Width, at.Height, dc, at.Left, at.Top, 0xCC0020 /* SRCCOPY */);
            ShowCaret(Handle);
            SelectObject(dc, old);
            DeleteObject(bitmap); DeleteObject(places); DeleteDC(dc); ReleaseDC(Handle, screen);
        }

        // Over what the box has painted into `dc`: each outline goes under the colour it stands on (paper, selection, hit, code), then comes the picture.
        private void OverlayEmoji(nint dc)
        {
            PutEmoji(dc);
            // then the chips: what an emoji has left of the paper around it becomes the chip's, too
            foreach (var pill in _duePills ?? Pills()) DrawPill(dc, pill);
        }

        private void PutEmoji(nint dc)
        {
            var emoji = _due ?? Emojis();
            if (emoji.Count == 0) return;
            var under = emoji.ConvertAll(e => Under(dc, e.At));
            using var g = Graphics.FromHdc(dc);
            for (int i = 0; i < emoji.Count; i++)
            {
                var (_, _, at, middle, baseline, glyph) = emoji[i];
                using (var paper = new SolidBrush(under[i])) g.FillRectangle(paper, at);
                g.SetClip(at);
                g.DrawImageUnscaled(glyph.Picture, middle - glyph.Picture.Width / 2, baseline - glyph.Baseline);
                g.ResetClip();
            }
        }

        // The colour most of the place's top row has (seven looks at it): above the outline.
        private static Color Under(nint dc, Rectangle at) =>
            ColorTranslator.FromWin32(Enumerable.Range(0, 7).Select(i => GetPixel(dc, at.Left + i * (at.Width - 1) / 6, Math.Max(0, at.Top))).Where(c => c != -1).GroupBy(c => c).MaxBy(c => c.Count())?.Key ?? ColorTranslator.ToWin32(Twin.Theme.P.Back));

        // How far below its top a row has the line its letters stand on (-1: the box does not say).
        public int Baseline(int at)
        {
            if (Document() is not { } doc) return -1;
            try
            {
                if (doc.Range(at, at + 1, out var range) != 0) return -1;
                int told = range.GetPoint(32 | 24 | 512 /* the start, on the baseline, also out of sight */, out _, out int y);
                Marshal.ReleaseComObject(range);
                return told == 0 ? y - PointToScreen(Point.Empty).Y - GetPositionFromCharIndex(at).Y : -1;
            }
            finally { Marshal.ReleaseComObject(doc); }
        }

        private List<Emoji> Emojis()
        {
            var places = new List<Emoji>();
            if (EmojiSeen?.Invoke() is not { Count: > 0 } seen || Document() is not { } doc) return places;
            try
            {
                var corner = PointToScreen(Point.Empty);
                int behind = -1, line = int.MinValue, baseline = 0;      // where the last one ended, and its line: they often stand side by side
                var to = Point.Empty;
                foreach (var (start, length, text, words) in seen)
                {
                    var from = start == behind ? to : GetPositionFromCharIndex(start);
                    to = GetPositionFromCharIndex(behind = start + length);
                    if (from == to || from.Y >= ClientSize.Height) continue;      // (hidden)
                    if (from.Y != line)
                    {
                        if (doc.Range(start, start + length, out var range) != 0) continue;
                        int told = range.GetPoint(32 | 24 | 512 /* the start, on the baseline, also out of sight */, out _, out int y);
                        Marshal.ReleaseComObject(range);
                        if (told != 0) continue;
                        (line, baseline) = (from.Y, y - corner.Y);
                    }
                    int most = baseline - from.Y;      // (a line is at least as high as its letters)
                    if (most <= 0) continue;
                    int width = to.Y == from.Y && to.X > from.X ? to.X - from.X : most * 5 / 4;      // (the last one before a wrap)
                    if (ColorEmoji.Get(text, width, most, Twin.Theme.P.Text) is not { } glyph) continue;
                    var at = new Rectangle(from.X, baseline - glyph.Baseline, width, glyph.Picture.Height);
                    int middle = at.Left + width / 2;
                    // in place of a bullet: its picture stands where the bullet would, whether a space follows or not (the box has it right before the words)
                    if (words >= 0 && GetPositionFromCharIndex(words) is var first && first.Y == from.Y)
                    {
                        int by = first.X - (int)Math.Round(BulletMiddle * DeviceDpi / 96 * ZoomFactor) - middle;
                        middle += by; at = Rectangle.Union(at, at with { X = at.X + by });      // (the outline is covered, too)
                    }
                    places.Add(new(start, from, at, middle, baseline, glyph));
                }
            }
            finally { Marshal.ReleaseComObject(doc); }
            return places;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left, Top, Right, Bottom;
            public static implicit operator Rect(Rectangle r) => new() { Left = r.Left, Top = r.Top, Right = r.Right, Bottom = r.Bottom };
        }
        [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint SendMessageNumber(nint h, int msg, nint w, nint l);
        [DllImport("user32.dll")] private static extern int GetUpdateRgn(nint h, nint region, bool erase);
        [DllImport("user32.dll")] private static extern bool ValidateRect(nint h, ref Rect r);
        [DllImport("user32.dll")] private static extern nint GetDC(nint h);
        [DllImport("user32.dll")] private static extern int ReleaseDC(nint h, nint dc);
        [DllImport("user32.dll")] private static extern bool HideCaret(nint h);
        [DllImport("user32.dll")] private static extern bool InvalidateRect(nint h, ref Rect r, bool erase);
        [DllImport("user32.dll")] private static extern bool ShowCaret(nint h);
        [DllImport("gdi32.dll")] private static extern bool RectInRegion(nint region, ref Rect r);
        [DllImport("gdi32.dll")] private static extern nint CreateRectRgn(int l, int t, int r, int b);
        [DllImport("gdi32.dll")] private static extern int CombineRgn(nint to, nint a, nint b, int how);
        [DllImport("gdi32.dll")] private static extern int SelectClipRgn(nint dc, nint region);
        [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
        [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint dc, int w, int h);
        [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint o);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint o);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
        [DllImport("gdi32.dll")] private static extern bool BitBlt(nint to, int x, int y, int w, int h, nint from, int fx, int fy, int how);
        [DllImport("gdi32.dll")] private static extern int GetPixel(nint dc, int x, int y);
    }
}
