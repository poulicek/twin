namespace Twin;

// TextEditor: tags (MarkdownTags) stand in colour; a click on one, while reading and while editing, shows only the lines with it (MarkdownFilter),
// another one adds its lines, the same one again takes them away. The host's header has a button with a menu of the text's tags (ShowTagMenu). Esc clears
// the filter before it means anything else. While filtered the folds are not applied, and no change may take an unseen line with it.
internal sealed partial class TextEditor
{
    private List<string> _tagNames = new();      // of the text, and those chosen

    internal bool Filtered => _view.Filtered;
    public IReadOnlyList<string> FilterTags => _view.Tags;
    public string TagTip => FilterTags.Count > 0 ? $"Filtered by {string.Join(", ", FilterTags.Select(t => t[1..]))} (Esc clears)" : "Filter by tags";      // (of the button of the host)
    public IReadOnlyList<string> TagNames => _tagNames;

    // The host is told when its button is to come, go or look another way.
    private void UpdateTags()
    {
        var tags = !_loading ? MarkdownTags.All(Lines(), _view.Tags) : new();
        if (tags.SequenceEqual(_tagNames)) return;
        _tagNames = tags;
        StatusChanged?.Invoke();
    }

    // The text's tags with a check at the chosen ones; a pick adds or takes one.
    public void ShowTagMenu(Point screen)
    {
        using var menu = new NativeMenu();
        FillTagMenu(menu);
        menu.Show(FindForm()?.Handle ?? Handle, screen);
    }

    internal void FillTagMenu(NativeMenu menu)
    {
        foreach (var tag in _tagNames)
        {
            var name = tag;
            menu.Add(name[1..], () => { ToggleTag(name); _box.Focus(); }, isChecked: _view.Chosen(name));
        }
        menu.AddSeparator();
        menu.Add("Clear filter\tEsc", () => { ClearFilter(); _box.Focus(); }, _view.Filtered);
    }

    internal void ToggleTag(string tag)
    {
        if (_loading) return;
        Filter(() => _view.Toggle(tag));
    }

    // False: there was none.
    public bool ClearFilter()
    {
        if (!_view.Filtered) return false;
        Filter(_view.ClearFilter);
        return true;
    }

    // Another filter: the cursor comes out of what is hidden, its line stays where it is seen if it can.
    private void Filter(Action change)
    {
        int keep = MarkdownStyle.LineAt(Lines(), _box.SelectionStart);
        int y = _box.PlaceOf(_lines[keep].Start).Y;
        bool seen = y >= 0 && y < _box.ClientSize.Height;
        bool kept = AtOnce(() =>
        {
            if (_box.SelectionLength > 0) During(Own.Making, () => _box.Select(_box.SelectionStart, 0));
            change();
            if (OutOfHidden(_box.SelectionStart, true) is var to && to != _box.SelectionStart) During(Own.Making, () => _box.Select(_at = to, 0));
            _listStands = null; _linksOf = null;
            Restyle(true);
        }, Anew.Columns | Anew.Rules, seen ? Keep.Line : Keep.Nothing, keep);
        if (!seen || !kept) _box.BringInSight();
        UpdateTags();
        CursorMoved();
        // once more: with a heading filtered out the box has been seen to draw the words after it at its size until they are painted again
        Restyle(true);
        Relook(Anew.Columns | Anew.Strip | Anew.Rules);
        StatusChanged?.Invoke();
    }

    // The tag at a point of the box that a click filters by: only while reading, edited a tag is text like any other. Not in a text the host shows only to be read (OnlyRead).
    internal string? TagAt(Point p)
    {
        if (Edits || _onlyRead || LineOver(p) is not (var n and >= 0)) return null;
        var l = _lines[n];
        return MarkdownTags.Of(l).Where(t => Covers(l, l.Start + t.Start, t.Length, p)).Select(t => t.Name).FirstOrDefault();
    }

    // May the selection (or a stretch) be replaced by `with` without taking an unseen line with it? Says why not.
    private bool Allowed(int start, int length, string with)
    {
        if (!_view.Filtered) return true;
        Lines();
        if (_view.Keeps(_box.Text, start, length, with)) return true;
        Say("That would change hidden lines: clear the filter (Esc) first");
        return false;
    }

    // The selection without the unseen lines at its ends (the box widens a selection over them).
    private (int Start, int Length) SeenSelection()
    {
        var lines = Lines();
        int start = _box.SelectionStart, end = start + _box.SelectionLength;
        for (int n = MarkdownStyle.LineAt(lines, start); start < end && Hidden(n) && n + 1 < lines.Count; n++) start = Math.Min(end, lines[n + 1].Start);
        while (start < end && MarkdownStyle.LineAt(lines, end - 1) is var last && Hidden(last)) end = Math.Max(start, lines[last].Start);
        return (start, end - start);
    }

    // Keys beside lines filtered out: nothing unseen is deleted or joined to what is seen.
    private bool FilterKey(Keys key)
    {
        if (!_view.Filtered || !Writable) return false;
        var code = key & Keys.KeyCode;
        if (code is not (Keys.Back or Keys.Delete or Keys.Enter) || (key & Keys.Alt) != 0 || (key & Keys.Shift) != 0 && code != Keys.Enter) return false;
        int at = _box.SelectionStart;
        if (_box.SelectionLength > 0)
        {
            var (start, length) = SeenSelection();
            var with = code == Keys.Enter ? "\n" : "";
            if (length > 0 && Allowed(start, length, with)) Make(new(start, length, with, start + with.Length, 0));
            return true;
        }
        var lines = Lines();
        int n = MarkdownStyle.LineAt(lines, at);
        var l = lines[n];
        int begin = MarkdownKeys.Place(_box.Text, lines, l.Start);
        if (code == Keys.Back && at <= begin && Hidden(n - 1)) return true;
        if (at != EndOf(n) || !Hidden(n + 1)) return false;
        if (code == Keys.Delete) return true;
        if (code != Keys.Enter) return false;
        Make((key == Keys.Enter ? MarkdownEdit.NewItem(_box.Text, at, under: false) : null) ?? new(at, 0, "\n", at + 1, 0));
        return true;
    }

    // What the box did by itself (text dragged about) and took unseen lines with it is taken back.
    private void GuardHidden(List<MdLine> before, string was, string now)
    {
        if (!_view.Filtered || _making || _undoing || was != _linesOf || !ReferenceEquals(before, _lines) || !IsHandleCreated) return;
        if (!_view.Keeps(was, 0, was.Length, now)) BeginInvoke(() => { UndoRedo(_box.Undo); Say("That would change hidden lines: clear the filter (Esc) first"); });
    }

    private const string Wider = "Lucida Console";      // a wide space and "#", and low: a line with tags is as high in both modes

    // The tags of a painted line. While editing they are text like any other, only in the accent colour. While reading each stands on a chip (TagPills)
    // without its "#": the "#" keeps its place in the paper's colour, which is the chip's padding, and it and a space before it are a little wider, so that
    // chips stand apart. A look only: the text is the same.
    private void PaintTags(MdLine l, bool faint)
    {
        var p = Theme.P;
        foreach (var t in MarkdownTags.Of(l))
        {
            _box.Select(l.Start + t.Start, t.Length);
            _box.Format(null, 0, faint ? p.Dim : Edits ? p.AccentText : p.Text, null, MdLook.None);
            if (Edits) continue;
            bool space = MarkdownTags.FollowsWords(l, t);
            _box.Select(l.Start + t.Start - (space ? 1 : 0), space ? 2 : 1);
            _box.Format(Wider, 14f, p.Back, null, MdLook.None);
        }
    }
}
