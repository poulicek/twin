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

    private void Take(int from, int to)
    {
        _box.Focus();
        _box.Select(from, to - from);
        UpdateBar();
    }

    // The button went down in the box before a line's mark (before its words, where it has none there is no such place). True: the box does not hear of it.
    private bool PressedMargin(Point p)
    {
        if (!_markdown || LineOver(p) is not (var n and >= 0) || _lines[n].Block is not (MdBlock.Bullet or MdBlock.Number)) return false;
        var (x, _, room) = Marked(_lines[n]);
        if (p.X >= x - room) return false;
        SelectParagraphAt(p.Y + _box.Top);
        return true;
    }
}
