namespace Twin;

// Which list items of a text are folded, and so which lines are not seen: all from under a folded item's first line to the last line of its branch (its further
// lines, sub-items, tables, blocks). An item can be folded when there is such a line, or when its first line links to a picture or video, whose thumbnail a
// fold takes away (TextEditor.Thumbs). An item all of whose words are struck through (~~done~~) is folded by itself when the text comes and when it becomes struck; unfolded
// by hand it stays so, and no longer struck it is unfolded again if nobody has touched its fold. The same goes for a done task (TaskMarks), with whatever is under it. It is a state of the view, never of the file; it goes with its item when the text changes. Pure; TextEditor hides the lines
// (TextEditor.Folds). Tests: tests/MarkdownFoldsTests.cs.
internal sealed class MarkdownFolds
{
    private IReadOnlyList<MdLine> _lines = Array.Empty<MdLine>();
    private SortedSet<int> _folded = new();
    private int[] _by = Array.Empty<int>();      // of each line: the outermost folded item that hides it (-1: it is seen)
    private SortedSet<int> _struck = new();      // the items struck through or done, with others under them or not (what is new here becomes folded)
    private SortedSet<int> _auto = new();        // folded because of that

    public bool Any => _folded.Count > 0;
    public bool Folded(int line) => _folded.Contains(line);
    public bool Hidden(int line) => HiddenBy(line) >= 0;
    public int HiddenBy(int line) => line >= 0 && line < _by.Length ? _by[line] : -1;

    // What a fold of an item hides: from the first line with something on it behind its first one to the last of its branch, without the empty ones behind
    // that. No lines (First behind Last): its first line has a picture and nothing is under it. Null: there is nothing to fold.
    public static (int First, int Last)? Under(IReadOnlyList<MdLine> lines, int item)
    {
        if (!lines[item].IsItem) return null;
        int first = item + 1, last = End(lines, item);
        while (first <= last && lines[first].Text.Trim().Length == 0) first++;
        return first <= last || Pictured(lines[item]) ? (first, last) : null;
    }

    // Is something of its own nested in an item (a sub-item, a table, a block indented under it), more than further lines of words?
    public static bool Nested(IReadOnlyList<MdLine> lines, int item)
    {
        if (!lines[item].IsItem) return false;
        for (int i = item + 1, last = End(lines, item), indent = Indent(lines[item]); i <= last; i++)
            if (lines[i].IsItem || lines[i].In > 0 || Block(lines[i], indent)) return true;
        return false;
    }

    // A link to a picture or video that may be a file (an address of the web has no thumbnail).
    private static bool Pictured(MdLine l) => l.Hrefs.Any(h => !h.Address.Contains("://") && LinkTarget.IsMedia(h.Address));

    // The first item under an item (-1: none).
    public static int Child(IReadOnlyList<MdLine> lines, int item)
    {
        for (int i = item + 1, last = End(lines, item); i <= last; i++) if (lines[i].IsItem) return i;
        return -1;
    }

    // The last line that belongs to an item: its own further lines and all under it.
    public static int End(IReadOnlyList<MdLine> lines, int item)
    {
        int last = item, indent = Indent(lines[item]);
        bool fenced = false;      // inside a block of code that is nested: all of it belongs, however it is indented
        for (int i = item + 1; i < lines.Count; i++)
        {
            var l = lines[i];
            if (fenced) { last = i; fenced = l.Block != MdBlock.Fence; }
            else if (l.IsItem ? l.Depth > lines[item].Depth : l.Block == MdBlock.Continuation || l.In > 0) last = i;
            else if (Block(l, indent)) { last = i; fenced = l.Block == MdBlock.Fence; }
            else if (l.Text.Trim().Length > 0) break;
        }
        return last;
    }

    private static int Indent(MdLine l) => l.Text.Length - l.Text.TrimStart().Length;

    // Code, a quote, a divider or a comment set in under an item (Markdown gives them no level of their own).
    private static bool Block(MdLine l, int item) => l.Block is MdBlock.Fence or MdBlock.Quote or MdBlock.Rule or MdBlock.Comment && Indent(l) >= 2 && Indent(l) > item;


