namespace Twin;

// TextEditor: a bar left of every line that is not as it was when the text was opened (ChangedLines), a short stroke where lines are missing, and for the
// whole text a small rectangle behind the thumb of the scroll bar where each change begins. They stay, saved
// or not, while editing, as long as "Discard changes" can take the changes back (ending the editing accepts them). They are drawn beside the box, not in it: the
// text knows nothing of them. A text that began empty has none: all of it is new.
internal sealed partial class TextEditor
{
    private string[] _asOpened = [];      // the lines as the box showed them when the text was opened
    private string? _changesOf;           // the text _changes and _starts are of
    private List<LineChange> _changes = new();
    private int[] _starts = [];           // where its lines begin
    private List<(Rectangle At, bool Missing)> _changesShown = new(), _overviewShown = new();
    private (string? Text, int Whole, int Track, int Width) _overviewOf;
    private ScrollMarks<(int At, bool Missing)> _overview = new();      // the places: where in the whole text a change begins
    private (Rectangle At, bool Missing)? _hotChange;      // the mark the mouse is over, at the left or in the scroll bar

    private Rectangle ChangeStrip => new(0, _box.Top, _box.Left, _clip.Height);

    // The text just filled in is what later ones are compared with.
    private void ChangesFromHere() { _asOpened = _seen.Split('\n'); _changesOf = null; }

    // Where the marks stand now, those in sight only.
    internal List<(Rectangle At, bool Missing)> ChangeMarks() => ChangesInSight().Select(c => MarkOf(c.First, c.End)).OfType<(Rectangle At, bool Missing)>().ToList();

    // The bar beside these lines, or the stroke where lines are missing (null: it is out of sight).
    private (Rectangle At, bool Missing)? MarkOf(int first, int end)
    {
        var strip = ChangeStrip;
        int top = TopOf(first);
        if (end > first)
        {
            var bar = Rectangle.Intersect(new(0, strip.Top + top + Px(2), Px(2), TopOf(end) - top - Px(4)), strip);
            return bar.Height > 0 ? (bar, false) : null;
        }
        int y = Math.Clamp(top - Px(1), 0, Math.Max(0, strip.Height - Px(2)));
        return Math.Abs(y - top) <= Px(2) ? (new(0, strip.Top + y, Px(4), Px(2)), true) : null;
    }

    // With the lines each is marked at.
    private IEnumerable<(LineChange Change, int First, int End)> ChangesInSight()
    {
        if (!HasChanges()) yield break;
        var (from, to) = _box.InSight();
        foreach (var change in _changes)
        {
            var (first, end) = Seen(change);
            if (end < _starts.Length && _starts[end] < from) continue;
            if (first < _starts.Length && _starts[first] > to) break;
            yield return (change, first, end);
        }
    }

    // The changes whose bar or stroke is at a point (more than one: under a folded item). None while the text cannot be changed.
    private List<(LineChange Change, int First, int End)> ChangesBeside(Point p)
    {
        var strip = ChangeStrip;
        if (!strip.Contains(p) || _doc == null || _storing || _converting || _moving) return [];
        int y = p.Y - strip.Top;
        var all = ChangesInSight().ToList();
        var there = all.Where(c => c.End > c.First && TopOf(c.First) <= y && y < TopOf(c.End)).ToList();
        return there.Count > 0 ? there : all.Where(c => c.End == c.First && Math.Abs(TopOf(c.First) - y) <= Px(4)).Take(1).ToList();
    }

    // What a click on the bar or stroke at a point offers: the line there or all of the change taken back, one step that Ctrl+Z takes back. Empty: nothing is marked there.
    internal List<(string Label, Action Do)> ChangeOffers(Point p)
    {
        var there = ChangesBeside(p);
        if (there.Count == 0) return [];
        int y = p.Y - ChangeStrip.Top, line = there[0].First;
        while (line + 1 < there[0].End && TopOf(line + 1) <= y) line++;
        return ChangedLines.Offers(there.ConvertAll(c => c.Change), line).ConvertAll(o => (o.Label, (Action)(() => TakeBack(o.Changes))));
    }

    private void ShowChangeMenu(Point p)
    {
        var offers = ChangeOffers(p);
        if (offers.Count == 0) return;
        _box.Focus();
        using var m = new NativeMenu();
        foreach (var (label, take) in offers) m.Add(label, take);
        m.AddSeparator();
        m.Add("Discard all changes\tCtrl+Shift+Z", Discard);
        m.Show(FindForm()?.Handle ?? Handle, PointToScreen(p));
    }

