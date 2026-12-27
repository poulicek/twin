using System.Runtime.InteropServices;

namespace Twin;

// Dropping files into a panel. The panel is a native OLE drop target that hands everything over to the shell's own drop target of the
// folder under the mouse, so copy / move / shortcut rules (Ctrl, Shift, Alt, right-button menu), conflicts, Outlook attachments and
// other virtual files behave as in Explorer. Only archives and OneDrive folders are handled by Twin (FileCommands.Drop). What a drop means is DropRules (pure); this file reads the pane and the data object into it and carries the answer out.
internal sealed partial class PaneView
{
    private const int NoDrop = -1, WholePanel = -2;
    private int _dropRow = NoDrop;      // highlighted target while something is dragged over: a folder row, the whole panel, or nothing
    private DropTarget? _drop;
    public event Action<PaneView, string, List<OnlineItem>, bool>? ItemsDropped;      // (pane, folder on OneDrive or in an archive, items, move)

    private void RegisterDrop()
    {
        Application.OleRequired();
        _drop = new DropTarget(this);
        RegisterDragDrop(Handle, _drop);
    }

    protected override void OnHandleDestroyed(EventArgs e) { RevokeDragDrop(Handle); _drop = null; base.OnHandleDestroyed(e); }

    // The place a drop at this point goes to (DropRules.PlaceAt) and the row to highlight.
    private DropRules.DropPlace DropFolder(Point pt, out int row)
    {
        DropRules.DropRow? r = null; int i = RowAt(pt.Y);
        if (i >= 0 && i < _items.Count)
        {
            var it = _items[i];
            var kind = it.IsUp ? DropRules.RowKind.Up : it.IsDir || it.IsDrive ? DropRules.RowKind.Folder : !InZip && !InOnline && Commands.IsZip(it) && RealArchive(it) ? DropRules.RowKind.ArchiveFile : DropRules.RowKind.Other;      // (an archive file is a place files can be dropped on)
            var pointed = kind == DropRules.RowKind.Folder && it.Target != null ? PaneLocation.Of(it.Target) : null;      // (a favorite's folder may be in an archive)
            r = new(kind, kind is DropRules.RowKind.Folder or DropRules.RowKind.ArchiveFile ? PathOf(it) : "", pointed?.Kind == LocationKind.Zip, pointed?.ReadOnly == true);
        }
        var place = DropRules.PlaceAt(new(_path, _loc.Parent, InResults, InZip, InOnline, _loc.Archive is { IsRoot: true }, _loc.ReadOnly), r);
        row = place.Dir == null ? NoDrop : place.OnRow ? i : WholePanel;
        return place;
    }

    // A favorite's zip file takes files only where it is a file of the disk, not online or inside another archive.
    private static bool RealArchive(Entry e) => e.Target is not { } path || !OnlinePath.Is(path) && ZipPath.Split(path) is { IsRoot: true };

    private void SetDropRow(int row) { if (row != _dropRow) { _dropRow = row; Invalidate(); } }

    private void DrawDropMark(Graphics g, Palette p)
    {
        if (_dropRow == NoDrop) return;
        var r = _dropRow == WholePanel ? new Rectangle(Px(3), RowsTop + 1, Width - Px(6), RowsHeight - 2)
            : new Rectangle(Px(6), RowY(_dropRow) + 1, Width - Px(12) - _gutter, _rowH - 2);
        if (_dropRow >= 0) Gfx.FillRound(g, Color.FromArgb(50, p.Accent), r, Px(5));
        Gfx.StrokeRound(g, p.Accent, r, Px(5), Px(2));
    }

    // A drop that Twin does itself, to or from OneDrive: upload local files or move / copy OneDrive items (FileCommands does the work).
    private void DropItems(string dir, string[] files, List<(string Path, bool IsDir)> online, bool move)
    {
        var items = online.Count > 0 ? online.Select(o => new OnlineItem(o.Path, o.IsDir, default)).ToList() : files.Select(OnlineItem.Local).ToList();
        if (items.Count > 0) ItemsDropped?.Invoke(this, dir, items, move);
    }

