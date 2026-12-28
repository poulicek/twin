namespace Twin;

// TextEditor: misspelt words get the box's own red wavy line, and a right click on one offers better ones. Checked is what is in sight and a little
// around it, while the text is edited (one only read has no lines), but not the word being typed. Which words: SpellWords, what is right:
// SpellCheck. The lines are a look only, kept out of the text and of the undo history.
internal sealed partial class TextEditor
{
    internal static SpellCheck Spelling = new(WindowsSpelling.Languages);

    public static event Action? SpellingSwitched;      // by the user, in the menu
    private static event Action? SpellingChanged;
    private static bool _checkSpelling = true;
    public static bool CheckSpelling { get => _checkSpelling; set { if (_checkSpelling == value) return; _checkSpelling = value; SpellingChanged?.Invoke(); } }

    private const int Around = 3000;      // characters checked before and after what is in sight
    private readonly System.Windows.Forms.Timer _look = new() { Interval = 60 };
    private SpellMarks _marks = new("");
    private bool _worked, _asking;        // it is edited, with the keys here; the languages are being asked
    private int _typedAt = -1;            // where the last typing ended, while the cursor is there
    private int _from, _to;               // what was checked last

    internal IReadOnlyList<(int Start, int End)> Misspelt => _marks.Marked;

    // After scrolling: only when something not checked yet came in sight.
    private void SpellSeen()
    {
        if (!_worked || !CheckSpelling || _filling || _styling || _look.Enabled) return;
        var (from, to) = _box.InSight();
        if (from < _from || Math.Min(to, _box.TextLength) > _to) _look.Start();
    }

    private void Spell()
    {
        _look.Stop();
        if (_filling || _styling || _making || !_box.IsHandleCreated || IsDisposed) return;
        bool wanted = _worked && CheckSpelling && _doc != null;
        // putting lines in selects words: that would break what the user is selecting. Taking them all away does not wait for that: only for a drag
        // in the text (a button held elsewhere, as the host's one that ends the editing, is none)
        if (Box.Held && (wanted || _box.Capture)) { if (wanted || _marks.Marked.Count > 0) _look.Start(); return; }      // (once the button is up)
        if (wanted && _box.SelectionLength > 0) return;
        var text = _box.Text;
        _marks.Follow(text);
        if (!wanted) { Underline(0, text.Length, new()); return; }

        var (from, to) = _box.InSight();
        (_from, _to) = (Math.Max(0, from - Around), Math.Min(text.Length, to + Around));
        var words = SpellWords.In(text, _from, _to, _markdown ? Lines() : null).Where(w => _typedAt < w.Start || _typedAt > w.End).ToList();
        Underline(_from, _to, words.Where(w => Spelling.Known(w) == false).Select(w => (w.Start, w.End)).ToList());
        var unknown = words.Where(w => Spelling.Known(w) == null).ToList();
        if (unknown.Count > 0 && !_asking) Ask(unknown);
    }

    private async void Ask(List<SpellWord> words)
    {
        _asking = true;
        var with = Spelling;
        try { await Task.Run(() => with.Ask(words)); }
        finally { _asking = false; }
        SpellAgain();
    }

    // On the box's own thread, whoever calls.
    private void SpellAgain()
    {
        try { if (IsHandleCreated && !IsDisposed) BeginInvoke(Spell); }
        catch (InvalidOperationException) { }      // (closed at this very moment)
    }

    private void Underline(int from, int to, List<(int Start, int End)> wrong)
    {
        var (clean, line) = _marks.Set(from, to, wrong);
        if (clean.Count == 0 && line.Count == 0) return;
        Painting(() => _box.Quietly(() =>
        {
            foreach (var (a, b) in clean)
            {
                _box.Select(a, b - a); _box.Underline(0);
                if (!_markdown) continue;
                foreach (var l in Lines().Where(l => l.Start < b && l.Start + l.Text.Length > a))      // (a link and a date have a line of their own)
                {
                    UnderlineDates(l, a, b);
                    foreach (var r in l.Runs.Where(r => (r.Look & MdLook.Link) != 0))
                    {
                        int s = Math.Max(a, l.Start + r.Start), e = Math.Min(b, l.Start + r.Start + r.Length);
                        if (e > s) { _box.Select(s, e - s); _box.Underline(1); }
                    }
                }
            }
            Wave(line);
        }));
    }

