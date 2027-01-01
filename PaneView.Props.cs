namespace Twin;

// PaneView: the properties of the item under the cursor in the status bar (rules: ItemProps.cs). On "..": those of the folder that is open. A click on them opens
// Properties where that command runs (Commands); a line the window cuts off shows whole in a tooltip.
internal sealed partial class PaneView
{
    private readonly System.Windows.Forms.Timer _propTimer = new() { Interval = 200 };      // (waits while the cursor runs over the list)
    private string _propPath = ""; private bool _propFast, _propUp, _propWired;
    private List<PropFact> _propShell = new();

    private Rectangle _rProps;               // where the status line shows the properties (empty: it shows something else)
    private string _propsTip = "";           // the tooltip of a cut off line, else ""
    private bool _propsClick;

    // Called by DrawStatus with what it draws there: text "" = not the properties.
    private void PlaceProps(Graphics g, string text, Rectangle room)
    {
        _rProps = Rectangle.Empty; _propsClick = false; string tip = "";
        if (text.Length > 0 && room.Width > 0)
        {
            int w = TextRenderer.MeasureText(g, text, _small, Size.Empty, Gfx.Cell & ~TextFormatFlags.EndEllipsis).Width;
            _rProps = new Rectangle(room.X - Px(6), room.Y + Px(4), Math.Min(w, room.Width) + Px(12), room.Height - Px(8));
            _propsClick = Commands.For(Cmd.Properties, new Situation(_loc, InResults, Array.Empty<Entry>(), Current)).Ok;
            if (w > room.Width) tip = ItemProps.Tip(text);
        }
        if (tip == _propsTip) return;
        _propsTip = tip;
        if (_hover.Part == Part.Props && IsHandleCreated) BeginInvoke(() => { if (_hover.Part == Part.Props) SayTip(TipOf(_hover), 30000); });      // (the cursor moved by keys, or Windows' part arrived, under a resting mouse)
    }

    // The line for the cursor item, or "" when there is none to describe (a drive, a new folder, an empty list). Windows' part arrives a moment later (Invalidate).
    private string PropsLine()
    {
        if (Current is not { IsDrive: false } c || c.IsNew && !(c.IsAdd && _f3.Notes) || _path.Length == 0) return "";
        if (_f3.Notes || _gallery != null) return ItemProps.Kind(c);
        string path = c.IsUp ? _path : PathOf(c);
        bool local = !InZip && !InOnline && !OnlinePath.Is(path), ours = path == _propPath && _propUp == c.IsUp;
        if (local) Want(path, c.IsUp, !c.IsUp && CloudRule.OnlineOnly(c.Attr));
        var item = c.IsUp ? new PropItem(true, -1, -1, default, 0, null) : new PropItem(c.IsDir, c.Size, c.DirSize, c.Time, c.Attr, c.Folder);
        string? extra = null;
        if (c.IsUp) { var all = Summary(false); extra = $"{all.Files} files, {all.Dirs} folders · {Native.FormatSize(all.Size)}"; }
        return ItemProps.Status(item, extra, local && ours ? _propShell : new List<PropFact>());      // (what Windows tells is added at the end: the text only grows)
    }

    private void Want(string path, bool up, bool fast)
    {
        if (path == _propPath && up == _propUp) return;
        (_propPath, _propUp, _propFast) = (path, up, fast); _propShell = new();
        if (!_propWired) { _propWired = true; _propTimer.Tick += (_, _) => { _propTimer.Stop(); ReadProps(); }; }
        _propTimer.Stop(); _propTimer.Start();
    }

    private async void ReadProps()
    {
        var (path, up, fast) = (_propPath, _propUp, _propFast);
        var rows = await Task.Run(() =>
        {
            var r = ShellProps.Read(path, fast);
            if (up && Directory.GetLastWriteTime(path) is { Year: >= 1900 } t) r.Insert(r.Count > 0 && r[0].Label == "Type" ? 1 : 0, ItemProps.Modified(t));      // (the open folder's date is not in the list: it comes with Windows' part)
            return r;
        });
        if (IsDisposed || path != _propPath || up != _propUp) return;      // (the cursor has moved on)
        _propShell = rows; Invalidate();
    }
}
