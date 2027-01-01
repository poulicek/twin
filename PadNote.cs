namespace Twin;

// Twinpad as a sticky note: only read (its tasks can be completed), smaller, with a yellow band. Here its colours, its sizes and where it stands; the window: PadForm.Note.
// Pure. Tests: tests/PadNoteTests.cs.
internal static class PadNote
{
    public const int Zoom = 100, LeastZoom = 60;      // of the text, in percent
    public const int Head = 32, Side = 312;          // at 96 DPI: the height of its header; how wide and high it opens, every time
    public static readonly Size Least = new(200, 120);

    // Neutral, as the windows of Windows 11: only the band along its upper edge has the yellow of a sticky note. The strip: under its name and buttons; the edge: the thin line Windows draws around it.
    public const int BandHeight = 3;      // at 96 DPI
    public static readonly Color Band = Color.FromArgb(255, 205, 40);
    public static Color Strip(bool dark) => dark ? Color.FromArgb(54, 54, 54) : Color.FromArgb(243, 243, 243);
    public static Color Edge(bool dark) => dark ? Color.FromArgb(76, 76, 76) : Color.FromArgb(204, 204, 204);

    // The colours of the text and what is around it, over those of the window: dark paper is lighter than the pad's, to stand out from windows under it. Dialogs keep theirs.
    public static void Tint(Palette p, bool dark)
    {
        p.Dim = dark ? Color.FromArgb(170, 170, 170) : Color.FromArgb(100, 100, 100);
        p.Hover = dark ? Color.FromArgb(72, 72, 72) : Color.FromArgb(226, 226, 226);
        if (!dark) { (p.Back, p.Text) = (Color.White, Color.FromArgb(27, 27, 27)); return; }
        (p.Back, p.Text, p.Stroke) = (Color.FromArgb(44, 44, 44), Color.FromArgb(240, 240, 240), Color.FromArgb(76, 76, 76));
        p.Link = p.AccentText;      // (the accent itself is too dark on this paper; it stays, for the buttons of dialogs)
    }

    // Out of the pad's upper right corner, where its buttons are.
    public static Rectangle Start(Rectangle pad, Size note, Rectangle work) => Within(new(pad.Right - note.Width, pad.Top, note.Width, note.Height), work);

    // The pad again: where it was, or as much further as the note was moved meanwhile (by its upper right corner).
    public static Rectangle Back(Rectangle pad, Rectangle start, Rectangle now, Rectangle work)
    {
        int dx = now.Right - start.Right, dy = now.Top - start.Top;
        if (dx == 0 && dy == 0) return pad;
        pad.Offset(dx, dy);
        return Within(pad, work);
    }

    // Moved into the working area; what is larger begins at its upper left corner.
    private static Rectangle Within(Rectangle r, Rectangle work) =>
        new(Math.Max(work.Left, Math.Min(r.X, work.Right - r.Width)), Math.Max(work.Top, Math.Min(r.Y, work.Bottom - r.Height)), r.Width, r.Height);
}