    private void TakeBack(LineChange[] changes)
    {
        if (_doc == null || !HasChanges()) return;
        var now = _seen;
        var text = ChangedLines.Undo(_asOpened, now.Split('\n'), changes);
        Make(MarkdownEdit.Change(now, text, MarkdownEdit.CursorAfter(now, text, _box.SelectionStart), 0));
    }

    // A small rectangle for each change of the whole text, in the column of the thumb: where in the text it begins. None while all of it is seen.
    internal List<(Rectangle At, bool Missing)> ChangeOverview()
    {
        if (!HasChanges()) return [];
        int whole = _box.Whole, track = Strip.Height - Px(8);
        if (track <= 0 || Thumb().IsEmpty) return [];
        var now = (_seen, whole, track, Width);
        if (ReferenceEquals(_overviewOf.Text, _seen) && _overviewOf == now) return _overview.Marks;      // (scrolling moves none of them)
        var marked = new ScrollMarks<(int At, bool Missing)>();
        int scrolled = _box.ScrollAt.Y, high = Px(6);
        var seen = _changes.ConvertAll(Seen);
        foreach (int i in ScrollMarks<int>.Apart(seen.Count, i => seen[i].First < _starts.Length ? _starts[seen[i].First] : _seen.Length, _seen.Length, track))
        {
            var (first, end) = seen[i];
            int y = TopOf(first) + scrolled;
            marked.Add(new(Width - Px(2) - Px(4), Strip.Top + Px(4) + ScrollThumb.Mark(y, whole, track, high), Px(4), high), end <= first, (y, end <= first));
        }
        (_overviewOf, _overview) = (now, marked);
        return marked.Marks;
    }

    // The change whose mark in the scroll bar is at a point (null: none is; the thumb is over the marks).
    private (int Middle, int At, bool Missing)? ChangeAt(Point p)
    {
        var thumb = Thumb();
        if (!Strip.Contains(p) || p.Y >= thumb.Top && p.Y < thumb.Bottom || ChangeOverview().Count == 0) return null;
        return _overview.At(p.Y, Px(2), out var change, out int middle) ? (middle, change.At, change.Missing) : null;
    }

    // The mouse is there (null: gone): the mark that can be clicked is highlighted and has the hand.
    private void HoverChange(Point? p)
    {
        (Rectangle At, bool Missing)? hot = null;
        if (p is { } at && _grab < 0)
        {
            if (ChangeAt(at) is { } c) hot = (OverviewMark(c.Middle), c.Missing);
            else if (ChangesBeside(at) is [var beside, ..]) hot = MarkOf(beside.First, beside.End);
        }
        Cursor = hot != null ? Cursors.Hand : null;
        if (hot == _hotChange) return;
        _hotChange = hot;
        Invalidate(ChangeStrip); Invalidate(Strip);
    }

    private Rectangle OverviewMark(int middle) => new(Width - Px(2) - Px(4), middle - Px(6) / 2, Px(4), Px(6));

    // The mark the mouse is over, wherever it is: only its colour is another. (Null too when the text has moved from under the mouse.)
    internal (Rectangle At, Color Color)? HotMark
    {
        get
        {
            if (_hotChange is not var (at, missing)) return null;
            if (at.Left == 0 ? !ChangeMarks().Contains((at, missing)) : !ChangeOverview().Any(m => m.At.Contains(at))) return null;
            return (at, HotColor(missing));
        }
    }

    internal static Color HotColor(bool missing) => Twin.Theme.Blend(ColorOf(missing), Twin.Theme.P.Text, 0.35);
    private static Color ColorOf(bool missing) => missing ? Twin.Theme.P.Danger : Twin.Theme.P.Accent;

    // The change comes to the upper third of the view, with something around it.
    private void GoToChange(int at) => _box.GoTo(at - _box.ClientSize.Height / 3);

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
    private (int First, int End) Seen(LineChange change)
    {
        int first = change.First < _starts.Length && _markdown ? Math.Max(0, _view.At(change.First)) : change.First, end = change.First + change.Count;
        while (_markdown && end < _starts.Length && Hidden(end)) end++;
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
            using var ink = new SolidBrush(ColorOf(missing));
            g.FillRectangle(ink, at);
        }
    }
}
