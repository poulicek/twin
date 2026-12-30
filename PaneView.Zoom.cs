namespace Twin;

// PaneView: the zoom of the F3 view (ViewZoom). It works only while the view is the active one (ViewSession.Active); a click on its buttons activates it
// first. Over a picture the list has the keys and gives those of the zoom to the view (PictureKey). A picture's zoom lasts until the next item, a text's (TextEditor.Zoom) for all texts.
internal sealed partial class PaneView
{
    private int _picZoom = ViewZoom.Normal, _turned;
    private PointF _picAt = ViewZoom.Middle;
    private Size _picFit;                // the picture at 100%, as it was last drawn (empty = none)
    private Rectangle _picView;          // where it is seen
    private Point? _push;                // the mouse holds the picture here
    private ZoomBar? _zoomBar;
    private ZoomBar ZoomButtons => _zoomBar ??= new(v => Px(v), () => Zoom);

    private bool PictureActive => ListKeysView && _of!.ViewedKind == FullKind.Picture;
    private bool ViewActive => TextShown ? EditorFocused : PictureActive;
    internal int Zoom => TextShown ? _editor!.Zoom : _picZoom;
    private bool PictureCut => !_picFit.IsEmpty && ViewZoom.Cut(_picView.Size, _picFit, _picZoom);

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

    // A key of the list while the picture is the active one; false = the list's.
    private bool PictureKey(Keys key)
    {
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

    private void ClickZoom(Point at)
    {
        if (ZoomButtons.Press(at) is not { } to) return;
        if (!ViewActive) _of!.EnterView();
        ZoomTo(to);
    }

    // The size at the right end of the status line. Returns the room left for the rest.
    private Rectangle DrawZoom(Graphics g, Palette p, Rectangle room)
    {
        var rest = ZoomButtons.Place(room, FootWidth);
        ZoomButtons.Draw(g, p, _small, _iconsSmall, ViewActive);
        return rest;
    }
}
