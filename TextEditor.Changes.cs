namespace Twin;

// TextEditor: a bar left of every line that is not as it was when the text was opened (ChangedLines), a short stroke where lines are missing, and the same small
// beside the thumb of the scroll bar, for the whole text. They stay, saved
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
                var bar = Rectangle.Intersect(new(Px(2), strip.Top + top, Px(3), TopOf(end) - top), strip);
                if (bar.Height > 0) marks.Add((bar, false));
            }
            else
            {
                int y = Math.Clamp(top - Px(1), 0, Math.Max(0, strip.Height - Px(2)));
                if (Math.Abs(y - top) <= Px(2)) marks.Add((new(Px(1), strip.Top + y, Px(6), Px(2)), true));
            }
        }
        return marks;
    }

    // The same of the whole text, beside the thumb of the scroll bar: where in the text the changes are. None while all of it is seen.
    internal List<(Rectangle At, bool Missing)> ChangeOverview()
    {
        if (!HasChanges()) return [];
        int whole = _box.Whole, track = Strip.Height - Px(8);
        if (track <= 0 || Thumb().IsEmpty) return [];
        var now = (_seen, whole, track, Width);
        if (ReferenceEquals(_overviewOf.Text, _seen) && _overviewOf == now) return _overview;      // (scrolling moves none of them)
        var marks = new List<(Rectangle At, bool Missing)>();
        int scrolled = _box.ScrollAt.Y;
        foreach (var (first, end) in Apart(track))
        {
            int from = TopOf(first) + scrolled, to = end > first ? TopOf(end) + scrolled : from;
            var (y, h) = ScrollThumb.Mark(from, to, whole, track, Px(end > first ? 3 : 2));
            var at = new Rectangle(Width - Px(11), Strip.Top + Px(4) + y, Px(3), h);
            // (those that touch are one, so that a text changed all over has no more of them than the bar has rows)
            if (marks.Count > 0 && marks[^1] is var (last, missing) && missing == end <= first && at.Top <= last.Bottom) marks[^1] = (Rectangle.Union(last, at), missing);
            else marks.Add((at, end <= first));
        }
        _overviewOf = now;
        return _overview = marks;
    }

    // The changes for so many rows of the bar: when there are more of them, those less than a row apart are one (asking the box for each place takes long).
    private IEnumerable<(int First, int End)> Apart(int rows)
    {
        if (_changes.Count <= rows) return _changes.Select(Seen);
        int near = _seen.Length / rows;
        var some = new List<(int First, int End)>();
        foreach (var change in _changes)
        {
            var (first, end) = Seen(change);
            if (some.Count > 0 && _starts[Math.Min(first, _starts.Length - 1)] - _starts[Math.Min(some[^1].End, _starts.Length - 1)] < near) some[^1] = (some[^1].First, Math.Max(some[^1].End, end));
            else some.Add((first, end));
        }
        return some;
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
