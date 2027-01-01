namespace Twin;

// PaneView: the way into a preview by mouse: a button on the row under the mouse and on the cursor's, and on such a tile, while no preview is open beside them (then the
// cursor alone shows the next one). It is there only for what has something to show (FullView). Tests: tests/PairPanelTests.cs.
internal sealed partial class PaneView
{
    private const string PreviewGlyph = "\uE890";
    private int _rowHover = -1;          // the row under the mouse
    private bool _pressedPreview;        // the last press was on the button: a second one is no double click on the item

    // Does F3 show something for the item under the cursor? For the menu: null = no row there, else what it says.
    public string? PreviewRow => _viewer != null ? "Close preview" : Shows(Current) ? "Preview" : null;

    private bool Shows(Entry? e) => FullView.Opens(KindOf(e));
    private bool OffersPreview(int i, int hover) => (i == hover || i == _cursor) && i >= 0 && i < _items.Count && _of == null && _viewer == null && !_edit.Visible && !_band && Shows(_items[i]);

    // At the end of the name; empty = it is not there.
    private Rectangle RowButton(int i)
    {
        if (Tiles || _gallery != null || !OffersPreview(i, _rowHover)) return Rectangle.Empty;
        int right = (InResults && _items[i].Folder != null && !Plain && !ShowPath ? _xSize - Px(8) : _xNameEnd - Px(2)), side = Px(24);
        return right < Px(120) ? Rectangle.Empty : new(right - side - Px(2), RowY(i) + (_rowH - Px(22)) / 2, side, Px(22));
    }

    private Rectangle TileButton(Rectangle tile, int i) => OffersPreview(i, _tileHover) ? new(tile.Right - Px(8) - Px(26), tile.Y + Px(8), Px(26), Px(26)) : Rectangle.Empty;

    // The item whose button is there; -1 = none.
    private int PreviewAt(Point at)
    {
        if (at.Y < RowsTop || at.Y >= RowsTop + RowsHeight) return -1;
        int i = Tiles ? TileAt(at) : RowAt(at.Y);
        return i >= 0 && i < _items.Count && (Tiles ? TileButton(TileRect(i), i) : RowButton(i)).Contains(at) ? i : -1;
    }

    private void HoverRow(int i)
    {
        if (i >= _items.Count) i = -1;
        if (i == _rowHover) return;
        int was = _rowHover; _rowHover = i;
        foreach (int row in new[] { was, i }) if (row >= 0) Invalidate(new Rectangle(0, RowY(row), Width, _rowH));
    }
}
