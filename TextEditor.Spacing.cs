namespace Twin;

// TextEditor: the room below paragraphs and lists (MarkdownSpacing says which), a look like any other (TextEditor.Look). Whether a line wraps is known
// only once the box has laid it out, so a line that begins or ends to wrap is styled once more. While editing, the room under a list holds a "+" that
// adds an item to it.
internal sealed partial class TextEditor
{
    private int[] _spaced = [];
    private bool _respacing;
    private readonly List<PlusMark> _pluses = new();
    private readonly List<(Rectangle At, int Item)> _plusAt = new();      // where they are, in the box

    private int Space(int line) => line < _spaced.Length ? _spaced[line] : 0;

    private int[] Spacing(List<MdLine> lines) => MarkdownSpacing.Rooms(lines, _folds.Hidden,
        n => _box.GetLineFromCharIndex(lines[n].Start) != _box.GetLineFromCharIndex(lines[n].Start + lines[n].Text.Length), Edits);

    internal IReadOnlyList<(Rectangle At, int Item)> Pluses => _plusAt;

    // At the column of the mark of the list's last item: below that item, where the mark of the next one would come.
    private void PlacePluses()
    {
        _plusAt.Clear();
        if (_markdown && Edits && _linesOf.Length == _box.TextLength)
            foreach (var plus in MarkdownSpacing.Adds(_lines, _folds.Hidden))
            {
                var item = _lines[plus.Item];
                int size = Zoomed(14), start = _box.PlaceOf(_lines[plus.Under].Start).Y;
                if (start > _box.ClientSize.Height) break;
                int middle = start + Zoomed(9);
                if (!plus.OnEmpty)
                {
                    int next = plus.Under + 1;
                    while (next < _lines.Count && _folds.Hidden(next)) next++;
                    middle = (next < _lines.Count ? _box.PlaceOf(_lines[next].Start).Y : _box.Whole - _box.ScrollAt.Y) - Zoomed(MarkdownSpacing.Add / 2);
                }
                var at = new Rectangle(Marked(item).X - size / 2, middle - size / 2, size, size);
                if (at.Bottom > 0 && at.Top < _box.ClientSize.Height) _plusAt.Add((at, plus.Item));
            }
        for (int i = 0; i < _plusAt.Count; i++)
        {
            if (i == _pluses.Count) { var made = new PlusMark { Enabled = false, Visible = false }; _pluses.Add(made); _box.Controls.Add(made); }
            var mark = _pluses[i];
            if (mark.Bounds != _plusAt[i].At) { mark.Bounds = _plusAt[i].At; mark.Invalidate(); }
            mark.Visible = true;
        }
        for (int i = _plusAt.Count; i < _pluses.Count; i++) if (_pluses[i].Visible) _pluses[i].Visible = false;
    }

    private int? PlusItemAt(Point p)
    {
        foreach (var (at, item) in _plusAt)
            if (Rectangle.Inflate(at, Zoomed(3), Zoomed(2)).Contains(p)) return item;
        return null;
    }

    // A click on a "+": the next item of that level, the cursor where its words begin.
    private bool PressedPlus(Point p)
    {
        if (PlusItemAt(p) is not { } item || !Writable) return false;
        _box.Focus();
        _keyed = _wentLeft = false; _clicked = true;
        if (MarkdownEdit.NewItem(_box.Text, _lines[item].Start, under: false) is { } made) Make(made);
        return true;
    }

    // Disabled, as the other things drawn over the box, so that the box gets the mouse.
    private sealed class PlusMark : Control
    {
        public PlusMark() => SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);

        protected override void OnPaint(PaintEventArgs e)
        {
            var p = Twin.Theme.P;
            e.Graphics.Clear(p.Back);
            int thick = Math.Max(1, Width / 10), arm = Width * 3 / 4;
            using var ink = new SolidBrush(p.Dim);
            e.Graphics.FillRectangle(ink, (Width - arm) / 2, (Height - thick) / 2, arm, thick);
            e.Graphics.FillRectangle(ink, (Width - thick) / 2, (Height - arm) / 2, thick, arm);
        }
    }
}
