namespace Twin;

// TextEditor: what is at a point of the text. One answer (SpotAt) for the cursor over it, for the button that goes down there and for the one that comes up:
// a new thing to click on is a kind of Spot here, and what a click does stands with that thing (its own TextEditor.*.cs).
internal sealed partial class TextEditor
{
    internal enum Target { Text, Tag, Link, Thumb, Plus, Arrow, Mark, Date, Margin }

    // `Line`: of an arrow, a mark, or the item a "+" goes on from. `Name`: the tag, or the link's address.
    internal readonly record struct Spot(Target What, int Line = -1, string Name = "", TextDate? Date = null);

    // Only what a click does something with, in this mode and with these keys held; everything else is text.
    internal Spot SpotAt(Point p)
    {
        if (TagAt(p) is { } tag) return new(Target.Tag, Name: tag);
        if (LinkAt(p) is { } link && Follows(link)) return new(link.Thumb ? Target.Thumb : Target.Link, Name: link.Address);
        if (Writable && PlusItemAt(p) is { } item) return new(Target.Plus, item);
        if (Writable && ModifierKeys == Keys.None && DateAt(p) is { } date) return new(Target.Date, Date: date);
        if (PartAt(p) is var (n, arrow)) return new(arrow ? Target.Arrow : Target.Mark, n);
        return BeforeMark(p) ? new(Target.Margin) : default;
    }

    private Cursor? CursorAt(Point p) => SpotAt(p).What switch { Target.Text => null, Target.Margin => MarginCursor, _ => Cursors.Hand };

    // The left button went down: true = it was for something in the text, the box does not hear of it.
    private bool Pressed(Point p)
    {
        StopGlide();
        var spot = SpotAt(p);
        (_pressedLink, _ownPress, _pressedDate) = (null, false, spot.Date);      // (of a date the box hears: the cursor goes there)
        switch (spot.What)
        {
            case Target.Tag: _box.Focus(); _clicked = true; ToggleTag(spot.Name); return true;
            case Target.Link or Target.Thumb: return PressLink(spot, p);
            case Target.Plus: PressPlus(spot.Line); return true;
            case Target.Arrow: _box.Focus(); Glide(f => f.Toggle(spot.Line), spot.Line); return true;
            case Target.Mark: PressMark(spot.Line, p); return true;
            case Target.Margin: SelectParagraphAt(p.Y + _box.Top); _box.Capture = DraggingParagraphs; return true;
            default: return false;
        }
    }

    // Are the lines those of the text in the box? Not while it is just changing: then nothing in it can be placed or pressed.
    private bool InStep => _linesOf.Length == _box.TextLength;

    // The line seen at a point of the box (-1: none).
    private int LineOver(Point p)
    {
        if (!InStep || _lines.Count == 0 || !_box.ClientRectangle.Contains(p)) return -1;
        int n = MarkdownStyle.LineAt(_lines, _box.CharAt(p));
        while (Hidden(n) && n + 1 < _lines.Count) n++;      // (for the box the row begins with the hidden lines before it)
        return Hidden(n) ? -1 : n;
    }

    // Is a point on these characters of a line, not in the room beside or below them?
    private bool Covers(MdLine l, int start, int length, Point p)
    {
        int near = _box.CharAt(p);
        for (int i = Math.Max(start, near - 1); i <= near + 1 && i < start + length; i++)
        {
            Point from = _box.PlaceOf(i), to = _box.PlaceOf(i + 1);
            int right = to.Y == from.Y && to.X > from.X ? to.X : from.X + Zoomed(8);      // (the last one before a wrap)
            if (p.X >= from.X && p.X < right && p.Y >= from.Y && p.Y < from.Y + Zoomed(MarkdownLayout.ClickRow(l.Block))) return true;
        }
        return false;
    }
}
