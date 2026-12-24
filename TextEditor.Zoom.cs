namespace Twin;

// TextEditor: the size of the text (ViewZoom), changed by the host's buttons, Ctrl + wheel and Ctrl with +, - and 0. It is the box's own zoom, so neither
// the text nor its look is touched; it stays for the next files. What is placed in the text by pixels goes through Zoomed.
internal sealed partial class TextEditor
{
    private int _turned;      // what of the wheel's turning is no step yet

    public int Zoom { get; private set; } = ViewZoom.Normal;

    public void ZoomBy(int steps) => ZoomTo(ViewZoom.Step(Zoom, steps));

    public void ZoomTo(int percent)
    {
        if (percent == Zoom) return;
        Zoom = percent;
        Painting(() => _box.Quietly(() => _box.ZoomFactor = percent / 100f, frozen: false));
        if (_thumbs.Count > 0) Restyle();
        if (_markdown) { _stops = ""; LineUpColumns(Lines()); }      // (letters do not grow evenly)
        PlaceRules(); UpdateBar(); Spell(); Light();
        Invalidate();
        StatusChanged?.Invoke();
    }

    // A new text takes the box back to its ordinary size.
    private void KeepZoom() { if (_box.ZoomFactor != Zoom / 100f) _box.ZoomFactor = Zoom / 100f; }

    // Ctrl + wheel, wherever over the view; only while the text or its find bar has the keys.
    public void ZoomWheel(int delta) { CtrlWheel?.Invoke(); if (ContainsFocus) Turn(delta); }
    public event Action? CtrlWheel;      // (a use of Ctrl: the host shows no Ctrl card)
    internal void Turn(int delta) => ZoomBy(ViewZoom.Turned(ref _turned, delta));

    private int Zoomed(float v) => (int)Math.Round(v * DeviceDpi / 96.0 * Zoom / 100);

    private bool ZoomKey(Keys key)
    {
        if (ViewZoom.Press(key, Zoom) is not { } to) return false;
        ZoomTo(to);
        return true;
    }
}
