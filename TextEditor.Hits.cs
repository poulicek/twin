using System.Runtime.InteropServices;

namespace Twin;

// TextEditor: while the find bar is open every hit in sight (and a little around it) stands on a colour; the one gone to is selected as well. A look only,
// kept out of the text and of the undo history, and taken away when the bar closes. In the scroll bar each hit of the whole text has a mark of that colour, beside
// those of the changes; a click on it goes there.
internal sealed partial class TextEditor
{
    private const int Beside = 1500;      // characters coloured before and after what is in sight
    private (string Text, List<int>? Hits) _litOf = ("", null);      // the text and the hits the colours were put on for (no hits: the bar is closed)
    private int _litFrom, _litTo;         // the stretch that was coloured
    private bool _lit, _relight, _lightAsked;      // something of this text was coloured; its look was put on anew since; colouring is on its way

    // A highlighter's colour of its own, not one the text uses otherwise: dark enough under light letters, bright under dark ones.
    internal static Color HitColor => Theme.Dark ? Color.FromArgb(138, 82, 0) : Color.FromArgb(255, 213, 46);
    private static Color HitMarkColor => Theme.Dark ? Color.FromArgb(255, 170, 0) : Color.FromArgb(230, 150, 0);      // (small: stronger)

    private List<Rectangle> _hitMarks = new();
    private ScrollMarks<int> _hitMarked = new();      // the places are numbers of hits
    private (object? Hits, string? Text, int Whole, int Track, int Width) _hitMarksOf;

    // In the column left of the changes' marks. None while all of the text is seen.
    internal List<Rectangle> HitMarks()
    {
        if (!_finds || !_box.IsHandleCreated || _seen.Length != _box.TextLength) return [];
        var hits = Hits(_seen);
        int whole = _box.Whole, track = Strip.Height - Px(8);
        if (hits.Count == 0 || track <= 0 || Thumb().IsEmpty) return [];
        var now = ((object?)hits, (string?)_seen, whole, track, Width);
        if (_hitMarksOf == now) return _hitMarks;      // (scrolling moves none of them)
        var marked = new ScrollMarks<int>();
        int scrolled = _box.ScrollAt.Y, high = Px(4);
        var lines = _markdown && AnyHidden ? Lines() : null;
        foreach (int i in ScrollMarks<int>.Apart(hits.Count, i => hits[i], _seen.Length, track))
        {
            int shown = lines == null ? hits[i] : Shows(hits[i], lines);
            marked.Add(new Rectangle(Width - Px(11), Strip.Top + Px(4) + ScrollThumb.Mark(_box.PlaceOf(shown).Y + scrolled, whole, track, high), Px(4), high), false, i);
        }
        (_hitMarksOf, _hitMarked) = (now, marked);
        return _hitMarks = marked.Marks.ConvertAll(m => m.At);
    }

    // Where a place is seen: what is under a folded item is marked at the item.
    private int Shows(int at, List<MdLine> lines)
    {
        int n = LineAt(lines, at);
        return Hidden(n) ? lines[SeenLine(n)].Start : at;
    }

    // The line, or the folded item it is under.
    private int SeenLine(int n)
    {
        while (n > 0 && _markdown && Hidden(n)) n--;
        return n;
    }

    // The hit whose mark is at a point (-1: none is; the thumb is over the marks).
    private int HitMarkAt(Point p)
    {
        var thumb = Thumb();
        if (!Strip.Contains(p) || p.X >= Width - Px(6) || p.Y >= thumb.Top && p.Y < thumb.Bottom) return -1;
        return HitMarks().Count > 0 && _hitMarked.At(p.Y, Px(2), out int hit, out _) ? hit : -1;
    }

    private void DrawHits(Graphics g)
    {
        using var ink = new SolidBrush(HitMarkColor);
        foreach (var at in HitMarks()) g.FillRectangle(ink, at);
    }

    private void Light()
    {
        if (!_finds && !_lit || _filling || _making || _styling || Box.Held && _box.Capture || !_box.IsHandleCreated) return;      // (not under a selection being dragged; a host's button held is none)
        if (_box.TextLength != _seen.Length) return;      // (typing: Typed comes)
        var now = (Text: _seen, Hits: _finds ? Hits(_seen) : null);
        var (seen, end) = _box.InSight();
        if (now == _litOf && !_relight && (!_finds || seen >= _litFrom && end <= _litTo)) return;

        // to be cleaned: what was coloured, and what changed since (new text takes the look of its surroundings, undo brings old looks back)
        int length = now.Text.Length, from = _litFrom, to = _litTo;
        if (now.Text != _litOf.Text)
        {
            var c = MarkdownEdit.Change(_litOf.Text, now.Text, 0, 0);
            from = Math.Min(from, c.Start);
            to = Math.Max(c.Start + c.Text.Length, to + Math.Max(0, length - _litOf.Text.Length));
        }
        (from, to) = (Math.Min(from, length), Math.Min(to, length));
        _litOf = now; _relight = false;
        (_litFrom, _litTo) = (Math.Max(0, seen - Beside), Math.Min(length, end + Beside));
        var lines = _markdown ? Lines() : null;
        var hits = new List<(int From, int To, Color? Color)>();
        var color = HitColor;
        for (int i = 0; i < (now.Hits?.Count ?? 0); i++)
        {
            int at = now.Hits![i];
            if (at >= _litFrom && at < _litTo && (lines == null || !PaintedOut(lines, at, _lengths[i]))) hits.Add((at, at + _lengths[i], color));
        }
        if (hits.Count == 0 && !_lit) return;
        _lit = true;
        Painting(() => _box.Back(Clean(from, to).Concat(hits).ToList()));
    }

