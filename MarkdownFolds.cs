namespace Twin;

// Which list items of a text are folded, and so which lines are not seen: from the first item under a folded one to the last line of its branch. The item's
// own further lines stay. It is a state of the view, never of the file; it goes with its item when the text changes. Pure; TextEditor hides the lines
// (TextEditor.Folds). Tests: tests/MarkdownFoldsTests.cs.
internal sealed class MarkdownFolds
{
    private IReadOnlyList<MdLine> _lines = Array.Empty<MdLine>();
    private SortedSet<int> _folded = new();
    private int[] _by = Array.Empty<int>();      // of each line: the outermost folded item that hides it (-1: it is seen)

    public bool Any => _folded.Count > 0;
    public bool Folded(int line) => _folded.Contains(line);
    public bool Hidden(int line) => HiddenBy(line) >= 0;
    public int HiddenBy(int line) => line >= 0 && line < _by.Length ? _by[line] : -1;

    // The lines under an item: from its first sub-item to the last line of its branch, without the empty ones behind it. Null: it has no sub-items.
    public static (int First, int Last)? Under(IReadOnlyList<MdLine> lines, int item)
    {
        if (!IsItem(lines[item])) return null;
        int first = -1, last = End(lines, item);
        for (int i = item + 1; i <= last && first < 0; i++) if (IsItem(lines[i])) first = i;
        return first < 0 ? null : (first, last);
    }

    // The last line that belongs to an item: its own further lines and all under it.
    public static int End(IReadOnlyList<MdLine> lines, int item)
    {
        int last = item;
        for (int i = item + 1; i < lines.Count; i++)
        {
            var l = lines[i];
            if (IsItem(l) ? l.Depth > lines[item].Depth : l.Block == MdBlock.Continuation || l.In > 0) last = i;
            else if (l.Text.Trim().Length > 0) break;
        }
        return last;
    }

    private static bool IsItem(MdLine l) => l.Block is MdBlock.Bullet or MdBlock.Number;

    public void Toggle(int item)
    {
        if (!_folded.Remove(item) && Under(_lines, item) != null) _folded.Add(item);
        Work();
    }

    // Every item that has some under it, or none.
    public void All(bool folded)
    {
        _folded = new(folded ? Enumerable.Range(0, _lines.Count).Where(i => Under(_lines, i) != null) : []);
        Work();
    }

    // How many levels of list items a text has (0: no list).
    public static int Levels(IReadOnlyList<MdLine> lines) => lines.Where(IsItem).Select(l => l.Depth + 1).DefaultIfEmpty(0).Max();

    // So many levels of items are seen (0 = all): every item that has some under it is folded from the last level seen down.
    public void Level(int level)
    {
        _folded = AtLevel(level);
        Work();
    }

    private SortedSet<int> AtLevel(int level) => new(level <= 0 ? [] : Enumerable.Range(0, _lines.Count).Where(i => _lines[i].Depth >= level - 1 && Under(_lines, i) != null));

    // Which level is what is seen: 0 = all, -1 = none of the levels (items folded one by one).
    public int Shown
    {
        get
        {
            if (!Any) return 0;
            for (int level = 1, most = Levels(_lines); level < most; level++)
                if (By(AtLevel(level)).Select(b => b < 0).SequenceEqual(_by.Select(b => b < 0))) return level;
            return -1;
        }
    }

    // Unfolds whatever hides the line. False: it was seen.
    public bool Show(int line)
    {
        if (!Hidden(line)) return false;
        while (HiddenBy(line) is var by and >= 0) { _folded.Remove(by); Work(); }
        return true;
    }

    // The text has changed: what was folded and is still there stays so. The lines between the same beginning and the same end are taken one by one when
    // there are as many as before (typing, levels, numbers), else those with the same words.
    public void Follow(IReadOnlyList<MdLine> lines)
    {
        if (ReferenceEquals(lines, _lines)) return;
        var old = _lines;
        _lines = lines;
        if (_folded.Count > 0)
        {
            int head = 0, tail = 0, most = Math.Min(old.Count, lines.Count);
            while (head < most && old[head].Text == lines[head].Text) head++;
            while (tail < most - head && old[^(tail + 1)].Text == lines[^(tail + 1)].Text) tail++;
            int by = lines.Count - old.Count, from = head;
            var now = new SortedSet<int>();
            foreach (int i in _folded)
            {
                int to = i;
                if (i >= old.Count - tail) to = i + by;
                else if (i >= head && by != 0)
                {
                    to = from;
                    while (to < lines.Count - tail && lines[to].Text.Trim() != old[i].Text.Trim()) to++;
                    if (to >= lines.Count - tail) continue;
                    from = to + 1;
                }
                if (Under(lines, to) != null) now.Add(to);
            }
            _folded = now;
        }
        Work();
    }

    private void Work() => _by = By(_folded);

    private int[] By(SortedSet<int> folded)
    {
        var by = new int[_lines.Count];
        Array.Fill(by, -1);
        foreach (int i in folded)
            if (by[i] < 0 && Under(_lines, i) is var (first, last)) Array.Fill(by, i, first, last - first + 1);
        return by;
    }
}
