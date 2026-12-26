namespace Twin;

// TextEditor: a bar left of every line that is not as it was when the text was opened (ChangedLines), a short stroke where lines are missing. They stay, saved
// or not, while editing and while reading, as long as "Discard changes" can take the changes back. They are drawn beside the box, not in it: the
// text knows nothing of them. A text that began empty has none: all of it is new.
internal sealed partial class TextEditor
{
    private string[] _asOpened = [];      // the lines as the box showed them when the text was opened
    private string? _changesOf;           // the text _changes and _starts are of
    private List<(int First, int Count)> _changes = new();
    private int[] _starts = [];           // where its lines begin
    private List<(Rectangle At, bool Missing)> _changesDrawn = new();

    private Rectangle ChangeStrip => new(0, _box.Top, _box.Left, _clip.Height);

    // The text just filled in is what later ones are compared with.
    private void ChangesFromHere() { _asOpened = _seen.Split('\n'); _changesOf = null; }

    // Where the marks stand now, those in sight only.
    internal List<(Rectangle At, bool Missing)> ChangeMarks()
    {
        var marks = new List<(Rectangle At, bool Missing)>();
        if (!Changed || _asOpened is [""] || !_box.IsHandleCreated || _seen.Length != _box.TextLength || _markdown && _linesOf.Length != _seen.Length) return marks;
        if (!ReferenceEquals(_changesOf, _seen))
        {
            var lines = _seen.Split('\n');
            _changes = ChangedLines.Of(_asOpened, lines);
            _starts = new int[lines.Length];
            for (int i = 1; i < lines.Length; i++) _starts[i] = _starts[i - 1] + lines[i - 1].Length + 1;
            _changesOf = _seen;
        }
        bool Hidden(int n) => _markdown && n < _starts.Length && _folds.Hidden(n);
        int Top(int n) => n < _starts.Length ? _box.PlaceOf(_starts[n]).Y : _box.Whole - _box.ScrollAt.Y;
        var strip = ChangeStrip;
        var (from, to) = _box.InSight();
        foreach (var (line, count) in _changes)
        {
            // what is changed under a folded item is marked at the item
            int first = line, end = line + count;
            while (first > 0 && Hidden(first)) first--;
            while (Hidden(end)) end++;
            if (end < _starts.Length && _starts[end] < from) continue;
            if (first < _starts.Length && _starts[first] > to) break;
            int top = Top(first);
            if (end > first)
            {
                var bar = Rectangle.Intersect(new(Px(2), strip.Top + top, Px(3), Top(end) - top), strip);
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

    // The marks go with the text, at once, as the thumb does.
    private void MoveChanges()
    {
        if (ChangeMarks().SequenceEqual(_changesDrawn)) return;
        Invalidate(ChangeStrip);
        if (!_filling && !_styling) Update();
    }

    private void DrawChanges(Graphics g)
    {
        _changesDrawn = ChangeMarks();
        foreach (var (at, missing) in _changesDrawn)
        {
            using var ink = new SolidBrush(missing ? Twin.Theme.P.Danger : Twin.Theme.P.Accent);
            g.FillRectangle(ink, at);
        }
    }
}