    // Diagnostics (`--drop x,y,keys,commit file`): runs a drop through the panel's target without the mouse.
    public string DebugDrop(int x, int y, uint keys, bool commit, string[] files)
    {
        var data = ShellDrag.CreateData(files);
        if (data == IntPtr.Zero || _drop == null) return "no data object / target";
        var s = PointToScreen(new Point(x, y)); long pt = (uint)s.X | (long)s.Y << 32;
        uint a = 7, b = 7, c = 7;
        _drop.DragEnter(data, keys | 1, pt, ref a); _drop.DragOver(keys | 1, pt, ref b);
        var folder = _drop.Folder;
        if (commit) _drop.Drop(data, keys, pt, ref c);
        Marshal.Release(data);
        return $"folder={folder} row={_dropRow} enter={a} over={b} drop={(commit ? c : "-")}";
    }

    private sealed class DropTarget(PaneView pane) : ShellDrag.IDropTarget
    {
        private const uint Ctrl = 8, Alt = 32, RightButton = 2, Copy = 1, Move = 2;
        private IntPtr _data;
        private string[] _files = Array.Empty<string>();      // empty for virtual files (e.g. an Outlook attachment)
        private List<(string Path, bool IsDir)> _online = new();      // OneDrive items dragged from a Twin panel
        private DropRules.Dragged _dragged = DropRules.Dragged.Virtual;
        private DropRules.DropPlace _place = DropRules.DropPlace.None;      // under the pointer at the last Update
        private DropRules.Decision _dec = DropRules.Decision.No;
        private bool _own;                                    // Twin does the work itself: to or from OneDrive
        private ShellDrag.IDropTarget? _target;               // the shell's target of Folder
        private ShellDrag.IDropTargetHelper? _image;          // draws the drag image of the source over this window
        private uint _allowed;
        private long _scrolled;
        public string? Folder { get; private set; }

        public int DragEnter(IntPtr data, uint keys, long pt, ref uint effect)
        {
            End();
            if (TextEditor.DraggingText) { effect = 0; return 0; }      // (text of the F3 view moved about: no drop, the view stays)
            pane._of?.CloseFull();      // (a drop goes to what is seen)
            uint allowed = effect; effect = 0;
            try
            {
                Marshal.AddRef(data); _data = data; _allowed = allowed;
                _files = ShellDrag.Files(data);
                _online = OnlineData.ReadItems(data);
                _dragged = new(_files, _online, _online.Count > 0 && _online.All(o => OnlineServices.Of(o.Path).KnownMount(o.Path)));
                effect = Update(keys, pt);
                _image = ShellDrag.CreateImageHelper();
                var p = Pt(pt); _image?.DragEnter(pane.Handle, data, ref p, effect);
            }
            catch { effect = 0; }
            return 0;
        }

        public int DragOver(uint keys, long pt, ref uint effect)
        {
            _allowed = effect;
            if (TextEditor.DraggingText) { effect = 0; return 0; }
            try { effect = Update(keys, pt); var p = Pt(pt); _image?.DragOver(ref p, effect); }
            catch { effect = 0; }
            return 0;
        }

        public int DragLeave()
        {
            try { _image?.DragLeave(); } catch { }
            End();
            return 0;
        }

        public int Drop(IntPtr data, uint keys, long pt, ref uint effect)
        {
            uint allowed = effect; effect = 0;
            var target = _target; var files = _files; var online = _online; var onlineDir = _own ? Folder : null;
            bool here = Folder != null; var zipDir = here && _dec.Who == DropRules.Doer.ArchiveAdd ? Folder : null;
            try
            {
                if (onlineDir != null)
                {
                    uint oe = (uint)DropRules.Decide(_dragged, _place, DropRules.DragKeys.Of(keys), (DragDropEffects)_allowed, pane.InZip).Effect; var op = Pt(pt); _image?.Drop(data, ref op, oe == 0 ? 0 : Copy);
                    if (oe != 0) pane.DropItems(onlineDir, files, online, oe == Move);
                    effect = oe == 0 ? 0 : Copy;      // always "copy" to the source: Twin does the moving itself, after the upload succeeded
                    return 0;
                }
                uint shown = here ? Copy : 0; var p = Pt(pt); _image?.Drop(data, ref p, shown);
                _target = null;      // Drop ends the target's drag: no DragLeave after it
                if (zipDir != null) { pane.ItemsDropped?.Invoke(pane, zipDir, files.Select(OnlineItem.Local).ToList(), false); effect = Copy; }
                else if (target != null) { effect = allowed; if (target.Drop(data, keys, pt, ref effect) != 0) effect = 0; pane.Refresh2(); }
            }
            catch (Exception ex) { effect = 0; pane.ShowMessage(ex.Message); }
            finally { if (target != null) Marshal.ReleaseComObject(target); End(); }
            return 0;
        }

