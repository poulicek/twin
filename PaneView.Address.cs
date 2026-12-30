namespace Twin;

// PaneView: the address bar in a narrow panel. AddressRow decides what it shows; while something is typed in a narrow one, the box covers the whole row.
internal sealed partial class PaneView
{
    private AddressRow _row = AddressRow.Start;
    private bool _boxOpen;      // an address or a search is being typed
    private int _crumbEnd;      // the crumbs end here: at the copy button, in a narrow bar at its own end
    private bool Covered => _boxOpen && Narrow;      // the box lies over the buttons
    public bool Narrow => _row.Narrow;      // the path does not fit: the whole bar is the places button, its menu offers the path

    // The menus of a narrow bar offer the search, because the bar itself is their button.
    public bool OffersSearch => Narrow && !_search && _loc.CanSearch;

    // Said instead of opening the box for a path (by key; a click on a narrow bar is the places button).
    private bool NoBox()
    {
        if (_row.Opens(_search)) return false;
        ShowMessage("The panel is too narrow for the address box");
        return true;
    }

    private void PlaceAddress()
    {
        _row = AddressRow.Place(Width, v => Px(v), TooNarrow, _nav.Forward.Count > 0, _fwdT, HasViewButton, _viewT, _row);
        int by = (_barH - _btn) / 2, bx = Px(AddressRow.Edge);
        _rBack = Narrow ? Rectangle.Empty : new Rectangle(bx, by, _btn, _btn);
        _rFwd = new Rectangle(Narrow ? bx : bx + _btn + Px(2), by, _btn, _btn);
        _rView = new Rectangle(Width - bx - _btn, by, _btn, _btn);      // the view button, right of the address bar: it slides in like the forward button (the bar makes room)
        _rAddr = Covered ? new Rectangle(bx, by, Math.Max(_btn, Width - 2 * bx), _btn) : new Rectangle(_row.X, by, _row.Right - _row.X, _btn);
        _rPlaces = new Rectangle(_rAddr.X + Px(3), _rAddr.Y + Px(3), Narrow && !Covered ? _rAddr.Width - Px(6) : _icon + Px(12), _rAddr.Height - Px(6));     // the folder icon doubles as the places button
        _rCopy = Narrow ? Rectangle.Empty : new Rectangle(_rAddr.Right - Px(30), _rAddr.Y, Px(28), _rAddr.Height);      // copy-path button, hover only
        _crumbEnd = Narrow ? _rAddr.Right - Px(4) : _rCopy.X;
        for (int i = 0; i < _rOpt.Length; i++)      // at the right end of the box; the text comes first when there is not room for both
            _rOpt[i] = Narrow ? Rectangle.Empty : new Rectangle(_rAddr.Right - Px(2) - Px(28) * (_rOpt.Length - i), _rAddr.Y, Px(28), _rAddr.Height);
        _rExit = Narrow && _search && BoxFits ? new Rectangle(_rAddr.Right - Px(30), _rAddr.Y, Px(28), _rAddr.Height) : Rectangle.Empty;      // a narrow bar has the button that closes the search instead
        PlaceSearchBox();
    }

    private bool BoxFits => _boxOpen || _rAddr.Width >= Px(70);
    private void OpenBox() { _boxOpen = true; Relayout(); Invalidate(); }
    private void CloseBox() { if (!_boxOpen) return; _boxOpen = false; Relayout(); Invalidate(); }
    private void FocusBox() { OpenBox(); _sbox.Focus(); }      // (opened first: a hidden box takes no focus)

    public void CopyPath() => CopyText(_path, "Path copied to clipboard");
}
