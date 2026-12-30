namespace Twin;

// PaneView: the outline level buttons at the foot of the view, left of the zoom (LevelBar).
internal sealed partial class PaneView
{
    private LevelBar? _levelBar;
    private LevelBar Levels => _levelBar ??= new(v => Px(v), () => _editor);

    // Returns the room left for the rest.
    private Rectangle DrawLevels(Graphics g, Palette p, Rectangle room)
    {
        var rest = Levels.Place(room, s => TextRenderer.MeasureText(g, s, _small, Size.Empty, TextFormatFlags.NoPadding).Width);
        Levels.Draw(g, p, _small);
        return rest;
    }

    private void ClickLevel(Point at)
    {
        if (!ViewActive) _of!.EnterView();
        Capture = Levels.Press(at);
        Invalidate();
    }

    private bool LevelWheel(Point at, int delta) { if (!Levels.Wheel(at, delta)) return false; Invalidate(); return true; }

    protected override void WndProc(ref Message m)
    {
        if (Levels.Sideways(this, ref m)) { Invalidate(); return; }
        base.WndProc(ref m);
    }
}
