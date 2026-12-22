using System.Runtime.InteropServices;

namespace Twin;

// TextEditor: Markdown shown formatted (MarkdownStyle). Only the look of the characters changes, never the text. The marks are hidden, except on the line
// the cursor is on while the editor has the focus, so that they can be edited there (what makes a list item's level never is). A divider is drawn over its
// marks. Styling is kept out of the undo history.
internal sealed partial class TextEditor
{
    private List<string> _looks = new();      // the key of each line as it was last styled
    private int _revealed = -1;               // the line whose marks are seen (-1 = none)
    private List<MdLine> _lines = new();      // of the text _linesOf
    private string _linesOf = "\0";
    private List<int> _rules = new();         // where the drawn dividers start

    private void Restyle(bool all = false)
    {
        if (!_markdown || _styling || !_box.IsHandleCreated) return;
        var lines = Lines();
        int reveal = _revealed;      // kept while something is being selected: over several lines, or with the mouse
        if (!_box.Focused || _box.ReadOnly) reveal = -1;
        else if (!Box.Held && !_box.SelectedText.Contains('\n')) reveal = LineAt(lines, _box.SelectionStart);
        var keys = lines.Select((l, i) => (i == reveal ? "*" : "") + l.Key).ToList();
        // the lines between the same beginning and the same end as before have changed
        int head = 0, tail = 0;
        if (!all)
        {
            while (head < keys.Count && head < _looks.Count && keys[head] == _looks[head]) head++;
            while (tail < keys.Count - head && tail < _looks.Count - head && keys[^(tail + 1)] == _looks[^(tail + 1)]) tail++;
        }
        _looks = keys; _revealed = reveal;
        _rules = lines.Where((l, i) => l.Block == MdBlock.Rule && i != reveal).Select(l => l.Start).ToList();
        if (head >= keys.Count - tail) return;
        _styling = true;
        _box.Quietly(() => { for (int i = head; i < keys.Count - tail; i++) Paint(lines[i], i == reveal); });
        _styling = false;
    }

    private List<MdLine> Lines()
    {
        var text = _box.Text;
        if (text != _linesOf) { _linesOf = text; _lines = MarkdownStyle.Of(text); }
        return _lines;
    }

