namespace Twin;

// TextEditor: a list item dragged by its bullet or number, while editing. A line shows where it will land, joined to the item it would hang on, the mouse left or right
// which level it gets there; Esc leaves everything as it was. Where it may go and what comes of the text says MarkdownMove.
internal sealed partial class TextEditor
{
    private sealed class ItemDrag
    {
        public required int Item;                 // its line
        public required string Text;              // as it was when the drag began
        public required List<MarkdownMove.Gap> Gaps;
        public Point Mouse;                       // in the box
        public (MarkdownMove.Gap Gap, int Level)? Target;
        public readonly System.Windows.Forms.Timer Scroll = new() { Interval = 30 };
    }

    private ItemDrag? _drag;
    private Point _pressedAt;                     // where the button went down on a mark
    private Control? _drop;                       // the line that shows where the item will land
    private Control? _stem, _arm;                 // and the one from the item it would hang on down to there (to a parent: round the corner)

    // The button held on a mark and moved: far enough, it is a drag and no click any more.
    private void DragItemTo(Point p)
    {
        if (_drag == null)
        {
            var slack = SystemInformation.DragSize;
            if (!_menuDue || !Writable || Math.Abs(p.X - _pressedAt.X) <= slack.Width / 2 && Math.Abs(p.Y - _pressedAt.Y) <= slack.Height / 2) return;
            _menuDue = false;
            var lines = Lines();
            int item = LineAt(lines, _box.SelectionStart);
            var gaps = MarkdownMove.Gaps(lines, item);
            if (gaps.Count == 0) return;
            _drag = new() { Item = item, Text = _box.Text, Gaps = gaps };
            _marker?.Hide();
            _drag.Scroll.Tick += (_, _) => ScrollByDrag();
            _drag.Scroll.Start();
        }
        _drag.Mouse = p;
        PlaceDrop();
    }

    // The button over the cursor's item covers its mark: held and moved, the box takes over from it.
    private void DragByButton(Control button)
    {
        Point down = default;
        button.MouseDown += (_, e) => down = e.Location;
        button.MouseMove += (_, e) =>
        {
            var slack = SystemInformation.DragSize;
            if (e.Button != MouseButtons.Left || !Writable || Math.Abs(e.X - down.X) <= slack.Width / 2 && Math.Abs(e.Y - down.Y) <= slack.Height / 2) return;
            _pressedAt = _box.PointToClient(button.PointToScreen(down));
            var now = _box.PointToClient(button.PointToScreen(e.Location));
            _menuDue = true;
            button.Hide();                        // (it lets go of the mouse without a click)
            _box.Capture = true;
            DragItemTo(now);
        };
    }

    private void ScrollByDrag()
    {
        if (_drag is not { } drag) return;
        int edge = Zoomed(24), by = drag.Mouse.Y < edge ? -1 : drag.Mouse.Y > _box.ClientSize.Height - edge ? 1 : 0;
        if (by == 0) return;
        _box.GoTo(_box.ScrollAt.Y + by * Zoomed(14));
        PlaceDrop();
    }

