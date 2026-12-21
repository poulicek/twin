namespace Twin;

// PaneView: the tooltip over the item under the mouse (list row or tile): its properties, also those the narrow window has no column for (rules: ItemTip.cs).
internal sealed partial class PaneView
{
    private readonly ToolTip _itemTip = new() { OwnerDraw = true, ShowAlways = true };
    private readonly System.Windows.Forms.Timer _itemTipTimer = new() { Interval = 600 };
    private Entry? _tipItem;      // the item the mouse rests on (its tooltip is wanted, shown or not)
    private bool _tipOn;

    private void InitItemTip()
    {
        _itemTip.Popup += (_, e) => e.ToolTipSize = TipSize(_itemTip.GetToolTip(e.AssociatedControl!));
        _itemTip.Draw += (_, e) => DrawItemTip(e.Graphics, e.Bounds, e.ToolTipText);
        _itemTipTimer.Tick += (_, _) => { _itemTipTimer.Stop(); ShowItemTip(); };
    }

    private void HideItemTip()
    {
        _itemTipTimer.Stop(); _tipItem = null;
        if (_tipOn) { _tipOn = false; _itemTip.Hide(this); }
    }

    // Called on every mouse move: a new item under the mouse restarts the wait; the tooltip stays while the mouse is on the item.
    private void TrackItemTip(Point p)
    {
        if (MouseButtons != MouseButtons.None || _band || _dragThumb || _edit.Visible || p.Y < RowsTop || p.Y >= RowsTop + RowsHeight || OnBar(p)) { HideItemTip(); return; }
        int i = Tiles ? TileAt(p) : RowAt(p.Y);
        var it = i >= 0 && i < _items.Count ? _items[i] : null;
        if (it == null || !ItemTip.Wanted(it.IsUp, it.IsDrive, it.IsNew)) { HideItemTip(); return; }
        if (ReferenceEquals(it, _tipItem)) return;
        HideItemTip(); _tipItem = it; _itemTipTimer.Start();
    }

    private async void ShowItemTip()
    {
        if (_tipItem is not { } it || !_items.Contains(it)) return;
        string path = PathOf(it);
        var cloud = CloudOf(it);
        var basic = new TipItem(it.Name, it.IsDir, it.Size, it.DirSize, it.Time, it.Attr, it.Folder, cloud is Cloud.Online or Cloud.Pinned or Cloud.Syncing ? CloudText(cloud) : "");
        bool local = !InZip && !InOnline && path.Length > 0, fast = (it.Attr & (FileAttributes)(CloudRule.RecallOnData | CloudRule.RecallOnOpen)) != 0;      // (an online-only file is not downloaded for a tooltip)
        var shell = local ? await Task.Run(() => ShellProps.Read(path, fast)) : new List<TipFact>();
        if (!ReferenceEquals(it, _tipItem) || IsDisposed || !IsHandleCreated || !ClientRectangle.Contains(PointToClient(MousePosition)) || Form.ActiveForm != FindForm()) return;
        var rows = ItemTip.All(basic, shell);
        var text = it.Name + string.Concat(rows.Select(r => "\n" + r.Label + "\t" + r.Value));
        var size = TipSize(text);
        var at = MousePosition; at.Offset(Px(14), Px(22));
        var area = Screen.FromPoint(MousePosition).WorkingArea;
        if (at.X + size.Width > area.Right) at.X = Math.Max(area.Left, MousePosition.X - size.Width - Px(8));
        if (at.Y + size.Height > area.Bottom) at.Y = Math.Max(area.Top, MousePosition.Y - size.Height - Px(8));
        var cl = PointToClient(at);
        _tipOn = true;
        _itemTip.Show(text, this, cl.X, cl.Y, 30000);
    }

    // ---- drawing: the name in bold, then label (dim) and value in two columns ----
    private const int TipValueMax = 380;

    private (string Name, List<(string L, string V)> Rows) TipParts(string text)
    {
        var lines = text.Split('\n');
        return (lines[0], lines.Skip(1).Select(l => l.Split('\t') is var a && a.Length > 1 ? (a[0], a[1]) : (a[0], "")).ToList());
    }

    private (int Label, int Value, int Name) TipWidths(string name, List<(string L, string V)> rows)
    {
        const TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        using var bold = Ui.Font(_font.Size, FontStyle.Bold);
        int lw = rows.Count == 0 ? 0 : rows.Max(r => TextRenderer.MeasureText(r.L, _small, Size.Empty, f).Width) + Px(14);
        int vw = rows.Count == 0 ? 0 : Math.Min(Px(TipValueMax), rows.Max(r => TextRenderer.MeasureText(r.V, _small, Size.Empty, f).Width));
        int nw = Math.Min(Px(TipValueMax) + Px(120), TextRenderer.MeasureText(name, bold, Size.Empty, f).Width);
        return (lw, vw, nw);
    }

    private Size TipSize(string text)
    {
        var (name, rows) = TipParts(text);
        var (lw, vw, nw) = TipWidths(name, rows);
        using var bold = Ui.Font(_font.Size, FontStyle.Bold);
        int w = Math.Max(nw, lw + vw) + Px(20), h = bold.Height + Px(10) + rows.Count * (_small.Height + Px(3)) + Px(10);
        return new Size(w, h);
    }

    private void DrawItemTip(Graphics g, Rectangle b, string text)
    {
        var p = Theme.P; var (name, rows) = TipParts(text); var (lw, _, _) = TipWidths(name, rows);
        const TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
        g.Clear(Theme.Blend(p.Dialog, p.Text, 0.05));
        using (var pen = new Pen(Theme.Blend(p.Stroke, p.Text, 0.14))) g.DrawRectangle(pen, 0, 0, b.Width - 1, b.Height - 1);
        using var bold = Ui.Font(_font.Size, FontStyle.Bold);
        int x = Px(10), y = Px(8), rowH = _small.Height + Px(3);
        TextRenderer.DrawText(g, name, bold, new Rectangle(x, y, b.Width - 2 * x, bold.Height), p.Text, f);
        y += bold.Height + Px(4);
        foreach (var (l, v) in rows)
        {
            TextRenderer.DrawText(g, l, _small, new Rectangle(x, y, lw, rowH), p.Dim, f);
            TextRenderer.DrawText(g, v, _small, new Rectangle(x + lw, y, b.Width - x - lw - Px(10), rowH), p.Text, f);
            y += rowH;
        }
    }
}