        // Finds the place under the mouse (DropRules), switches the shell target when it changed, returns the effect to show.
        private uint Update(uint keys, long pt)
        {
            var c = pane.PointToClient(new Point((int)pt, (int)(pt >> 32)));
            AutoScroll(c.Y);
            _place = pane.DropFolder(c, out int row);
            var k = DropRules.DragKeys.Of(keys); var allowed = (DragDropEffects)_allowed;
            _own = DropRules.IsOwn(_dragged, _place, k, pane.InZip);
            var dec = _dec = DropRules.Decide(_dragged, _place, k, allowed, pane.InZip);
            if (_own) { LeaveTarget(); Folder = _place.Dir; pane.SetDropRow(dec.Lit ? row : NoDrop); return (uint)dec.Effect; }
            if (dec.Who != DropRules.Doer.Shell) { LeaveTarget(); Folder = dec.Who == DropRules.Doer.ArchiveAdd ? _place.Dir : null; pane.SetDropRow(dec.Lit ? row : NoDrop); return (uint)dec.Effect; }
            var dir = _place.Dir;
            uint effect = _allowed;
            if (dir != Folder)
            {
                LeaveTarget();
                Folder = dir;
                _target = dir == null ? null : ShellDrag.FolderTarget(pane.FindForm()?.Handle ?? pane.Handle, dir);
                if (_target != null && _target.DragEnter(_data, keys, pt, ref effect) != 0) effect = 0;
            }
            else if (_target != null && _target.DragOver(keys, pt, ref effect) != 0) effect = 0;
            if (_target == null) effect = 0;
            pane.SetDropRow(effect == 0 ? NoDrop : row);
            return effect;
        }

        // Near the top / bottom edge the list scrolls (OLE keeps calling DragOver while the mouse rests).
        private void AutoScroll(int y)
        {
            int top = pane.RowsTop, bottom = top + pane.RowsHeight, edge = pane._rowH * 2 / 3;
            int dir = y >= top && y < top + edge ? -1 : y < bottom && y >= bottom - edge ? 1 : 0;
            if (dir == 0) { _scrolled = Environment.TickCount64 + 350; return; }      // short delay before the first step
            if (Environment.TickCount64 < _scrolled) return;
            _scrolled = Environment.TickCount64 + 70;
            pane.Scroll(dir);
        }

        private void LeaveTarget()
        {
            if (_target == null) return;
            try { _target.DragLeave(); } catch { }
            Marshal.ReleaseComObject(_target); _target = null;
        }

        private void End()
        {
            LeaveTarget();
            if (_image != null) { Marshal.ReleaseComObject(_image); _image = null; }
            if (_data != IntPtr.Zero) { Marshal.Release(_data); _data = IntPtr.Zero; }
            _files = Array.Empty<string>(); _online = new(); _dragged = DropRules.Dragged.Virtual; _place = DropRules.DropPlace.None; _dec = DropRules.Decision.No; Folder = null; _own = false; _scrolled = 0;
            pane.SetDropRow(NoDrop);
        }

        private static Point Pt(long pt) => new((int)pt, (int)(pt >> 32));
    }

    [DllImport("ole32.dll")] private static extern int RegisterDragDrop(IntPtr hwnd, ShellDrag.IDropTarget target);
    [DllImport("ole32.dll")] private static extern int RevokeDragDrop(IntPtr hwnd);
}
