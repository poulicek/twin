namespace Twin;

// TextEditor: list items that have something under their first line, or a picture on it, are folded and unfolded by a small arrow before their mark, while reading and while editing. A folded one
// always has it, an unfolded one while the mouse is over its line. What is
// folded says MarkdownFolds; here its lines are hidden (a look like any other, TextEditor.Look), the cursor is kept out of them, and nothing the box would
// delete by itself reaches into them. A click on an item's mark opens its menu (TextEditor.EmojiMenu; while
// reading only of an item with others under it); dragged, the item moves (TextEditor.Drag). The lines under the item the cursor is on are coloured (TextEditor.Look).
internal sealed partial class TextEditor
{
    private MarkdownFolds _folds = new();
    private bool _menuDue;      // the button went down on an item's mark: the menu comes when it goes up

    private int _hover = -1;    // the line the mouse is over

    private bool HasArrow(int n) => !_filter.On && (_folds.Folded(n) || n == _hover && _parents.BinarySearch(n) >= 0);

    private void Hover() => Hover(_box.PointToClient(MousePosition));

    private void Hover(Point p)
    {
        HoverPlus(p);
        if (Hovers(p)) PlaceRules();
    }

    // True: the mouse is over another line than before, and the arrows are to be placed anew.
    private bool Hovers(Point p)
    {
        int n = -1;
        if (_markdown && _box.ClientRectangle.Contains(p) && LineOver(p) is var over and >= 0 && p.Y >= _box.PlaceOf(_lines[over].Start).Y && p.Y < _box.Below(EndOf(over))) n = over;
        if (n == _hover) return false;
        bool shown = _hover >= 0 && _parents.Contains(_hover) || n >= 0 && _parents.Contains(n);
        _hover = n;
        if (shown) _listStands = null;
        return shown;
    }

    // The line at a point (-1: the text is just changing).
    private int LineOver(Point p)
    {
        if (_linesOf.Length != _box.TextLength || _lines.Count == 0) return -1;
        int n = LineAt(_lines, _box.CharAt(p));
        while (Hidden(n) && n + 1 < _lines.Count) n++;      // (for the box the row begins with the hidden lines before it)
        return n;
    }

    // The arrow of an item, in the box: before its mark, on the line that comes to it from the left.
    private Rectangle Arrow(int n)
    {
        var l = _lines[n];
        var item = MarkdownStyle.Item.Match(l.Text);
        bool number = l.Block == MdBlock.Number;
        var at = _box.PlaceOf(l.Start + (number ? item.Groups[2].Index : l.Sign?.End ?? item.Length));
        // (the marks of the cursor's line, seen before an emoji, stand between the two)
        int size = Zoomed(9), middle = at.X - (number ? Zoomed(7) : Zoomed(26));
        return new(Math.Max(0, middle - size / 2), at.Y + Zoomed(9) - size / 2, size, size);
    }

    private bool CanFold(int n) => !_filter.On && MarkdownFolds.Under(_lines, n) != null;

    // The item whose arrow or (while editing) whose mark is at a point of the box.
    private (int Line, bool Arrow)? PartAt(Point p)
    {
        if (!_markdown || LineOver(p) is not (var n and >= 0) || _lines[n].Block is not (MdBlock.Bullet or MdBlock.Number) || Hidden(n)) return null;
        var arrow = Arrow(n);
        arrow.Inflate(Zoomed(3), Zoomed(5));
        if (arrow.Contains(p) && CanFold(n)) return (n, true);
        var (x, y, room) = Marked(_lines[n]);
        int words = _box.PlaceOf(_lines[n].Start + MarkdownLayout.WordsAt(_lines[n])).X;
        return (Writable || MarkdownFolds.Nested(_lines, n)) && p.X >= x - room && p.X < words - Zoomed(2) && Math.Abs(p.Y - y) <= Zoomed(10) ? (n, false) : null;
    }

    // The left button went down: true = it was for an arrow or a mark, the box does not hear of it.
    private bool Pressed(Point p)
    {
        StopGlide();
        if (PressedTag(p) || PressedLink(p) || PressedPlus(p)) return true;
        _pressedDate = Writable && ModifierKeys == Keys.None ? DateAt(p) : null;      // (the box hears of it: the cursor goes there)
        if (PartAt(p) is not var (n, arrow)) return PressedMargin(p);
        _box.Focus();
        if (arrow) { Glide(f => f.Toggle(n), n); return true; }
        _keyed = _wentLeft = false; _clicked = true;
        _box.Select(_lines[n].Start + MarkdownLayout.WordsAt(_lines[n]), 0);
        _pressedAt = p;
        _box.Capture = _menuDue = true;
        return true;
    }

    private void MenuByClick()
    {
        if (!_menuDue) return;
        _menuDue = false;
        if (EmojiMarks.At(Lines(), _box.SelectionStart) == null) return;
        if (!Writable) { ShowReadMenu(); return; }
        _markClicked = _box.SelectionStart;
        UpdateEmojiButton();
        ShowEmojiMenu();
        // (what was picked may have moved the words: the button goes with them)
        if (_markClicked >= 0 && EmojiMarks.At(Lines(), _box.SelectionStart) != null) { _markClicked = _box.SelectionStart; UpdateEmojiButton(); }
    }