    private void Wave(IEnumerable<(int Start, int End)> words)
    {
        foreach (var (a, b) in words) { _box.Select(a, b - a); _box.Underline(8, 6); }
    }

    // The cursor moved: a word typed is finished when it is left.
    private void SpellMoved()
    {
        if (_box.TextLength != _seen.Length) return;      // (typing: Typed comes)
        if (_box.SelectionStart != _typedAt) _typedAt = -1;
        Spell();
    }

    private void SwitchSpelling() { CheckSpelling = !CheckSpelling; SpellingSwitched?.Invoke(); }

    // The whole menu on a misspelt word: better ones and what to do with it. False: not on one.
    private bool AddSpelling(NativeMenu m, Point? click)
    {
        if (!CheckSpelling || !Writable || _box.SelectionLength > 0) return false;
        var text = _box.Text; int at = _box.SelectionStart;
        var words = SpellWords.In(text, at - 300, at + 300, _markdown ? Lines() : null);
        var word = words.Find(w => w.Start <= at && at <= w.End);
        if (word.Text == null || Spelling.Known(word) == true || click is { } p && !On(word, p)) return false;
        words = SpellWords.Near(words, word);
        var with = Spelling;
        var task = Task.Run(() => { with.Ask(new[] { word }); return with.Known(word) == false ? with.Suggest(word, words) : null; });
        if (!task.Wait(1000) || task.Result is not { } better) return false;      // (the menu does not wait for a slow dictionary)
        foreach (var b in better) m.Add(b, () => Correct(word, b));
        if (better.Count == 0) m.Add("No suggestions", () => { }, enabled: false);
        m.AddSeparator();
        m.Add("Ignore", () => Accept(() => with.Ignore(word, words)));
        m.Add("Add to dictionary", () => Accept(() => with.Add(word, words)));
        m.AddSeparator();
        m.Add("Check spelling", SwitchSpelling, isChecked: true);
        return true;
    }

    // The box takes a click beside or below a line for its nearest character: that is not on the word.
    internal bool On(SpellWord word, Point click)
    {
        Point from = _box.GetPositionFromCharIndex(word.Start), to = _box.GetPositionFromCharIndex(word.End);
        if (from.Y != to.Y) return true;      // (broken over two lines)
        return click.X >= from.X - Px(3) && click.X <= to.X + Px(3) && click.Y <= _box.Below(word.Start);
    }

    internal void Correct(SpellWord word, string by)
    {
        var text = _box.Text;
        if (!Writable || word.End > text.Length || text.Substring(word.Start, word.Length) != word.Text) return;      // (the text changed under the menu)
        if (_markdown) { Make(new(word.Start, word.Length, by, word.Start + by.Length, 0)); LineUp(); }
        else { _box.Select(word.Start, word.Length); Insert(by); }
        _typedAt = -1;
        Spell();
    }

    // The word counts as right from now on, wherever it is.
    internal async void Accept(Action how)
    {
        await Task.Run(how);
        SpellAgain();
    }

    private sealed partial class Box
    {
        // The line under the selection: 0 none, 1 a plain one, 8 a wavy one; the colour of the box's palette (0 = the text's, 6 = red).
        public void Underline(byte kind, byte color = 0)
        {
            var f = new CharFormat { Size = System.Runtime.InteropServices.Marshal.SizeOf<CharFormat>(), Face = "", Mask = 0x800004 /* CFM_UNDERLINETYPE | CFM_UNDERLINE */, Effects = kind == 0 ? 0u : 4u, Underline = kind, UnderlineColor = color };
            SendMessageFormat(Handle, 0x444 /* EM_SETCHARFORMAT */, 1, ref f);
        }
    }
}
