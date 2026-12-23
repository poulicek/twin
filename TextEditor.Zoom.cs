namespace Twin;

// TextEditor: the size of the text (TextZoom), changed by the host's buttons, Ctrl + wheel and Ctrl with +, - and 0. It is the box's own zoom, so neither
// the text nor its look is touched; it stays for the next files. What is placed in the text by pixels goes through Zoomed.
internal sealed partial class TextEditor
{
    private int _turned;      // what of the wheel's turning is no step yet

    public int Zoom { get; private set; } = TextZoom.Normal;

    public void ZoomBy(int steps) => ZoomTo(TextZoom.Step(Zoom, steps));

    public void ZoomTo(int percent)
    {
        if (percent == Zoom) return;
        Zoom = percent;
        Painting(() => _box.Quietly(() => _box.ZoomFactor = percent / 100f, frozen: false));
        if (_markdown) { _stops = ""; LineUpColumns(Lines()); }      // (letters do not grow evenly)
        PlaceRules(); UpdateBar(); Spell(); Light();
        Invalidate();
        StatusChanged?.Invoke();
    }

    // A new text takes the box back to its ordinary size.
    private void KeepZoom() { if (_box.ZoomFactor != Zoom / 100f) _box.ZoomFactor = Zoom / 100f; }

    // Ctrl + wheel, wherever over the view.
    public void ZoomWheel(int delta) => ZoomBy(TextZoom.Turned(ref _turned, delta));

    private int Zoomed(float v) => (int)Math.Round(v * DeviceDpi / 96.0 * Zoom / 100);

    private bool ZoomKey(Keys key)
    {
        switch (key)
        {
            case Keys.Control | Keys.Oemplus or (Keys.Control | Keys.Shift | Keys.Oemplus) or (Keys.Control | Keys.Add): ZoomBy(1); return true;
            case Keys.Control | Keys.OemMinus or (Keys.Control | Keys.Subtract): ZoomBy(-1); return true;
            case Keys.Control | Keys.D0 or (Keys.Control | Keys.NumPad0): ZoomTo(TextZoom.Normal); return true;
            default: return false;
        }
    }
}
