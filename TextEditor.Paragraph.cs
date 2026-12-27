namespace Twin;

// TextEditor: one click left of a paragraph selects it whole, while reading and while editing: in the margin beside the text, or before the mark of an indented
// item. A list item is selected with its further lines and the line break, so that it is copied as an item (its words selected alone are copied without the
// bullet: MarkdownHtml). A folded one is taken with all that is under it. Which lines a paragraph is: MarkdownLayout.Paragraph.
internal sealed partial class TextEditor
{
    // `y` in this control's pixels.
    internal void SelectParagraphAt(int y)
    {
        var p = new Point(0, y - _box.Top);
        if (_loading || p.Y < 0 || p.Y >= _box.ClientSize.Height || _box.TextLength == 0) return;
        if (!_markdown)
        {
            var text = _box.Text;
            int at = _box.CharAt(p), from = at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1, to = text.IndexOf('\n', from);
            if (to != from && from < text.Length && p.Y < _box.Below(to < 0 ? text.Length : to)) Take(from, to < 0 ? text.Length : to + 1);
            return;
        }
        if (LineOver(p) is not (var n and >= 0) || p.Y < _box.PlaceOf(_lines[n].Start).Y || p.Y >= _box.Below(EndOf(n))) return;
        if (MarkdownLayout.Paragraph(_lines, n) is not var (first, last)) return;
        _folds.Follow(Lines());
        _clicked = true;
        if (_folds.Folded(first)) { _box.Focus(); _box.Select(_lines[first].Start, 0); SelectBranch(); return; }
        Take(_lines[first].Start, Math.Min(EndOf(last) + 1, _box.TextLength));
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

    private void Take(int from, int to)
    {
        _box.Focus();
        _box.Select(from, to - from);
        UpdateBar();
    }

    // The button went down in the box before a line's mark (before its words, where it has none there is no such place). True: the box does not hear of it.
    private bool PressedMargin(Point p)
    {
        if (!InMargin(p)) return false;
        SelectParagraphAt(p.Y + _box.Top);
        return true;
    }
}