    // What came in sight by scrolling, once the box is done painting.
    private void LightSeen()
    {
        if (!_finds || _lightAsked || !IsHandleCreated) return;
        var (from, to) = _box.InSight();
        if (from >= _litFrom && to <= _litTo) return;
        _lightAsked = true;
        BeginInvoke(() => { _lightAsked = false; Light(); });
    }

    // In a table hidden marks keep their room and are painted in the colour of the paper: on another colour they would be seen.
    private bool PaintedOut(List<MdLine> lines, int at, int length)
    {
        int n = LineAt(lines, at); var l = lines[n];
        return l.InTable && n != _revealed && l.Runs.Any(r => (r.Look & MdLook.Mark) != 0 && l.Start + r.Start < at + length && at < l.Start + r.Start + r.Length);
    }

    // The stretch gets back the background it has without hits: the paper's, and that of code.
    private IEnumerable<(int From, int To, Color? Color)> Clean(int from, int to)
    {
        if (to > from) yield return (from, to, null);
        if (!_markdown) yield break;
        var code = new List<(int From, int To)>();
        foreach (var l in Lines().Where(l => l.Start < to && l.Start + l.Text.Length + 1 > from))
        {
            if (l.Block == MdBlock.Code) code.Add((l.Start, l.Start + l.Text.Length + 1));
            else foreach (var r in l.Runs.Where(r => r.Look == MdLook.Code)) code.Add((l.Start + r.Start, l.Start + r.Start + r.Length));
        }
        foreach (var (a, b) in code)
            if (Math.Max(a, from) < Math.Min(b, to)) yield return (Math.Max(a, from), Math.Min(b, to), CodeBack);
        foreach (var l in Lines().Where(l => l.Start < to && l.Start + l.Text.Length + 1 > from))
            foreach (var t in MarkdownTags.Of(l))
                if (Math.Max(l.Start + t.Start, from) < Math.Min(l.Start + t.Start + t.Length, to)) yield return (Math.Max(l.Start + t.Start, from), Math.Min(l.Start + t.Start + t.Length, to), TagBack);
    }

    private static Color CodeBack => Theme.Blend(Theme.P.Back, Theme.P.Text, 0.08);

    private sealed partial class Box
    {
        // Puts backgrounds (null = the box's own) under stretches of the text without selecting them: a selection moved about would scroll the box to it.
        public void Back(IEnumerable<(int From, int To, Color? Color)> stretches)
        {
            if (Document() is not { } doc) return;
            doc.Freeze(IntPtr.Zero);
            doc.Undo(-9999995 /* tomSuspend */, IntPtr.Zero);
            // a locked box (a text only read) refuses the colours without a word: unlocked while they go in (the property would change its look)
            bool locked = ReadOnly;
            if (locked) SendMessage(Handle, 0xCF /* EM_SETREADONLY */, 0, null);
            try
            {
                foreach (var (from, to, color) in stretches)
                {
                    if (doc.Range(from, to, out var range) != 0) continue;
                    if (range.GetFont(out var font) == 0) { font.SetBackColor(color is { } c ? ColorTranslator.ToWin32(c) : -9999997 /* tomAutoColor */); Marshal.ReleaseComObject(font); }
                    Marshal.ReleaseComObject(range);
                }
            }
            finally
            {
                if (locked) SendMessage(Handle, 0xCF, 1, null);
                doc.Undo(-9999994 /* tomResume */, IntPtr.Zero);
                doc.Unfreeze(IntPtr.Zero);
                Marshal.ReleaseComObject(doc);
            }
        }
    }

    // As far as they are used (the order of the methods is the interface).
    [ComImport, Guid("8CC497C2-A1DF-11CE-8098-00AA0047BE5D"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface ITextRange
    {
        void GetText(); void SetText(); void GetChar(); void SetChar(); void GetDuplicate(); void GetFormattedText(); void SetFormattedText();
        void GetStart(); void SetStart(); void GetEnd(); void SetEnd();
        [PreserveSig] int GetFont(out ITextFont font);
        void SetFont(); void GetPara(); void SetPara(); void GetStoryLength(); void GetStoryType(); void Collapse(); void Expand(); void GetIndex(); void SetIndex(); void SetRange();
        void InRange(); void InStory(); void IsEqual(); void Select(); void StartOf(); void EndOf(); void Move(); void MoveStart(); void MoveEnd();
        void MoveWhile(); void MoveStartWhile(); void MoveEndWhile(); void MoveUntil(); void MoveStartUntil(); void MoveEndUntil();
        void FindText(); void FindTextStart(); void FindTextEnd(); void Delete(); void Cut(); void Copy(); void Paste(); void CanPaste(); void CanEdit(); void ChangeCase();
        [PreserveSig] int GetPoint(int what, out int x, out int y);
    }

    [ComImport, Guid("8CC497C3-A1DF-11CE-8098-00AA0047BE5D"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface ITextFont
    {
        void GetDuplicate(); void SetDuplicate(); void CanChange(); void IsEqual(); void Reset(); void GetStyle(); void SetStyle(); void GetAllCaps(); void SetAllCaps();
        void GetAnimation(); void SetAnimation(); void GetBackColor();
        [PreserveSig] int SetBackColor(int color);
    }
}
