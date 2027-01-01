namespace Twin;

// PaneView: the filter of the plain list, in the place of the column header: everything, texts, or pictures and videos (rules: PlainList). It is chosen anew by the item under the cursor each time the
// list becomes plain. Tests: tests/PairPanelTests.cs.
internal sealed partial class PaneView
{
    private static readonly string[] Filters = ["All", "Text", "Media"];      // (as PlainFilter)
    private static readonly string[] FilterTips = ["All files, in the order of the list", "Text files by the day they were created", "Pictures and videos by the day they were created"];

    // They share the width of a narrow list; in a wider one they are as wide as the options of the tiles.
    private List<(string Text, Rectangle R)> FilterChips()
    {
        int h = _hdrH - Px(12), y = _barH + (_hdrH - h) / 2, x = Px(10), seg = Math.Min(Px(90), (Width - 2 * x) / Filters.Length);
        return seg <= 0 ? [] : Filters.Select((t, i) => (t, new Rectangle(x + i * seg, y, seg, h))).ToList();
    }

    private void DrawFilter(Graphics g, Palette p)
    {
        Gfx.Line(g, p.Stroke, Px(8), _barH - 1, Width - Px(8), _barH - 1);      // (in line with that under the view's header)
        if (FilterChips() is not { Count: > 0 } chips) return;
        DrawSegments(g, p, chips.Select((c, i) => (c.Text, c.R, (int?)_list.Filter == i, _hover == new Spot(Part.Filter, i))).ToList(), arrow: false);
    }

    // The button of a new text, always in sight below the rows. It is the last item of the list, so the cursor comes to it, too.
    private Rectangle AddRect => new(Px(8), Height - _statH - Px(6) - Px(34), Math.Max(0, Width - Px(16)), Px(34));

    private void DrawAdd(Graphics g, Palette p, bool on)
    {
        bool here = _cursor == _items.Count - 1;
        DrawButton(g, p, AddRect, here ? on ? p.CursorOn : p.CursorOff : _rowHover == _items.Count - 1 ? p.Hover : p.Field, here && on ? p.Accent : p.Stroke, "\uE710", _items[^1].Stem);
    }

    // A file that is no longer shown gives the cursor to the newest one that is.
    private void Choose(PlainFilter filter)
    {
        if (!_plain || _list.Filter == filter) return;
        CancelEdit(false); _qs = "";
        var was = Current;
        _list.Filter = filter;
        if (Current != was)
        {
            int newest = PlainList.ByCreation(filter) ? _items.FindLastIndex(x => x.IsItem && !x.IsDir) : -1;
            _cursor = Math.Max(0, newest);
        }
        Relayout(); EnsureVisible(); Invalidate();
    }
}
