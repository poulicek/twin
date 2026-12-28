namespace Twin;

// TextEditor: one click left of a paragraph selects it whole, a drag from there all it passes, while reading and while editing: in the margin beside the text, or before the mark of an indented
// item. A list item is selected with its further lines and the line break, so that it is copied as an item (its words selected alone are copied without the
// bullet: MarkdownHtml). A folded one is taken with all that is under it. Which lines a paragraph is: MarkdownLayout.Paragraph.
internal sealed partial class TextEditor
{
    private (int From, int To)? _anchor;      // the paragraph the button went down on, while it is held
    private int _dragY;
    private readonly Dictionary<int, int> _dragOpened = new();      // the items the drag unfolded, and the last line under each
    private System.Windows.Forms.Timer? _dragScroll;      // the mouse held above or below the text: it goes on by itself

    internal bool DraggingParagraphs => _anchor != null;

    // The button went down left of the text. `y` in this control's pixels, as in all of these.
    internal void SelectParagraphAt(int y)
    {
        _dragOpened.Clear();
        if (ParagraphAt(y) is not { } at) return;
        _anchor = (at.From, at.To);
        if (!at.Empty) Take(at.From, at.To);      // (an empty line or a table's row alone is not taken; dragged from, it is)
    }

    // Held and moved: all from the paragraph it went down on to the one it is at.
    internal void DragParagraphsTo(int y)
    {
        if (_anchor is not var (from, to)) return;
        _dragY = y;
        bool outside = y < _box.Top || y >= _box.Top + _box.ClientSize.Height;
        if (outside && _dragScroll == null)
        {
            _dragScroll = new() { Interval = 60 };
            _dragScroll.Tick += (_, _) => { _box.Wheel(_dragY < _box.Top ? 120 : -120); DragParagraphsTo(_dragY); };
            _dragScroll.Start();
        }
        else if (!outside) StopScroll();
        if (ParagraphAt(Math.Clamp(y, _box.Top, _box.Top + Math.Max(0, _box.ClientSize.Height - 1))) is not { } at) return;
        Take(Math.Min(from, at.From), Math.Max(to, at.To));
    }

    internal void EndParagraphDrag()
    {
        if (_anchor == null) return;
        _anchor = null;
        StopScroll();
        CursorMoved();
        UpdateBar();
    }

    private void StopScroll() { _dragScroll?.Dispose(); _dragScroll = null; }

    // The paragraph beside a height, with its line break; a folded item is unfolded and taken with all that is under it. `Empty`: not one to be clicked on.
    private (int From, int To, bool Empty)? ParagraphAt(int y)
    {
        var p = new Point(0, y - _box.Top);
        if (_loading || p.Y < 0 || p.Y >= _box.ClientSize.Height || _box.TextLength == 0) return null;
        if (!_markdown)
        {
            var text = _box.Text;
            int at = _box.CharAt(p), start = at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1, stop = text.IndexOf('\n', start);
            if (p.Y >= _box.Below(stop < 0 ? text.Length : stop)) return null;
            return (start, stop < 0 ? text.Length : stop + 1, stop == start || start == text.Length);
        }
        if (LineOver(p) is not (var n and >= 0) || p.Y < _box.PlaceOf(_lines[n].Start).Y || p.Y >= _box.Below(EndOf(n))) return null;
        var paragraph = MarkdownLayout.Paragraph(_lines, n);
        var (first, last) = paragraph ?? (n, n);
        FollowHidden(Lines());
        _clicked = true;
        if (!_filter.On && _folds.Folded(first))
        {
            _dragOpened[first] = last = MarkdownFolds.End(_lines, first);
            Fold(f => f.Show(_dragOpened[first]), first);
        }
        else if (_anchor != null && _dragOpened.TryGetValue(first, out var end)) last = end;      // (moved on it again: all of it still)
        return (_lines[first].Start, Math.Min(EndOf(last) + 1, _box.TextLength), paragraph == null);
    }

    private void Take(int from, int to)
    {
        _box.Focus();
        if (_box.SelectionStart != from || _box.SelectionLength != to - from) _box.Select(from, to - from);
        UpdateBar();
    }

    // The arrow that points right, as at the left of a text in Word.
    internal static Cursor MarginCursor => _marginCursor ??= Mirrored(Cursors.Arrow);
    private static Cursor? _marginCursor;

    private static Cursor Mirrored(Cursor cursor)
    {
        if (!GetIconInfo(cursor.Handle, out var icon)) return cursor;
        try
        {
            using var mask = Image.FromHbitmap(icon.Mask);
            int width = mask.Width;
            foreach (var bitmap in new[] { icon.Mask, icon.Color })
            {
                if (bitmap == IntPtr.Zero) continue;
                var dc = CreateCompatibleDC(IntPtr.Zero);
                var old = SelectObject(dc, bitmap);
                GetObject(bitmap, System.Runtime.InteropServices.Marshal.SizeOf<BitmapHeader>(), out var header);
                StretchBlt(dc, header.Width - 1, 0, -header.Width, header.Height, dc, 0, 0, header.Width, header.Height, 0x00CC0020 /* SRCCOPY */);
                SelectObject(dc, old);
                DeleteDC(dc);
            }
            icon.X = width - 1 - icon.X;
            var made = CreateIconIndirect(ref icon);
            return made == IntPtr.Zero ? cursor : new Cursor(made);
        }
        finally { DeleteObject(icon.Mask); if (icon.Color != IntPtr.Zero) DeleteObject(icon.Color); }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct IconInfo { public bool Icon; public int X, Y; public IntPtr Mask, Color; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct BitmapHeader { public int Type, Width, Height, WidthBytes; public short Planes, BitsPixel; public IntPtr Bits; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr CreateIconIndirect(ref IconInfo info);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [System.Runtime.InteropServices.DllImport("gdi32.dll", EntryPoint = "GetObjectW")] private static extern int GetObject(IntPtr obj, int size, out BitmapHeader header);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int fx, int fy, int fw, int fh, uint op);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);

    // Is a click at this point of the box for the paragraph? Before the mark of an item.
    private bool InMargin(Point p)
    {
        if (!_markdown || LineOver(p) is not (var n and >= 0) || _lines[n].Block is not (MdBlock.Bullet or MdBlock.Number)) return false;
        var (x, _, room) = Marked(_lines[n]);
        return p.X < x - room && PartAt(p) == null;
    }

    // The button went down in the box before a line's mark (before its words, where it has none there is no such place). True: the box does not hear of it.
    private bool PressedMargin(Point p)
    {
        if (!InMargin(p)) return false;
        SelectParagraphAt(p.Y + _box.Top);
        _box.Capture = DraggingParagraphs;
        return true;
    }
}
