using System.Runtime.InteropServices;

using static Twin.MarkdownLayout;

namespace Twin;

// TextEditor: Markdown shown formatted (MarkdownStyle). Only the look of the characters changes, never the text. The marks are hidden, except on the line
// the cursor is on while the editor has the focus, so that they can be edited there (what makes a list item's level never is). A divider is drawn over its
// marks, and the items of a list are joined by thin lines (MarkdownLinks). Styling is kept out of the undo history.
internal sealed partial class TextEditor
{
    private List<string> _looks = new();      // the key of each line as it was last styled
    private int _revealed = -1;               // the line whose marks are seen (-1 = none)
    private int _opened = -1;                 // in a table: which link of that line shows its address, the one the cursor is at (-1 = none)
    private List<MdLine> _lines = new();      // of the text _linesOf
    private string _linesOf = "\0";
    private List<int> _rules = new();         // where the drawn dividers start

    private string _stops = "";      // the tab stops as they were last set

    // What has to be looked at anew after a change, always in this order. Rows: the tab stops are set again even if they seem the same.
    [Flags] private enum Anew { Look = 1, Rows = 2, Columns = 4, Rules = 8, Bar = 16, Spelling = 32, Light = 64, Hits = 128, Strip = 256 }

    private void Relook(Anew what)
    {
        if ((what & Anew.Look) != 0) Restyle();
        if ((what & Anew.Rows) != 0) _stops = "";
        if ((what & (Anew.Rows | Anew.Columns)) != 0 && _markdown) LineUpColumns(Lines());      // (nothing can be measured while the box is kept from drawing)
        if ((what & Anew.Rules) != 0) PlaceRules();
        if ((what & Anew.Bar) != 0) UpdateBar();
        if ((what & Anew.Spelling) != 0) Spell();
        if ((what & Anew.Light) != 0) Light();
        if ((what & Anew.Hits) != 0) CountHits();
        if ((what & Anew.Strip) != 0) Invalidate(Strip);
    }

    internal void Restyle(bool all = false)
    {
        if (all) _stops = "";
        if (!_markdown || _styling || !_box.IsHandleCreated) return;
        var lines = Lines();
        _marks.Follow(_linesOf);
        Outline();
        PlanThumbs(lines);
        _spaced = Spacing(lines);
        int reveal = _revealed, opened = _opened;      // kept while something is being selected: over several lines, or with the mouse
        if (_showing >= 0) Reveal(_showing);
        else if (!Finding && (!_box.Focused || _box.ReadOnly)) reveal = opened = -1;
        else if (!Box.Held && !_box.SelectedText.Contains('\n')) Reveal(_box.SelectionStart);
        void Reveal(int at)
        {
            reveal = LineAt(lines, at);
            var l = lines[reveal];
            opened = l.Block == MdBlock.Table ? Array.FindIndex(l.Hrefs, h => at >= l.Start + h.Start && at <= l.Start + h.End) : -1;
        }
        var keys = lines.Select((l, i) => Hidden(i) ? "-" + l.Key : (i == reveal ? $"*{opened}" : "") + l.Key + (Room(i) + Space(i) is > 0 and var room ? $"+{room}" : "") + (Edits && l.Text.Contains('#') ? "~" : "") + string.Concat(l.Hrefs.Select(h => Missing(h.Address) ? "!" : "."))).ToList();
        // the lines between the same beginning and the same end as before have changed
        int head = 0, tail = 0;
        if (!all && !_view.Filtered)      // (unseen lines are anywhere: all is painted)
        {
            while (head < keys.Count && head < _looks.Count && keys[head] == _looks[head]) head++;
            while (tail < keys.Count - head && tail < _looks.Count - head && keys[^(tail + 1)] == _looks[^(tail + 1)]) tail++;
        }
        // (a line that came by a key has the look of the one it was split from, whatever its key says)
        if (!all && keys.Count != _looks.Count && _looks.Count > 0)
        {
            int at = LineAt(lines, _box.SelectionStart);
            head = Math.Min(head, Math.Max(0, at - 1));
            tail = Math.Min(tail, keys.Count - 1 - at);
        }
        bool was = _looks.Count - tail > head && _looks[^(tail + 1)].StartsWith('-');      // (the last of them was folded)
        var looked = _looks;
        _looks = keys; _revealed = reveal; _opened = opened;
        _rules = lines.Where((l, i) => l.Block == MdBlock.Rule && i != reveal && !Hidden(i)).Select(l => l.Start).ToList();
        if (head >= keys.Count - tail || _view.Filtered && !all && keys.SequenceEqual(looked)) return;
        // a selection beside hidden text is widened over it by the box: folded lines are painted with what follows, shown first and hidden last, and the
        // first line seen behind lines that are or were folded is painted, too (its unseen beginning is shown with them)
        while (head > 0 && Hidden(head - 1)) head--;
        while (tail > 0 && (was || Hidden(keys.Count - tail - 1))) { tail--; was = false; }
        int from = lines[head].Start, to = lines[keys.Count - tail - 1].Start + lines[keys.Count - tail - 1].Text.Length;
        Painting(() => _box.Quietly(() =>
        {
            var folded = Enumerable.Range(head, keys.Count - tail - head).Where(Hidden).ToList();
            foreach (int i in folded) { Whole(lines[i]); _box.ShowAll(); }
            for (int i = head; i < keys.Count - tail; i++) if (!Hidden(i)) Paint(lines[i], i == reveal && !(lines[i].Block == MdBlock.Table && lines[i].Depth == 2), Room(i) + Space(i));
            WidenEmoji(_linesOf, from, to);
            Wave(_marks.Marked.Where(m => m.Start < to && m.End > from));
            foreach (int i in folded) Hide(lines[i]);
        }));
        _listStands = null;
        LineUpColumns(lines);
        _relight = _lit; Light();
        // (the look itself may have made a line wrap, or end to)
        if (_respacing || Spacing(lines).SequenceEqual(_spaced)) return;
        _respacing = true;
        try { Restyle(); }
        finally { _respacing = false; }
    }

