namespace Twin;

// The frames of list items folding and unfolding: between the text as it was seen and as it is seen now, each line's row goes from where it stood to
// where it stands, a row that goes away or comes shrinking to nothing or growing from it, its lower part first seen (it slides out from under the one
// above). One seen in both keeps its words where its top is, also when the room below them changes (that of a branch goes to the folded item). Pure; TextEditor takes the two pictures and draws (TextEditor.Glide). Tests: tests/FoldMotionTests.cs.
internal static class FoldMotion
{
    public const int Lasts = 150;      // milliseconds

    // A row in one of the pictures, from its top to the next one's, in pixels of the view; a line that is not seen has no height.
    public readonly record struct Row(int Top, int Bottom);

    // What to draw: so high a stretch of the old or the new picture from Source down, at Y.
    public readonly record struct Piece(bool FromAfter, int Source, int Y, int Height);

    // Quick at first, then settling. t: 0 to 1.
    public static double Ease(double t) { double left = 1 - Math.Clamp(t, 0, 1); return 1 - left * left * left; }

    // `before` and `after`: the rows of the same lines. view: the height of what is seen.
    public static List<Piece> Frame(IReadOnlyList<Row> before, IReadOnlyList<Row> after, double t, int view)
    {
        var pieces = new List<Piece>();
        double e = Ease(t);
        int Between(int a, int b) => (int)Math.Round(a + (b - a) * e);
        int count = Math.Min(before.Count, after.Count);
        // Where a row that goes away or comes is a line of no height: under the words of the line above it, not under the room that line has then, which
        // may reach further down than the row stood; its rows would move to the middle from both sides.
        Row[] Closed(IReadOnlyList<Row> open, IReadOnlyList<Row> closed)
        {
            var rows = new Row[count];
            for (int i = 0, edge = 0; i < count; i++)
            {
                rows[i] = closed[i];
                bool goes = Gone(closed[i]) && !Gone(open[i]);
                if (!goes) continue;
                if (i == 0 || !(Gone(closed[i - 1]) && !Gone(open[i - 1]))) edge = Math.Min(closed[i].Top, open[i].Top + (i > 0 ? closed[i - 1].Top - open[i - 1].Top : 0));
                rows[i] = new(edge, edge);
            }
            return rows;
        }
        static bool Gone(Row r) => r.Bottom <= r.Top;
        var (from, to) = (Closed(after, before), Closed(before, after));
        for (int i = 0; i < count; i++)
        {
            Row was = from[i], now = to[i];
            int top = Between(was.Top, now.Top), height = Between(was.Bottom, now.Bottom) - top;
            if (height <= 0 || top >= view || top + height <= 0) continue;
            // (the new picture has it where it is seen there, else only the old one does)
            bool fresh = now.Bottom > now.Top && now.Top < view && now.Bottom > 0;
            var (seen, other) = fresh ? (now, was) : (was, now);
            if (was.Bottom <= was.Top || now.Bottom <= now.Top) { pieces.Add(new(fresh, seen.Bottom - height, top, height)); continue; }
            int has = seen.Bottom - seen.Top;
            pieces.Add(new(fresh, seen.Top, top, Math.Min(height, has)));
            if (height > has) pieces.Add(new(!fresh, other.Top + has, top + has, height - has));
        }
        return pieces;
    }
}
