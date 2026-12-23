using System.Runtime.InteropServices;

namespace Twin;

// TextEditor: while the find bar is open every hit in sight (and a little around it) stands on a colour; the one gone to is selected as well. A look only,
// kept out of the text and of the undo history, and taken away when the bar closes.
internal sealed partial class TextEditor
{
    private const int Beside = 1500;      // characters coloured before and after what is in sight
    private (string Text, string What, bool Case, bool On) _litOf = ("", "", false, false);
    private int _litFrom, _litTo;         // the stretch that was coloured
    private bool _lit, _relight, _lightAsked;      // something of this text was coloured; its look was put on anew since; colouring is on its way

    internal static Color HitColor => Theme.Blend(Theme.P.Back, Theme.P.Amber, Theme.Dark ? 0.38 : 0.35);

    private void Light()
    {
        if (!_finds && !_lit || _filling || _making || _styling || Box.Held || !_box.IsHandleCreated) return;
        if (_box.TextLength != _seen.Length) return;      // (typing: Typed comes)
        var now = (Text: _seen, What: _find!.What.Text, Case: _find.MatchCase, On: _finds);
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
        var hits = _finds ? Hits().Where(h => h >= _litFrom && h < _litTo && !PaintedOut(h, now.What.Length)).ToList() : new();
        if (hits.Count == 0 && !_lit) return;
        _lit = true;
        var color = HitColor;
        Painting(() => _box.Back(Clean(from, to).Concat(hits.Select(h => (h, h + now.What.Length, (Color?)color))).ToList()));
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
    private bool PaintedOut(int at, int length)
    {
        if (!_markdown) return false;
        var lines = Lines(); int n = LineAt(lines, at); var l = lines[n];
        return l.Block == MdBlock.Table && l.Depth > 0 && n != _revealed && l.Runs.Any(r => (r.Look & MdLook.Mark) != 0 && l.Start + r.Start < at + length && at < l.Start + r.Start + r.Length);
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