    // Are all the words of an item struck through, on its own lines (not those under it)? Its bullet, number and emoji are no words.
    public static bool Struck(IReadOnlyList<MdLine> lines, int item)
    {
        if (!lines[item].IsItem) return false;
        bool some = false;
        for (int i = item; i < lines.Count && (i == item || lines[i].Block == MdBlock.Continuation); i++)
        {
            var l = lines[i];
            for (int at = i != item ? 0 : MarkdownLayout.WordsAt(l); at < l.Text.Length; at++)
            {
                if (char.IsWhiteSpace(l.Text[at])) continue;
                bool Has(MdLook look) => l.Runs.Any(r => at >= r.Start && at < r.Start + r.Length && (r.Look & look) != 0);
                if (Has(MdLook.Strike)) some = true;
                else if (!Has(MdLook.Mark)) return false;
            }
        }
        return some;
    }

    public void Toggle(int item)
    {
        _auto.Remove(item);
        if (!_folded.Remove(item) && Under(_lines, item) != null) _folded.Add(item);
        Work();
    }

    // Every item that has some under it, or none.
    public void All(bool folded)
    {
        _folded = new(folded ? Enumerable.Range(0, _lines.Count).Where(i => Under(_lines, i) != null) : []);
        _auto.Clear();
        Work();
    }

    // How many levels of list items a text has (0: no list).
    public static int Levels(IReadOnlyList<MdLine> lines) => lines.Where(l => l.IsItem).Select(l => l.Depth + 1).DefaultIfEmpty(0).Max();

    // So many levels of items are seen (0 = all): every item that has some under it is folded from the last level seen down.
    public void Level(int level)
    {
        _folded = AtLevel(level);
        _auto.Clear();
        Work();
    }

    private SortedSet<int> AtLevel(int level) => new(level <= 0 ? [] : Enumerable.Range(0, _lines.Count).Where(i => _lines[i].Depth >= level - 1 && Under(_lines, i) != null));

    // Which level is what is seen: 0 = all, -1 = none of the levels (items folded one by one).
    public int Shown
    {
        get
        {
            if (!Any) return 0;
            // what is seen: the lines, and the folded items in sight (their pictures are not)
            (IEnumerable<bool> Lines, IEnumerable<int> Items) Seen(SortedSet<int> folded)
            {
                var by = By(folded);
                return (by.Select(b => b < 0), folded.Where(i => by[i] < 0));
            }
            var now = Seen(_folded);
            for (int level = 1, most = Levels(_lines); level < most; level++)
            {
                var at = Seen(AtLevel(level));
                if (at.Lines.SequenceEqual(now.Lines) && at.Items.SequenceEqual(now.Items)) return level;
            }
            return -1;
        }
    }

    // Unfolds whatever hides the line. False: it was seen.
    public bool Show(int line)
    {
        if (!Hidden(line)) return false;
        while (HiddenBy(line) is var by and >= 0) { _folded.Remove(by); _auto.Remove(by); Work(); }
        return true;
    }

    // The text has changed: what was folded and is still there stays so (MovedLines). Then what has become struck through is folded, and what was
    // folded for that and is struck no more unfolded. An item is not folded so over the line the cursor is on (-1: no cursor to mind).
    public void Follow(IReadOnlyList<MdLine> lines, int cursor = -1)
    {
        if (ReferenceEquals(lines, _lines)) return;
        var old = _lines;
        _lines = lines;
        if (_folded.Count > 0 || _struck.Count > 0)
        {
            var to = MovedLines.Of(old, lines, cursor);
            SortedSet<int> Moved(SortedSet<int> items) => new(items.Select(i => to[i]).Where(i => i >= 0 && lines[i].IsItem));
            (_folded, _auto, _struck) = (Moved(_folded), Moved(_auto), Moved(_struck));
            _folded.RemoveWhere(i => Under(lines, i) == null);
        }
        var struck = new SortedSet<int>(Enumerable.Range(0, lines.Count).Where(i => Done(i) || Struck(lines, i)));
        bool Done(int i) => TaskMarks.Of(lines[i]) == TaskState.Done;
        foreach (int i in struck.Where(i => !_struck.Contains(i) && !_folded.Contains(i) && (Done(i) ? Under(lines, i) != null : Nested(lines, i))))
            if (!(cursor > i && cursor <= End(lines, i))) { _folded.Add(i); _auto.Add(i); }
        foreach (int i in _auto.Where(i => !struck.Contains(i))) _folded.Remove(i);
        _auto.IntersectWith(_folded);
        _struck = struck;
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
