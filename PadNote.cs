namespace Twin;

// Twinpad on top of the other windows is a sticky note: only read, smaller, on coloured paper. Here its colours, its sizes and where it stands; the window: PadForm.Note.
// Pure. Tests: tests/PadNoteTests.cs.
internal static class PadNote
{
    public const int Zoom = 85, LeastZoom = 60;      // of the text, in percent
    public const int Head = 32, Side = 320;          // at 96 DPI: the height of its header; how wide and high it is at first
    public static readonly Size Least = new(200, 120);

    // The strip its name and buttons stand on, and the thin line Windows draws around it. Light: a tint of the paper; dark: grey paper, as the notes of Windows.
    public static Color Strip(bool dark) => dark ? Color.FromArgb(70, 64, 42) : Color.FromArgb(255, 238, 158);
    public static Color Edge(bool dark) => dark ? Color.FromArgb(96, 87, 54) : Color.FromArgb(226, 208, 126);

    // The colours of the text and what is around it, over those of the window. Dialogs keep theirs.
    public static void Tint(Palette p, bool dark)
    {
        (p.Back, p.Text, p.Dim, p.Stroke, p.Hover, p.Thumb, p.ThumbHot) = dark
            ? (Color.FromArgb(45, 44, 40), Color.FromArgb(240, 238, 230), Color.FromArgb(182, 177, 158), Color.FromArgb(78, 74, 60), Color.FromArgb(94, 86, 58), Color.FromArgb(112, 106, 84), Color.FromArgb(150, 142, 112))
            : (Color.FromArgb(255, 247, 209), Color.FromArgb(32, 31, 26), Color.FromArgb(106, 98, 62), Color.FromArgb(234, 220, 160), Color.FromArgb(245, 224, 128), Color.FromArgb(205, 190, 125), Color.FromArgb(170, 154, 90));
        if (dark) p.Accent = p.AccentText;      // (links: the accent itself is too dark on this paper)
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