    // While reading: only what changes nothing.
    private void ShowReadMenu()
    {
        using var menu = new NativeMenu();
        AddSelectBranch(menu);
        var (x, y, _) = Marked(_lines[LineAt(_lines, _box.SelectionStart)]);
        menu.Show(FindForm()?.Handle ?? Handle, _box.PointToScreen(new Point(x - Zoomed(10), y + Zoomed(12))));
    }

    private void AddSelectBranch(NativeMenu menu, Bitmap? icon = null)
    {
        if (MarkdownFolds.Nested(Lines(), LineAt(Lines(), _box.SelectionStart))) menu.Add("Select with sub-items", SelectBranch, icon: icon);
    }

    private int _active = -1;     // the item the cursor is on, the lines under which are coloured (-1: none)
    private bool _clicked;        // the text was clicked into: from then on the cursor, unseen while reading, is somewhere the user has put it

    private void MarkActive()
    {
        int now = -1;
        if (_markdown && _box.Focused && (Edits || _clicked) && _linesOf.Length == _box.TextLength && _lines.Count > 0)
        {
            int n = LineAt(_lines, _box.SelectionStart);
            for (now = n; now >= 0 && _lines[now].Block is not (MdBlock.Bullet or MdBlock.Number);) now--;
            if (now >= 0 && MarkdownFolds.End(_lines, now) < n) now = -1;
        }
        if (now == _active) return;
        _active = now;
        _listStands = null;
        PlaceRules();
    }

    private (int Levels, int Shown) _outline;

    public int OutlineLevels => _outline.Levels;      // of the lists shown (under 2: none is nested)
    public int ShownLevel => _outline.Shown;          // 0 = all, -1 = none of the levels

    // The host draws the level buttons: it is told when they change.
    private void Outline()
    {
        var levels = _markdown && !_loading ? MarkdownFolds.Levels(Lines()) : 0;
        var now = levels < 2 ? (levels, 0) : (levels, _folds.Shown);
        if (now == _outline) return;
        _outline = now;
        StatusChanged?.Invoke();
    }

    // So many levels of every list are seen (0 = all of them). The cursor's line stays where it is, or with it out of sight the top one.
    public void ShowLevel(int level)
    {
        if (!_markdown || _loading || _lines.Count == 0 || MarkdownFolds.Levels(Lines()) < 2) return;
        int at = _box.SelectionStart, y = _box.PlaceOf(at).Y;
        if (y < 0 || y >= _box.ClientSize.Height) at = _box.InSight().From;
        int keep = LineAt(_lines, at);
        FollowHidden(_lines);
        Glide(f => f.Level(level >= MarkdownFolds.Levels(_lines) ? 0 : level), keep);
    }

    private bool LevelKey(Keys key)
    {
        if (!_markdown || OutlineBar.LevelOf(key) is not { } level) return false;
        ShowLevel(level);
        return true;
    }

    // Folds or unfolds; the item `keep` stays where it is seen.
    private void Fold(Action<MarkdownFolds> change, int keep)
    {
        if (_filter.On) return;
        FollowHidden(Lines());
        int y = _box.PlaceOf(_lines[keep].Start).Y;
        _box.Hold(true);
        try
        {
            change(_folds);
            if (_folds.HiddenBy(LineAt(_lines, _box.SelectionStart)) is var by and >= 0 || _box.SelectionLength > 0 && (by = _folds.HiddenBy(LineAt(_lines, _box.SelectionStart + _box.SelectionLength))) >= 0)
                During(Own.Making, () => _box.Select(_at = EndOf(by), 0));
            Restyle();
        }
        finally { _box.Hold(false); }
        if (_folds.Hidden(keep)) keep = _folds.HiddenBy(keep);
        else if (_box.PlaceOf(_lines[keep].Start).Y - y is var moved && moved != 0) _box.GoTo(_box.ScrollAt.Y + moved);
        Relook(Anew.Columns | Anew.Rules);      // (tables that came back)
        CursorMoved();
        Invalidate(Strip);
    }

    private int EndOf(int line) => _lines[line].Start + _lines[line].Text.Length;

    // Where a cursor goes that came to a folded line: on with a key that went forward, else to the end of the folded item.
    private int OutOfFolds(int at, bool forward)
    {
        var lines = Lines();
        FollowHidden(lines);
        int n = LineAt(lines, at), by = _folds.HiddenBy(n);
        if (_filter.On)
        {
            if (!_filter.Hidden(n)) return at;
            int k = n;
            while (forward && k < lines.Count && _filter.Hidden(k)) k++;
            if (!forward || k == lines.Count) for (k = n; k >= 0 && _filter.Hidden(k);) k--;
            else return MarkdownKeys.Place(_box.Text, lines, lines[k].Start);
            if (k >= 0) return EndOf(k);
            for (k = n; k < lines.Count && _filter.Hidden(k);) k++;
            return k < lines.Count ? MarkdownKeys.Place(_box.Text, lines, lines[k].Start) : at;
        }
        if (by < 0) return at;
        while (forward && n < lines.Count && _folds.Hidden(n)) n++;
        return forward && n < lines.Count ? MarkdownKeys.Place(_box.Text, lines, lines[n].Start) : EndOf(by);
    }