    // The gap nearest to the mouse and the level its place across says, shown by the line.
    private void PlaceDrop()
    {
        if (_drag is not { } drag || _linesOf != drag.Text) return;
        // where level 0 has its mark, taken from the dragged item's own
        int step = Zoomed(MarkdownLayout.Words(1) - MarkdownLayout.Words(0));
        int zero = Marked(_lines[drag.Item]).X - step * _lines[drag.Item].Depth;
        int last = MarkdownFolds.End(_lines, drag.Item);
        (MarkdownMove.Gap Gap, int Y, int Max)? best = null;
        void Offer(MarkdownMove.Gap gap, int y, int max)
        {
            if (best == null || Math.Abs(y - drag.Mouse.Y) < Math.Abs(best.Value.Y - drag.Mouse.Y)) best = (gap, y, max);
        }
        int Top(int n) => _box.PlaceOf(_lines[n].Start).Y;
        // (under the words of a row, not under the room behind it, where a "+" may stand)
        int Under(int n) => _box.Below(EndOf(n)) - Zoomed(Space(n));
        foreach (var gap in drag.Gaps)
        {
            int max = gap.Max;
            // behind lines that are folded away: beside the folded item or further out, not among what is unseen
            if (gap.After >= 0 && Hidden(gap.After))
            {
                if (Hidden(gap.Next)) continue;
                max = Math.Max(gap.Min, Math.Min(max, _lines[Math.Max(0, _view.At(gap.After))].Depth));
            }
            else if (Hidden(gap.Next)) continue;
            // (around where it is, both its upper and its lower edge)
            if (gap.After < drag.Item && gap.Next > last)
            {
                Offer(gap, Top(drag.Item), max);
                Offer(gap, Under(last), max);
            }
            else Offer(gap, gap.After >= 0 && !Hidden(gap.After) ? Under(gap.After) : Top(Math.Min(gap.Next, _lines.Count - 1)), max);
        }
        if (best is not var (to, at, most)) return;
        int level = Math.Clamp((int)Math.Round((drag.Mouse.X - zero) / (double)step), to.Min, most);
        drag.Target = (to, level);
        if (_drop == null) Controls.Add(_drop = new Control { Enabled = false, Visible = false });
        int thick = Math.Max(2, Px(2)), x = Math.Max(0, zero + step * level - Zoomed(5));
        _drop.BackColor = Theme.P.Accent;
        _drop.Bounds = new(_box.Left + x, _box.Top + Math.Clamp(at - thick / 2, 0, Math.Max(0, _box.ClientSize.Height - thick)), Math.Max(0, _clip.Width - x - Px(4)), thick);
        _drop.Visible = true;
        _drop.BringToFront();
        JoinDrop(drag.Item, to, level, at, x);
    }

    // As the lines of a list join its items: straight down from the mark of the one before, from a parent's also across to where the landing line begins.
    private void JoinDrop(int item, MarkdownMove.Gap gap, int level, int at, int x)
    {
        Rectangle stem = default, arm = default;
        if (MarkdownMove.Before(_lines, item, gap, level) is var (line, parent) && !Hidden(line))
        {
            var mark = Marked(_lines[line]);
            int thin = Math.Max(1, Px(1)), top = Math.Clamp(mark.Y + mark.Room, 0, _box.ClientSize.Height), end = Math.Clamp(at, 0, _box.ClientSize.Height);
            if (end > top) stem = new(_box.Left + mark.X, _box.Top + top, thin, end - top);
            if (parent && x > mark.X) arm = new(_box.Left + mark.X, _box.Top + Math.Clamp(at, 0, Math.Max(0, _box.ClientSize.Height - thin)), x - mark.X, thin);
        }
        Show(ref _stem, stem);
        Show(ref _arm, arm);
        void Show(ref Control? part, Rectangle where)
        {
            if (where.IsEmpty) { if (part != null) part.Visible = false; return; }
            if (part == null) Controls.Add(part = new Control { Enabled = false, Visible = false });
            part.BackColor = Theme.P.Accent;
            part.Bounds = where;
            part.Visible = true;
            part.BringToFront();
        }
    }

    private void DropItem()
    {
        if (_drag is not { } drag) return;
        var target = drag.Target;
        CancelItemDrag();
        if (!Writable || _box.Text != drag.Text || target is not var (gap, level) || MarkdownMove.Move(drag.Text, drag.Item, gap, level) is not { } change) return;
        Make(change);
    }

    private void CancelItemDrag()
    {
        if (_drag == null) return;
        _drag.Scroll.Dispose();
        _drag = null;
        foreach (var part in new[] { _drop, _stem, _arm })
            if (part != null) part.Visible = false;
    }
}
