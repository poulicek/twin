using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Twin;

// TextEditor: while reading, each tag is a chip: a rectangle with rounded corners behind its name (the "#" is painted out, TextEditor.Tags). The box can
// colour only plain rectangles of characters, so the chip is laid into what it has painted (Box.PaintWithEmoji, as the emoji are), behind the letters: a
// pixel gets as much of the chip as it is paper. A selected tag and one with a search hit have none, their own colour shows.
internal sealed partial class TextEditor
{
    // The chips in sight, in the box. One is as high as its line's letters with their descenders, so in a table it stays clear of the room around them.
    private List<Rectangle> TagPills()
    {
        var pills = new List<Rectangle>();
        if (!_markdown || Edits || _filling || _making || _linesOf.Length != _box.TextLength || _seen.Length != _box.TextLength || _lines.Count == 0) return pills;
        var (from, to) = _box.InSight();
        int picked = _box.SelectionStart, end = picked + _box.SelectionLength;
        var hits = _finds ? Hits(_seen) : null;
        for (int n = LineAt(_lines, from); n < _lines.Count && _lines[n].Start <= to; n++)
        {
            if (Hidden(n)) continue;
            var l = _lines[n];
            foreach (var t in MarkdownTags.Of(l))
            {
                int start = l.Start + t.Start, stop = start + t.Length;
                if (end > picked && picked < stop && end > start) continue;
                if (hits != null && Enumerable.Range(0, hits.Count).Any(i => hits[i] < stop && hits[i] + _lengths[i] > start)) continue;
                Point first = _box.PlaceOf(start + 1), behind = _box.PlaceOf(stop);      // (the name alone: the "#" is not seen)
                // (wrapped or the last of the text: by its last letter)
                int right = behind.Y == first.Y && behind.X > first.X ? behind.X + Zoomed(ChipPad) : _box.PlaceOf(stop - 1).X + Zoomed(8 + ChipPad);
                int down = l.InTable ? 5 : 2;      // (the letters stand so much lower than the line begins)
                var pill = Rectangle.FromLTRB(Math.Max(0, first.X - Zoomed(ChipPad)), first.Y + Zoomed(down), right, first.Y + Zoomed(down + MarkdownLayout.LetterRow(l.Block)));
                if (pill.Width > 0 && pill.IntersectsWith(_box.ClientRectangle)) pills.Add(pill);
            }
        }
        return pills;
    }

    private const int ChipPad = 6;      // left and right of the name, at 96 DPI and 100 %

    private sealed partial class Box
    {
        public Func<List<Rectangle>>? PillsSeen;      // (set by the editor)
        private List<Rectangle> _drawnPills = new();

        private List<Rectangle> Pills() => PillsSeen?.Invoke() ?? new();

        // Into the picture the box has painted: paper becomes the pill's colour, letters stay, their soft edges get their share of it.
        private void DrawPill(nint dc, Rectangle at)
        {
            var p = Twin.Theme.P;
            var fill = TagChip.Fill(p.Back, p.Text, p.Accent, Twin.Theme.Dark);
            int paper = p.Back.ToArgb(), ink = p.Text.ToArgb();
            int[] tint = { fill.B - p.Back.B, fill.G - p.Back.G, fill.R - p.Back.R };
            using var picture = new Bitmap(at.Width, at.Height, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(picture))
            {
                var to = g.GetHdc();
                BitBlt(to, 0, 0, at.Width, at.Height, dc, at.Left, at.Top, 0xCC0020 /* SRCCOPY */);
                g.ReleaseHdc(to);
            }
            static int Far(int a, int b) => Math.Abs((a & 255) - (b & 255)) + Math.Abs((a >> 8 & 255) - (b >> 8 & 255)) + Math.Abs((a >> 16 & 255) - (b >> 16 & 255));
            double whole = Math.Max(1, Far(ink, paper)), r = Math.Min(at.Height / 2.0, at.Height * 0.26);      // (of the corners)
            var data = picture.LockBits(new(0, 0, at.Width, at.Height), ImageLockMode.ReadWrite, PixelFormat.Format32bppRgb);
            var pixels = new int[at.Width * at.Height];      // (a row of 32-bit pixels has no padding)
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            for (int y = 0; y < at.Height; y++)
                for (int x = 0; x < at.Width; x++)
                {
                    // how far outside the rectangle of the corners' centres, hence how much of the pixel is in the chip
                    double dx = x + 0.5 - Math.Clamp(x + 0.5, r, Math.Max(r, at.Width - r)), dy = y + 0.5 - Math.Clamp(y + 0.5, r, Math.Max(r, at.Height - r));
                    double inside = Math.Clamp(r - Math.Sqrt(dx * dx + dy * dy) + 0.5, 0, 1);
                    int c = pixels[y * at.Width + x];
                    double share = inside * Math.Clamp(1 - Far(c, paper) / whole, 0, 1);
                    if (share <= 0) continue;
                    int made = 0;
                    for (int k = 0; k < 3; k++) made |= Math.Clamp((c >> 8 * k & 255) + (int)Math.Round(tint[k] * share), 0, 255) << 8 * k;
                    pixels[y * at.Width + x] = made;
                }
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            picture.UnlockBits(data);
            using var on = Graphics.FromHdc(dc);
            on.DrawImageUnscaled(picture, at.Location);
        }
    }
}
