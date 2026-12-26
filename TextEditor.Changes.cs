namespace Twin;

// TextEditor: a bar left of every line that is not as it was when the text was opened (ChangedLines), a short stroke where lines are missing, and for the
// whole text a small rectangle behind the thumb of the scroll bar where each change begins. They stay, saved
// or not, while editing and while reading, as long as "Discard changes" can take the changes back. They are drawn beside the box, not in it: the
// text knows nothing of them. A text that began empty has none: all of it is new.
internal sealed partial class TextEditor
{
    private string[] _asOpened = [];      // the lines as the box showed them when the text was opened
    private string? _changesOf;           // the text _changes and _starts are of
    private List<(int First, int Count)> _changes = new();
    private int[] _starts = [];           // where its lines begin
    private List<(Rectangle At, bool Missing)> _changesShown = new(), _overview = new(), _overviewShown = new();
    private (string? Text, int Whole, int Track, int Width) _overviewOf;
    private List<(int Middle, int At)> _overviewPlaces = new();      // of each change marked there: the middle of its mark, and where in the whole text it begins

    private Rectangle ChangeStrip => new(0, _box.Top, _box.Left, _clip.Height);

    // The text just filled in is what later ones are compared with.
    private void ChangesFromHere() { _asOpened = _seen.Split('\n'); _changesOf = null; }

    // Where the marks stand now, those in sight only.
    internal List<(Rectangle At, bool Missing)> ChangeMarks()
    {
        var marks = new List<(Rectangle At, bool Missing)>();
        if (!HasChanges()) return marks;
        var strip = ChangeStrip;
        var (from, to) = _box.InSight();
        foreach (var change in _changes)
        {
            var (first, end) = Seen(change);
            if (end < _starts.Length && _starts[end] < from) continue;
            if (first < _starts.Length && _starts[first] > to) break;
            int top = TopOf(first);
            if (end > first)
            {
                var bar = Rectangle.Intersect(new(0, strip.Top + top + Px(2), Px(2), TopOf(end) - top - Px(4)), strip);
                if (bar.Height > 0) marks.Add((bar, false));
            }
            else
            {
                int y = Math.Clamp(top - Px(1), 0, Math.Max(0, strip.Height - Px(2)));
                if (Math.Abs(y - top) <= Px(2)) marks.Add((new(0, strip.Top + y, Px(4), Px(2)), true));
            }
        }
        return marks;
    }

    // A small rectangle for each change of the whole text, in the column of the thumb: where in the text it begins. None while all of it is seen.
    internal List<(Rectangle At, bool Missing)> ChangeOverview()
    {
        if (!HasChanges()) return [];
        int whole = _box.Whole, track = Strip.Height - Px(8);
        if (track <= 0 || Thumb().IsEmpty) return [];
        var now = (_seen, whole, track, Width);
        if (ReferenceEquals(_overviewOf.Text, _seen) && _overviewOf == now) return _overview;      // (scrolling moves none of them)
        var marks = new List<(Rectangle At, bool Missing)>();
        var places = new List<(int Middle, int At)>();
        int scrolled = _box.ScrollAt.Y;
        foreach (var (first, end) in Apart(track))
        {
            int high = Px(6);
            var at = new Rectangle(Width - Px(2) - Px(4), Strip.Top + Px(4) + ScrollThumb.Mark(TopOf(first) + scrolled, whole, track, high), Px(4), high);
            places.Add((at.Top + high / 2, TopOf(first) + scrolled));
            // (those that touch are one, so that a text changed all over has no more of them than the bar has rows)
            if (marks.Count > 0 && marks[^1] is var (last, missing) && missing == end <= first && at.Top <= last.Bottom) marks[^1] = (Rectangle.Union(last, at), missing);
            else marks.Add((at, end <= first));
        }
        (_overviewOf, _overviewPlaces) = (now, places);
        return _overview = marks;
    }

    // Where in the whole text the change begins whose mark in the scroll bar is at a point (null: none is; the thumb is over the marks).
    private int? ChangeAt(Point p)
    {
        var thumb = Thumb();
        if (!Strip.Contains(p) || p.Y >= thumb.Top && p.Y < thumb.Bottom || !ChangeOverview().Any(m => p.Y >= m.At.Top - Px(2) && p.Y < m.At.Bottom + Px(2))) return null;
        return _overviewPlaces.MinBy(c => Math.Abs(c.Middle - p.Y)).At;
    }

    // The change comes to the upper third of the view, with something around it.
    private void GoToChange(int at) => _box.GoTo(at - _box.ClientSize.Height / 3);

    // The changes for so many rows of the bar: when there are more of them, only those that begin a row apart (asking the box for each place takes long).
    private IEnumerable<(int First, int End)> Apart(int rows)
    {
        int near = _changes.Count <= rows ? 0 : _seen.Length / rows, before = -1;
        foreach (var change in _changes)
        {
            var (first, end) = Seen(change);
            int at = first < _starts.Length ? _starts[first] : _seen.Length;
            if (before >= 0 && at - before < near) continue;
            before = at;
            yield return (first, end);
        }
    }

    // Is there anything to mark, and is the box where it can be asked for the places?
    private bool HasChanges()
    {
        if (!Changed || _asOpened is [""] || !_box.IsHandleCreated || _seen.Length != _box.TextLength || _markdown && _linesOf.Length != _seen.Length) return false;
        if (!ReferenceEquals(_changesOf, _seen))
        {
            var lines = _seen.Split('\n');
            _changes = ChangedLines.Of(_asOpened, lines);
            _starts = new int[lines.Length];
            for (int i = 1; i < lines.Length; i++) _starts[i] = _starts[i - 1] + lines[i - 1].Length + 1;
            _changesOf = _seen;
        }
        return true;
    }

    private int TopOf(int line) => line < _starts.Length ? _box.PlaceOf(_starts[line]).Y : _box.Whole - _box.ScrollAt.Y;

    // The lines a change is marked at, the last one not included: what is under a folded item is marked at the item.
    private (int First, int End) Seen((int First, int Count) change)
    {
        bool Hidden(int n) => _markdown && n < _starts.Length && _folds.Hidden(n);
        int first = change.First, end = change.First + change.Count;
        while (first > 0 && Hidden(first)) first--;
        while (Hidden(end)) end++;
        return (first, end);
    }

    // The marks go with the text, at once, as the thumb does. What is shown is noted here, not when painting: a paint may be of another part only.
    private void MoveChanges()
    {
        List<(Rectangle At, bool Missing)> beside = ChangeMarks(), overview = ChangeOverview();
        bool moved = !beside.SequenceEqual(_changesShown), other = !overview.SequenceEqual(_overviewShown);
        if (!moved && !other) return;
        (_changesShown, _overviewShown) = (beside, overview);
        if (moved) Invalidate(ChangeStrip);
        if (other) Invalidate(Strip);
        if (!_filling && !_styling) Update();
    }

    private void DrawChanges(Graphics g, List<(Rectangle At, bool Missing)> marks)
    {
        foreach (var (at, missing) in marks)
        {
            using var ink = new SolidBrush(missing ? Twin.Theme.P.Danger : Twin.Theme.P.Accent);
            g.FillRectangle(ink, at);
        }
    }
}
