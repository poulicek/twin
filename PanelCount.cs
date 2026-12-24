namespace Twin;

// One panel or two. Ctrl+P is the user's choice and is kept. A narrow window shows one panel on its own (not kept); widening it by hand brings the
// second one back, and that replaces a chosen single panel too. While the window opens (maximized), a chosen single panel stays. Pure: widths are client widths in pixels. `save` = what to keep in Settings.SinglePane (null = nothing changed there).
// Tests: tests/PanelCountTests.cs.
internal sealed class PanelCount(bool single)
{
    private int _last;                  // width at the previous resize: the second panel is added back only while growing
    private bool _chosen = single;      // one panel because of Ctrl+P, not because of the width
    private bool _shown;

    public bool Single { get; private set; } = single;

    // Ctrl+P: the user's choice.
    public bool Toggle() => _chosen = Single = !Single;

    // The window is up: from now on its size changes are the user's.
    public void Shown() => _shown = true;

    // The size is taken as it is (after a toggle, at load).
    public void Seen(int width) => _last = width;

    public bool? Resized(int width, int narrow, int wide)
    {
        bool grew = width > _last; _last = width;
        if (!Single && width < narrow) Single = true;
        else if (Single && grew && width >= wide && (_shown || !_chosen))
        {
            Single = false;
            if (_chosen) return _chosen = false;
        }
        return null;
    }
}
