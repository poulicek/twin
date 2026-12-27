namespace Twin;

// The marks of places of the whole text in the scroll bar (changes, find hits): which of too many are looked at at all, the small rectangles of one colour
// that touch as one, and the place whose mark is nearest to the mouse. Pure. Tests: tests/ScrollMarksTests.cs.
internal sealed class ScrollMarks<T>
{
    private readonly List<(int Middle, T Place)> _places = new();

    public readonly List<(Rectangle At, bool Kind)> Marks = new();

    public void Add(Rectangle at, bool kind, T place)
    {
        _places.Add((at.Top + at.Height / 2, place));
        if (Marks.Count > 0 && Marks[^1] is var (last, was) && was == kind && at.Top <= last.Bottom) Marks[^1] = (Rectangle.Union(last, at), kind);
        else Marks.Add((at, kind));
    }

    public bool Has(Func<T, bool> what) => _places.Any(p => what(p.Place));

    // The place whose mark is at a height (false: none is there, a little off counts).
    public bool At(int y, int off, out T place, out int middle)
    {
        (middle, place) = (0, default!);
        if (!Marks.Any(m => y >= m.At.Top - off && y < m.At.Bottom + off)) return false;
        (middle, place) = _places.MinBy(p => Math.Abs(p.Middle - y));
        return true;
    }

    // Of `count` places for a bar of `rows` rows in a text `length` long: when there are more places than rows, only those a row apart are asked about
    // (asking the box for where each one stands takes long).
    public static IEnumerable<int> Apart(int count, Func<int, int> at, int length, int rows)
    {
        int near = count <= rows ? 0 : length / Math.Max(1, rows), before = -1;
        for (int i = 0; i < count; i++)
        {
            int here = at(i);
            if (before >= 0 && here - before < near) continue;
            before = here;
            yield return i;
        }
    }
}
