namespace Twin;

// How large the shown text is, in percent of its ordinary size: the steps of the buttons, the keys and the wheel (as Notepad's). Pure. Tests: tests/TextZoomTests.cs.
internal static class TextZoom
{
    public const int Normal = 100, Least = 10, Most = 500;
    private const int By = 10, Notch = 120;

    public static int Step(int now, int steps) => Math.Clamp(now + steps * By, Least, Most);

    // Whole steps out of the wheel's turning; `rest` keeps what is not one yet (a touchpad turns it in small ones).
    public static int Turned(ref int rest, int delta)
    {
        if (Math.Sign(rest) != Math.Sign(delta)) rest = 0;
        rest += delta;
        int steps = rest / Notch;
        rest -= steps * Notch;
        return steps;
    }
}