    // What a change, an undo or the search went to is seen.
    private bool Unfold(int at)
    {
        if (!_markdown || !AnyHidden) return false;
        FollowHidden(Lines());
        return _filter.On ? _filter.Show(LineAt(_lines, at)) : _folds.Show(LineAt(_lines, at));
    }

    // Keys beside folded lines: Enter behind a folded item makes the next one of its level, and what would delete into the folded lines unfolds them first.
    private bool FoldKey(Keys key)
    {
        if (!_markdown || !Writable || _filter.On || !_folds.Any) return false;
        int at = _box.SelectionStart, length = _box.SelectionLength;
        var code = key & Keys.KeyCode;
        if (length > 0)
        {
            // (the box would take the hidden lines beside the selection with it)
            if (code is not (Keys.Back or Keys.Delete) || (key & Keys.Shift) != 0 || (key & Keys.Alt) != 0) return false;
            if (!ClearCells()) Make(new(at, length, "", at, 0));
            return true;
        }
        FollowHidden(Lines());
        int n = LineAt(_lines, at);
        var l = _lines[n];
        if (at == EndOf(n) && _folds.Hidden(n + 1))
        {
            if (key == Keys.Enter && MarkdownEdit.NewItem(_box.Text, at, under: false) is { } c) { Make(c); return true; }
            if (code == Keys.Delete && (key & Keys.Shift) == 0) { Glide(f => f.Show(n + 1), n); return true; }
        }
        int begin = (key & Keys.Control) != 0 ? MarkdownKeys.Place(_box.Text, _lines, l.Start) : l.Start;
        if (code == Keys.Back && (key & Keys.Alt) == 0 && at <= begin && _folds.Hidden(n - 1)) { Glide(f => f.Show(n - 1), n); return true; }
        return false;
    }

    // Typing over a selection with something folded: it goes first, but for its last line end (as the box does it), so that the next line stays one of its own.
    private void TypeOver()
    {
        int at = _box.SelectionStart, length = _box.SelectionLength;
        if (_filter.On && Writable && length > 0) (at, length) = SeenSelection();
        if (!_markdown || !Writable || !AnyHidden || length == 0) return;
        if (length > 1 && _box.Text[at + length - 1] == '\n') length--;
        Make(new(at, length, "", at, 0));
    }

    private void AddFolding(NativeMenu m)
    {
        if (!_markdown || _loading || _filter.On) return;
        FollowHidden(Lines());
        int n = LineAt(_lines, _box.SelectionStart);
        bool some = false;
        for (int i = 0; i < _lines.Count && !some; i++) some = CanFold(i);
        if (!some) return;
        m.AddSeparator();
        if (CanFold(n)) m.Add(_folds.Folded(n) ? "Expand item" : "Collapse item", () => Glide(f => f.Toggle(n), n));
        m.Add("Collapse all items", () => Glide(f => f.All(true), n));
        m.Add("Expand all items", () => Glide(f => f.All(false), n), _folds.Any);
        m.AddSeparator();
    }

    internal void NewItem(bool under)
    {
        if (Writable && MarkdownEdit.NewItem(_box.Text, _box.SelectionStart, under) is { } c) Make(c);
    }

    // The item of the cursor's line with all that is under it, whole lines: deleted, nothing of them is left; copied, they are a list.
    internal void SelectBranch()
    {
        var lines = Lines();
        int n = LineAt(lines, _box.SelectionStart), last = MarkdownFolds.End(lines, n);
        // (seen to its end: a selection that ends in hidden lines the box would widen over the bullet of the next item)
        FollowHidden(lines);
        if (!_filter.On && _folds.Hidden(last)) Fold(f => f.Show(last), n);
        _box.Select(lines[n].Start, Math.Min(EndOf(last) + 1, _box.TextLength) - lines[n].Start);
        _box.Focus();
        UpdateBar();
    }

    // The arrow: pointing down (open) or right (folded), on the paper's colour.
    internal static Bitmap ArrowPicture(Size size, bool folded, Color ink, Color paper)
    {
        var picture = new Bitmap(size.Width, size.Height);
        using var g = Graphics.FromImage(picture);
        g.Clear(paper);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        float s = size.Width, far = s * 0.36f, near = s * 0.18f, mid = s / 2;
        using var pen = new Pen(ink, Math.Max(1.2f, s * 0.15f)) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
        g.DrawLines(pen, folded ? [new PointF(mid - near, mid - far), new(mid + near, mid), new(mid - near, mid + far)] : [new PointF(mid - far, mid - near), new(mid, mid + near), new(mid + far, mid - near)]);
        return picture;
    }
}
