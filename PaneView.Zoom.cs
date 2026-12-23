namespace Twin;

// PaneView: the F3 view activated, and its zoom (ViewZoom). A text is activated by its editor having the keys, a picture by this panel having them while
// _keyed is set: Tab in the list or a click, Esc or Tab goes back. Only then does the zoom work; a click on its buttons activates the view first.
// The other keys go on to the list. A picture's zoom lasts until the next item, a text's (TextEditor.Zoom) for all texts.
internal sealed partial class PaneView
{
    private bool _keyed;                 // the picture shown here has the keys
    private int _picZoom = ViewZoom.Normal, _turned;
    private PointF _picAt = ViewZoom.Middle;
    private Size _picFit;                // the picture at 100%, as it was last drawn (empty = none)
    private Rectangle _picView;          // where it is seen
    private Point? _push;                // the mouse holds the picture here
    private Rectangle _rZoomOut, _rZoom, _rZoomIn;      // at the right end of the status line: smaller, the size (a click: 100%), larger

    private bool PictureActive => _of != null && _keyed && Focused && !TextShown;
    private bool ViewActive => TextShown ? EditorFocused : PictureActive;
    private int Zoom => TextShown ? _editor!.Zoom : _picZoom;
    private bool PictureCut => !_picFit.IsEmpty && ViewZoom.Cut(_picView.Size, _picFit, _picZoom);

    // The keys go to what is shown here. (_keyed first: getting the keys ends a view that is not activated.)
    private void TakeKeys()
    {
        if (_of == null) return;
        if (TextShown) { if (!EditorFocused) _editor!.Activate(toEnd: false); return; }
        _keyed = true;
        Focus(); Invalidate();
    }

    private void GiveKeysBack()
    {
        if (!_keyed) return;
        bool focused = Focused;
        _keyed = false; _push = null;
        if (focused) _of?.Focus();
        Invalidate();
    }

    private void ResetPicture() { _picZoom = ViewZoom.Normal; _picAt = ViewZoom.Middle; _picFit = Size.Empty; _push = null; _turned = 0; }

    // `at`: what is seen there stays there (else the middle).
    private void ZoomTo(int percent, Point? at = null)
    {
        if (TextShown) { _editor!.ZoomTo(percent); return; }
        if (percent == _picZoom || _picFit.IsEmpty) return;
        _picAt = ViewZoom.Around(_picView, _picFit, _picZoom, percent, _picAt, at ?? new(_picView.X + _picView.Width / 2, _picView.Y + _picView.Height / 2));
        _picZoom = percent;
        Invalidate();
    }

    private void Push(int dx, int dy) { _picAt = ViewZoom.Moved(_picView.Size, _picFit, _picZoom, _picAt, dx, dy); Invalidate(); }

    // A key while the picture is activated; false = the list's.
    private bool PictureKey(Keys key)
    {
        if (key is Keys.Escape or Keys.Tab or (Keys.Shift | Keys.Tab)) { GiveKeysBack(); return true; }
        if (ViewZoom.Press(key, _picZoom) is { } to) { ZoomTo(to); return true; }
        if (!PictureCut) return false;
        int by = Px(60);
        switch (key)
        {
            case Keys.Left: Push(by, 0); return true;
            case Keys.Right: Push(-by, 0); return true;
            case Keys.Up: Push(0, by); return true;
            case Keys.Down: Push(0, -by); return true;
            default: return false;
        }
    }

    // The wheel over a view: with Ctrl the size, once activated; else through an enlarged picture, or to the next item. (A text scrolls by itself.)
    private void ViewWheel(MouseEventArgs e)
    {
        if ((ModifierKeys & Keys.Control) != 0)
        {
            if (TextShown) _editor!.ZoomWheel(e.Delta);
            else if (PictureActive && ViewZoom.Turned(ref _turned, e.Delta) is var steps and not 0) ZoomTo(ViewZoom.Step(_picZoom, steps), e.Location);
        }
        else if (TextShown || e.Delta == 0) return;
        else if (PictureCut) Push(0, e.Delta * Px(60) / 120);
        else _of!.StepFull(e.Delta > 0 ? -1 : 1);
    }

    private ViewButton ZoomButtonAt(Point at)
    {
        int now = Zoom;
        return _rZoomOut.Contains(at) && now > ViewZoom.Least ? ViewButton.ZoomOut : _rZoomIn.Contains(at) && now < ViewZoom.Most ? ViewButton.ZoomIn
            : _rZoom.Contains(at) && now != ViewZoom.Normal ? ViewButton.ZoomReset : ViewButton.None;
    }

    private void ClickZoom(ViewButton b)
    {
        TakeKeys();
        ZoomTo(b == ViewButton.ZoomReset ? ViewZoom.Normal : ViewZoom.Step(Zoom, b == ViewButton.ZoomIn ? 1 : -1));
    }

    // The size at the right end of the status line, dimmed until the view is activated. Returns the room left for the rest.
    private Rectangle DrawZoom(Graphics g, Palette p, Rectangle room)
    {
        const TextFormatFlags middle = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
        int now = Zoom;
        bool active = ViewActive;
        int top = room.Y + Px(3), h = room.Height - Px(6), wide = TextRenderer.MeasureText(g, $"{ViewZoom.Most}%", _small, Size.Empty, TextFormatFlags.NoPadding).Width + 2 * Px(6);
        _rZoomIn = new(room.Right - Px(8) - h, top, h, h);
        _rZoom = new(_rZoomIn.X - wide, top, wide, h);
        _rZoomOut = new(_rZoom.X - h, top, h, h);
        var off = Theme.Blend(p.Dim, p.Back, 0.55);      // (as Back with nowhere to go)
        Color Of(ViewButton b, Rectangle r, bool can, Color idle, Color not)
        {
            if (!can) return not;
            if (_hoverView != b) return active ? idle : p.Dim;
            Gfx.FillRound(g, p.Hover, r, Px(4));
            return p.Text;
        }
        Gfx.Glyph(g, "\uE738", _iconsSmall, _rZoomOut, Of(ViewButton.ZoomOut, _rZoomOut, now > ViewZoom.Least, p.Text, off));
        TextRenderer.DrawText(g, $"{now}%", _small, _rZoom, Of(ViewButton.ZoomReset, _rZoom, now != ViewZoom.Normal, p.AccentText, p.Dim), middle);
        Gfx.Glyph(g, "\uE710", _iconsSmall, _rZoomIn, Of(ViewButton.ZoomIn, _rZoomIn, now < ViewZoom.Most, p.Text, off));
        return Rectangle.FromLTRB(room.X, room.Y, _rZoomOut.X, room.Bottom);
    }
}
