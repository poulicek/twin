namespace Twin;

// Which lines of a text are seen: those with a chosen tag (MarkdownFilter), or without a filter all but what is folded away (MarkdownFolds; a filter does not
// apply the folds, it keeps them). It is told of the text in one place (TextEditor.Lines), so what it says always belongs to the lines the caller has. Pure.
// Tests: tests/MarkdownSeenTests.cs.
internal sealed class MarkdownSeen
{
    private IReadOnlyList<MdLine> _lines = Array.Empty<MdLine>();
    private readonly MarkdownFolds _folds = new();
    private readonly MarkdownFilter _filter = new();

    // Folds and filter go with the text. `cursor`: the line the cursor is on (-1: none), asked for only when the text is another one.
    public void Follow(IReadOnlyList<MdLine> lines, Func<int> cursor)
    {
        if (ReferenceEquals(lines, _lines)) return;
        _lines = lines;
        int at = lines.Count > 0 ? cursor() : -1;
        _folds.Follow(lines, at);
        _filter.Follow(lines, at);
    }

    public bool Hidden(int line) => _filter.On ? _filter.Hidden(line) : _folds.Hidden(line);
    public bool AnyHidden => _filter.On || _folds.Any;

    // Where a line is to be shown: itself, or in place of an unseen one the folded item it is under; filtered, the line seen before it (-1: none).
    public int At(int line)
    {
        if (!_filter.On) return _folds.HiddenBy(line) is var by and >= 0 ? by : line;
        while (line >= 0 && _filter.Hidden(line)) line--;
        return line;
    }

    // The first seen line from this one on, or how many lines there are.
    public int Next(int line)
    {
        while (line < _lines.Count && Hidden(line)) line++;
        return line;
    }

    // Where a cursor goes that came to an unseen line: on to the beginning of the next seen one with a key that went forward, else to the end of the line it
    // is shown at. Null: it can stay.
    public (int Line, bool Begin)? Out(int line, bool forward)
    {
        if (!Hidden(line)) return null;
        int next = Next(line), back = At(line);
        if (next < _lines.Count && (forward || back < 0)) return (next, true);
        return back >= 0 ? (back, false) : null;
    }

    // The line becomes seen (a change, an undo or the search went there). False: it was.
    public bool Show(int line) => _filter.On ? _filter.Show(line) : _folds.Show(line);

    // May this change be made: does it leave the lines filtered out as they are? (Folded ones go with their item.)
    public bool Keeps(string text, int start, int length, string with) => !_filter.On || MarkdownFilter.Keeps(text, _filter.Hidden, start, length, with);

    // --- folds; filtered there are none to be seen or changed
    public bool Folded(int line) => !_filter.On && _folds.Folded(line);
    public bool AnyFolded => !_filter.On && _folds.Any;
    public bool CanFold(int line) => !_filter.On && MarkdownFolds.Under(_lines, line) != null;
    public int Level => _folds.Shown;
    public void Fold(Action<MarkdownFolds> change) { if (!_filter.On) change(_folds); }

    // --- filter
    public bool Filtered => _filter.On;
    public IReadOnlyList<string> Tags => _filter.Tags;
    public bool Chosen(string tag) => _filter.Chosen(tag);
    public void Toggle(string tag) => _filter.Toggle(_lines, tag);
    public void ClearFilter() => _filter.Clear();

    // The same file has been read again: what was folded stays, and the chosen tags it still has.
    public void Reopened(IReadOnlyList<MdLine> lines)
    {
        var tags = _filter.Tags.Where(MarkdownTags.All(lines).Contains).ToList();
        _filter.Clear();
        Follow(lines, () => -1);
        if (tags.Count > 0) _filter.Choose(lines, tags);
    }
}