    // The lines that are no text: over the hidden marks of each divider, and the grid of each table. Each is a child of the box, so that the box never
    // paints over it (no blinking).
    private void PlaceRules()
    {
        var wanted = new List<(Rectangle At, Color Color)>();
        if (_markdown)
        {
            var faint = Theme.Blend(Theme.P.Back, Theme.P.Text, 0.12);
            var grid = Theme.Blend(Theme.P.Back, Theme.P.Text, 0.22);
            int thin = Math.Max(1, Px(1)), length = _box.TextLength;
            int width = _box.Width - SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi) - Px(4);
            foreach (var at in _rules.Where(a => a < length))
            {
                var p = _box.GetPositionFromCharIndex(at);
                if (p.Y > -Px(30) && p.Y < _box.ClientSize.Height) wanted.Add((new(p.X, p.Y + Px(9), Math.Max(0, width - p.X), thin), faint));
            }
            for (int n = 0; n < _lines.Count; n++)
            {
                var l = _lines[n];
                if (l.Block != MdBlock.Table || l.Depth == 0 || l.Depth == 2 || l.Start + l.Text.Length > length) continue;
                var top = _box.GetPositionFromCharIndex(l.Start);
                if (top.Y > _box.ClientSize.Height) break;
                bool more = n + 1 < _lines.Count && l.Start + l.Text.Length < length;
                int bottom = more ? _box.GetPositionFromCharIndex(_lines[n + 1].Start).Y : top.Y + Px(20);
                if (bottom < 0) continue;
                var bars = l.Runs.Where(r => r.Look == MdLook.Bar).Select(r => l.Start + r.Start).ToList();
                if (bars.Count < 2) continue;
                int half = (_box.GetPositionFromCharIndex(bars[0] + 1).X - _box.GetPositionFromCharIndex(bars[0]).X) / 2;
                var across = bars.Select(b => _box.GetPositionFromCharIndex(b).X + half).ToList();
                foreach (var x in across) wanted.Add((new(x, top.Y, thin, bottom - top.Y), grid));
                wanted.Add((new(across[0], top.Y, across[^1] - across[0] + thin, thin), grid));
                // under the head and under the table's last row (the rule line between is hardly any height)
                bool last = n + 1 >= _lines.Count || _lines[n + 1] is not { Block: MdBlock.Table, Depth: > 0 };
                if (l.Depth == 3 || last) wanted.Add((new(across[0], bottom, across[^1] - across[0] + thin, thin), grid));
            }
        }
        while (_box.Controls.Count < wanted.Count) _box.Controls.Add(new Control { Enabled = false });
        for (int i = 0; i < _box.Controls.Count; i++)
        {
            var line = _box.Controls[i];
            if (i >= wanted.Count) { line.Visible = false; continue; }
            if (line.BackColor != wanted[i].Color) line.BackColor = wanted[i].Color;
            if (line.Bounds != wanted[i].At) line.Bounds = wanted[i].At;
            line.Visible = true;
        }
    }

    private static int LineAt(List<MdLine> lines, int at)
    {
        int i = lines.FindLastIndex(l => l.Start <= at);
        return Math.Max(0, i);
    }

    private void Paint(MdLine l, bool reveal)
    {
        var p = Theme.P;
        bool table = l.Block == MdBlock.Table && l.Depth > 0, rule = table && l.Depth == 2;
        float size = rule ? 1f : l.Block switch { MdBlock.Heading1 => 20f, MdBlock.Heading2 => 17f, MdBlock.Heading3 => 14f, _ => 13f };
        bool heading = l.Block is MdBlock.Heading1 or MdBlock.Heading2 or MdBlock.Heading3;
        bool mono = l.Block is MdBlock.Code or MdBlock.Fence or MdBlock.Table;
        var rest = Theme.Blend(p.Back, p.Text, 0.08);
        var color = rule || l.Block == MdBlock.Rule && !reveal ? p.Back : l.Block is MdBlock.Quote or MdBlock.Rule or MdBlock.Comment ? p.Dim : p.Text;
        var back = l.Block == MdBlock.Code ? rest : p.Back;

        _box.Select(l.Start, Math.Min(l.Text.Length + 1, _box.TextLength - l.Start));      // (with its line end)
        _box.Format(mono ? "Consolas" : Ui.Text, size, color, back, heading || table && l.Depth == 3 ? MdLook.Bold : MdLook.None);
        bool dot = l.Block == MdBlock.Bullet;
        _box.SelectionBullet = dot;
        _box.SelectionIndent = Px(l.Block is MdBlock.Bullet or MdBlock.Number ? 8 + 20 * l.Depth : l.Block == MdBlock.Continuation ? 24 + 20 * l.Depth : l.Block == MdBlock.Quote ? 14 : 0);
        if (dot) _box.BulletIndent = Px(16);

        foreach (var r in l.Runs)
        {
            if (r.Length == 0) continue;
            _box.Select(l.Start + r.Start, r.Length);
            // in a table nothing may take less room than it has in the source, or the columns would not line up: what is not seen is painted out
            if (r.Look == MdLook.Bar || table && (r.Look & MdLook.Mark) != 0) _box.Format(null, 0, r.Look != MdLook.Bar && reveal ? p.Dim : p.Back, null, MdLook.None);
            else if ((r.Look & MdLook.Mark) != 0) { if (reveal && (r.Look & MdLook.Stays) == 0) _box.Format(null, 0, p.Dim, null, MdLook.None); else _box.Format(null, 0, null, null, MdLook.Mark); }
            else if (r.Look == MdLook.Code) _box.Format("Consolas", 0, null, Theme.Blend(p.Back, p.Text, 0.08), MdLook.None);
            else _box.Format(null, 0, r.Look == MdLook.Link ? p.Accent : null, null, r.Look | (heading ? MdLook.Bold : MdLook.None));
        }
    }

    private sealed partial class Box
    {
        // The look of the selection: only what is given changes. Mark = hidden.
        public void Format(string? face, float px, Color? color, Color? back, MdLook look)
        {
            var f = new CharFormat { Size = Marshal.SizeOf<CharFormat>(), Face = face ?? "" };
            if (face != null) { f.Mask |= 0x20000000; }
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

        // Nothing of the selection is hidden.
        public void ShowAll()
        {
            var f = new CharFormat { Size = Marshal.SizeOf<CharFormat>(), Face = "", Mask = 0x100 /* CFM_HIDDEN */ };
            SendMessageFormat(Handle, 0x444, 1, ref f);
        }

        // Runs `paint` (which moves the selection) without the screen, the scroll position, the selection or the undo history showing it.
        public void Quietly(Action paint)
        {
            int at = SelectionStart, length = SelectionLength;
            var scroll = new Point();
            SendMessagePoint(Handle, 0x4DD /* EM_GETSCROLLPOS */, 0, ref scroll);
            var doc = Document();
            doc?.Freeze(IntPtr.Zero); doc?.Undo(-9999995 /* tomSuspend */, IntPtr.Zero);
            try { paint(); }
            finally
            {
                Select(at, length);
                SendMessagePoint(Handle, 0x4DE /* EM_SETSCROLLPOS */, 0, ref scroll);
                doc?.Undo(-9999994 /* tomResume */, IntPtr.Zero); doc?.Unfreeze(IntPtr.Zero);
                if (doc != null) Marshal.ReleaseComObject(doc);
            }
            Invalidate();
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
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessageFormat(IntPtr h, int msg, nint w, ref CharFormat f);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessagePoint(IntPtr h, int msg, nint w, ref Point p);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessageOle(IntPtr h, int msg, nint w, ref IntPtr o);
}