    private List<MdLine> Lines()
    {
        var text = _box.Text;
        if (text != _linesOf) { _linesOf = text; _lines = MarkdownStyle.Of(text); }
        _view.Follow(_lines, () => LineAt(_lines, _box.SelectionStart));
        return _lines;
    }

    private int Twips(int px) => Px(px) * 1440 / DeviceDpi;
    // Of a row of letters so high (pixels at 96 DPI): what their own font takes, 1.2 times; in twentieths of a point.
    private static int RowTwips(float size) => (int)(size * 1.6f) * 15;
    private bool Measurable(MdLine row) => _box.GetPositionFromCharIndex(row.Start) != _box.GetPositionFromCharIndex(row.Start + row.Text.Length - 1);

    // While the look is put on, what the box reports is neither typing nor the cursor moving.
    private void Painting(Action paint) => During(Own.Styling, paint);

    // Each table gets tab stops as wide as its widest cells: measured where the box has put the words.
    private void LineUpColumns(List<MdLine> lines)
    {
        var stops = new List<(MdLine Row, int[] At, int Room)>();
        // right after a repaint the box has not laid the text out and puts every character in one place: then it is made to paint first
        if (lines.Where((l, i) => l.Block == MdBlock.Table && l.Depth == 3 && !Hidden(i)).FirstOrDefault() is { } head && !Measurable(head)) _box.Refresh();
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Block != MdBlock.Table || lines[i].Depth != 3 || Hidden(i)) continue;
            var numbers = Enumerable.Range(i, lines.Count - i).TakeWhile(k => lines[k].InTable && (k == i || lines[k].Depth != 3)).Where(k => lines[k].Depth != 2 && !Hidden(k)).ToList();
            var rows = numbers.ConvertAll(k => lines[k]);
            var widths = new List<int>();
            foreach (var (row, n) in rows.Zip(numbers))
            {
                var bars = row.Runs.Where(r => r.Look == MdLook.Bar).Select(r => r.Start).ToList();
                for (int c = 0; c + 1 < bars.Count; c++)
                {
                    // from the pipe to the tab that ends the cell
                    int from = row.Start + bars[c], to = row.Start + Math.Max(bars[c] + 1, bars[c + 1] - 1);
                    // (tab stops are set for the ordinary size of the text)
                    int wide = (int)Math.Ceiling((_box.GetPositionFromCharIndex(to).X - _box.GetPositionFromCharIndex(from).X) * 100.0 / Zoom);
                    wide = Math.Max(wide, Px(ThumbsWide(n, c) + 2 * CellLeft)) + Px(18);
                    while (widths.Count <= c) widths.Add(Px(40));
                    widths[c] = Math.Max(widths[c], wide);
                }
            }
            int at = Px(TableIndent(rows[0]));      // (tab stops count from the margin, not from a list's indent)
            var table = widths.Select(w => at += w).ToArray();
            foreach (var (row, n) in rows.Zip(numbers)) stops.Add((row, table, Room(n) + Space(n)));
        }
        if (stops.Count == 0) { _stops = ""; return; }
        if (!Measurable(stops[0].Row)) return;      // (nothing to measure by: the stops stay as they are)
        // selecting rows shows: only when a width or the set of rows changed
        var now = $"{lines.Count}:" + string.Join(";", stops.Select(s => $"{lines.IndexOf(s.Row)}={string.Join(",", s.At)}+{s.Room}"));
        if (now == _stops) return;
        _stops = now;
        Painting(() => _box.Quietly(() =>      // (the rows it selects are no places of the cursor)
        {
            for (int i = 0; i < stops.Count; i++)
            {
                var (row, at, room) = stops[i];
                bool first = row.Depth == 3, last = i + 1 >= stops.Count || stops[i + 1].Row.Depth == 3;
                _box.Select(row.Start, row.Text.Length);
                _box.SelectionTabs = at;
                _box.Around(Twips(first ? Pad + TableMargin : Pad), Twips((last ? Pad + TableMargin : Pad) + room));
            }
        }, frozen: false));
        _listStands = null;
        _box.Invalidate();      // (new tab stops alone are not repainted, and the grid is placed on a paint)
    }

    private static int LineAt(List<MdLine> lines, int at)
    {
        int low = 0, high = lines.Count - 1;      // the last one that starts at or before it
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (lines[middle].Start <= at) low = middle; else high = middle - 1;
        }
        return low;
    }

    // The line with its line end selected.
    private void Whole(MdLine l) => _box.Select(l.Start, Math.Min(l.Text.Length + 1, _box.TextLength - l.Start));

    // A line under a folded item: its text and line end hidden, and what the box still keeps room for (the end of the whole text) as low as can be.
    private void Hide(MdLine l)
    {
        Whole(l);
        _box.SelectionBullet = false;
        _box.LineHeight(1, bare: true);
        _box.Format(null, 0, null, null, MdLook.Mark);
    }

    // `room`: below it, for thumbnails.
    private void Paint(MdLine l, bool reveal, int room)
    {
        var p = Theme.P;
        bool table = l.InTable, rule = table && l.Depth == 2;
        float size = rule ? 1f : l.Block switch { MdBlock.Heading1 => 20f, MdBlock.Heading2 => 17f, MdBlock.Heading3 => 14f, _ => 13f };
        bool heading = l.Block is MdBlock.Heading1 or MdBlock.Heading2 or MdBlock.Heading3;
        bool mono = l.Block is MdBlock.Code or MdBlock.Fence || l.Block == MdBlock.Table && !table;
        var color = rule || l.Block == MdBlock.Rule && !reveal ? p.Back : l.Block is MdBlock.Quote or MdBlock.Rule or MdBlock.Comment ? p.Dim : p.Text;
        var back = l.Block == MdBlock.Code ? CodeBack : p.Back;

        Whole(l);
        _box.Format(mono ? "Consolas" : Ui.Text, size, color, back, heading ? MdLook.Bold : MdLook.None);
        if (!mono) EvenDigits(_linesOf, l.Start, l.Start + l.Text.Length);      // (code within the line gets its own font below)
        bool dot = l.Block == MdBlock.Bullet && l.Sign == null;
        _box.SelectionBullet = dot;
        // the height is that of the line's style, not of what is in it: digits, emoji and letters of other fonts stand higher and would move all below
        _box.LineHeight(rule ? 1 : RowTwips(size), bare: !table || rule);      // (Markdown's line under the first row takes no room; a row's is set with its columns)
        if (room > 0 && !table) _box.Around(0, Twips(room));
        _box.SelectionIndent = Px(table ? TableIndent(l) : l.IsItem ? Words(l.Depth) - 16 : l.Block == MdBlock.Continuation ? Words(l.Depth) : l.Block == MdBlock.Quote ? 14 : 0);
        if (dot) _box.BulletIndent = Px(16);
        // a number or an emoji hangs before the column where the words of every item of this level begin, bulleted ones and further lines too
        int mark = l.Sign is { } sign ? SignWidth(l, sign, reveal) : l.Block == MdBlock.Number ? NumberWidth(l) : -1;
        if (mark >= 0)
        {
            int column = Px(Words(l.Depth)), first = Math.Max(0, column - mark);
            _box.SelectionIndent = first; _box.SelectionHangingIndent = column - first;
        }

        if (l.Block == MdBlock.Number && MarkdownStyle.Item.Match(l.Text) is var number)
        {
            _box.Select(l.Start + number.Groups[3].Index, number.Groups[3].Length);
            _box.Format(Gap, 0, null, null, MdLook.None);
        }

        foreach (var r in l.Runs)
        {
            if (r.Length == 0) continue;
            // behind the words of a link to a missing file: room for its mark (before the rest is hidden, the box selects nothing inside hidden text)
            if (r.Look == MdLook.Mark && Array.FindIndex(l.Hrefs, h => r.Start == MarkAt(h) && r.Start + r.Length == h.End) is var gone and >= 0 && !(reveal && (!table || gone == _opened)) && Missing(l.Hrefs[gone].Address))
            {
                _box.Select(l.Start + r.Start, MarkRoom);
                _box.Format("Consolas", 0, p.Back, null, MdLook.None);
                _box.Select(l.Start + r.Start + MarkRoom, r.Length - MarkRoom);
                _box.Format(null, 0, null, null, MdLook.Mark);
                continue;
            }
            _box.Select(l.Start + r.Start, r.Length);
            // a link in a table: its address is not there but for the cursor at it (the columns go by what is seen)
            if (table && r.Look == MdLook.Mark && Array.FindIndex(l.Hrefs, h => r.Start == h.Start || r.Start == h.Words + h.WordsLength && r.Start + r.Length == h.End) is var href and >= 0)
                _box.Format(null, 0, p.Dim, null, reveal && href == _opened ? MdLook.None : MdLook.Mark);
            // other marks in a table keep their room, so that a column does not jump when the cursor comes: they are painted out
            else if (r.Look == MdLook.Bar || table && (r.Look & MdLook.Mark) != 0 && (r.Look & MdLook.Stays) == 0) _box.Format(null, 0, r.Look != MdLook.Bar && reveal ? p.Dim : p.Back, null, MdLook.None);
            else if ((r.Look & MdLook.Mark) != 0) { if (reveal && (r.Look & MdLook.Stays) == 0) _box.Format(null, 0, p.Dim, null, MdLook.None); else _box.Format(null, 0, null, null, MdLook.Mark); }
            else if (r.Look == MdLook.Code) _box.Format("Consolas", 0, null, CodeBack, MdLook.None);
            else _box.Format(null, 0, r.Look == MdLook.Link ? p.Accent : null, null, r.Look | (heading ? MdLook.Bold : MdLook.None));
        }
        PaintTags(l);
        UnderlineDates(l, l.Start, l.Start + l.Text.Length);
    }

    private int Wide(string text, string face)
    {
        if (text.Length == 0) return 0;
        using var font = new Font(face, 13f * DeviceDpi / 96, GraphicsUnit.Pixel);
        return TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
    }

    private const string Gap = "Consolas";      // of the spaces behind a number: its space is twice as wide, so the number does not crowd the words

    // The number and the spaces behind it (what made the level is not seen).
    private int NumberWidth(MdLine l)
    {
        var item = MarkdownStyle.Item.Match(l.Text);
        return NameText.Runs(item.Groups[2].Value).Sum(r => Wide(r.Text, r.Digits ? NameText.Tabular : Ui.Text)) + Wide(item.Groups[3].Value, Gap);
    }

    // From the start of an item to its words: the emoji, the spaces behind it and, on the cursor's line, the marks before it.
    private int SignWidth(MdLine l, MdSign sign, bool reveal)
    {
        int item = MarkdownStyle.Item.Match(l.Text).Length;
        return Wide(l.Text.Substring(sign.Start, sign.Length), EmojiFont) + Wide(l.Text[(sign.Start + sign.Length)..sign.End], Ui.Text) + (reveal ? Wide(l.Text[item..sign.Start], Ui.Text) : 0);
    }

    private sealed partial class Box
    {
        // The look of the selection: only what is given changes. Mark = hidden.
        public void Format(string? face, float px, Color? color, Color? back, MdLook look)
        {
            var f = new CharFormat { Size = Marshal.SizeOf<CharFormat>(), Face = face ?? "" };
            // (the emoji font only as one of symbols: else the box puts its own choice in its place)
            if (face != null) { f.Mask |= 0x20000000 | 0x08000000 /* CFM_CHARSET */; f.Charset = (byte)(face == EmojiFont ? 2 : 1); }
            if (px > 0) { f.Mask |= 0x80000000; f.Height = (int)Math.Round(px * 15); }      // (pixels at 96 DPI to twips; Windows scales them)
            if (color is { } c) { f.Mask |= 0x40000000; f.Color = ColorTranslator.ToWin32(c); }
            if (back is { } b) { f.Mask |= 0x04000000; f.Back = ColorTranslator.ToWin32(b); }
            if (face != null && px > 0) { f.Mask |= 0x1 | 0x2 | 0x4 | 0x8 | 0x100; }      // a whole line starts plain
            if ((look & MdLook.Bold) != 0) { f.Mask |= 0x1; f.Effects |= 0x1; }
            if ((look & MdLook.Italic) != 0) { f.Mask |= 0x2; f.Effects |= 0x2; }
            if ((look & MdLook.Link) != 0) { f.Mask |= 0x4; f.Effects |= 0x4; }
            if ((look & MdLook.Strike) != 0) { f.Mask |= 0x8; f.Effects |= 0x8; }
            if (look == MdLook.Mark) { f.Mask |= 0x100; f.Effects |= 0x100; }
            SendMessageFormat(Handle, 0x444 /* EM_SETCHARFORMAT */, 1 /* the selection */, ref f);
        }

        // As GetPositionFromCharIndex, which copies the whole text at every call: for the many places asked while scrolling.
        public Point PlaceOf(int at)
        {
            var p = new Point();
            SendMessagePlace(Handle, 0xD6 /* EM_POSFROMCHAR */, ref p, at);
            return p;
        }

        // Nothing of the selection is hidden.
        public void ShowAll()
        {
            var f = new CharFormat { Size = Marshal.SizeOf<CharFormat>(), Face = "", Mask = 0x100 /* CFM_HIDDEN */ };
            SendMessageFormat(Handle, 0x444, 1, ref f);
        }

        private ITextDocument? Document()
        {
            var unknown = IntPtr.Zero;
            SendMessageOle(Handle, 0x43C /* EM_GETOLEINTERFACE */, 0, ref unknown);
            if (unknown == IntPtr.Zero) return null;
            try { return Marshal.GetObjectForIUnknown(unknown) as ITextDocument; }
            finally { Marshal.Release(unknown); }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    private struct CharFormat
    {
        public int Size; public uint Mask, Effects; public int Height, Offset, Color; public byte Charset, Pitch;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Face;
        public ushort Weight; public short Spacing; public int Back, Lcid, Reserved; public short Style; public ushort Kerning;
        public byte Underline, Animation, Author, UnderlineColor;
    }

    // Windows' text object model of the box, as far as it is used (the order of the methods is the interface).
    [ComImport, Guid("8CC497C0-A1DF-11CE-8098-00AA0047BE5D"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface ITextDocument
    {
        void GetName(); void GetSelection(); void GetStoryCount(); void GetStoryRanges(); void GetSaved(); void SetSaved(); void GetDefaultTabStop(); void SetDefaultTabStop();
        void New(); void Open(); void Save();
        [PreserveSig] int Freeze(IntPtr count); [PreserveSig] int Unfreeze(IntPtr count);
        void BeginEditCollection(); void EndEditCollection();
        [PreserveSig] int Undo(int count, IntPtr done);
        void Redo();
        [PreserveSig] int Range(int from, int to, out ITextRange range);
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessagePlace(IntPtr h, int msg, ref Point p, nint at);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessageFormat(IntPtr h, int msg, nint w, ref CharFormat f);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessagePoint(IntPtr h, int msg, nint w, ref Point p);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessageOle(IntPtr h, int msg, nint w, ref IntPtr o);
}
