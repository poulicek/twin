using System.Drawing.Drawing2D;
using System.IO.Enumeration;
using System.Text;
using System.Text.RegularExpressions;

namespace Twin;

internal enum Cloud { None, Online, Local, Pinned }
internal enum ContextKind { Quick, Full, Directory }

internal sealed class Entry
{
    public string Name = "", Stem = "", Ext = "";
    public bool IsDir, IsUp, IsDrive, Hidden;
    public long Size = -1;
    public long DirSize = -1;
    public DateTime Time;
    public FileAttributes Attr;
    public bool Sel;
    public bool IsNew;      // placeholder row while a new folder is being named
    public string? Folder;  // search results: folder of the item relative to the search root ("" = directly in it)
}

// One file panel, drawn as a rounded Win 11 style card: address row (back / forward, the folder icon as places button,
// breadcrumbs, copy-path button), column header, virtual owner-drawn rows (rounded highlight, OneDrive badges), scrollbar, status line.
// Everything is custom drawn on a double-buffered control, so large folders scroll without per-item controls.
internal sealed partial class PaneView : Control
{
    public event Action<PaneView>? Activated;
    public event Action<PaneView>? Navigated;
    public event Action<PaneView, Point>? PlacesRequested;
    public event Action<PaneView, Point, ContextKind>? ContextRequested;

    private List<Entry> _items = new();
    private string _path = "";
    private int _cursor, _top;
    private bool _loaded, _inCloud;
    private bool _loadError;      // the last listing failed (see StartOnline)
    private IDisposable? _loadBusy;      // indicator of the listing in progress (ended as soon as another navigation starts)
    private int _gen;
    private long _free = -1;
    private readonly Stack<string> _back = new(), _fwd = new();
    private double _fwdT;                                              // 0..1: how far the forward button has slid in
    private readonly System.Windows.Forms.Timer _fwdTimer = new() { Interval = 15 };
    private void SyncFwd()
    {
        if (!IsHandleCreated) { _fwdT = _fwd.Count > 0 ? 1 : 0; return; }
        if (!_fwdTimer.Enabled) _fwdTimer.Start();
    }
    private void FwdTick()
    {
        double target = _fwd.Count > 0 ? 1 : 0;
        _fwdT = target > _fwdT ? Math.Min(target, _fwdT + 0.16) : Math.Max(target, _fwdT - 0.16);
        if (_fwdT == target) _fwdTimer.Stop();
        Relayout(); Invalidate(new Rectangle(0, 0, Width, _barH));
    }
    private readonly Dictionary<string, string> _lastFocus = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _prevSel = new(StringComparer.OrdinalIgnoreCase);
    private Regex? _filter;
    private string _filterText = "";

    public string SortKey { get; set; } = "name";
    public bool SortDesc { get; set; }
    public bool ShowHidden { get; set; } = true;
    public string Path => _path;
    public IReadOnlyList<Entry> Items => _items;
    public Entry? Current => _cursor >= 0 && _cursor < _items.Count ? _items[_cursor] : null;
    public bool Editing => _edit.Visible || _sbox.Focused;
    public bool QuickActive => _qs.Length > 0;
    public bool ContextOnItem { get; private set; }
    public string FilterText => _filterText;
    public bool InCloud => _inCloud;
    // inside a .zip archive: (archive file, folder inside it with '/' separators)
    public (string Zip, string Inner)? ZipInfo => ZipPath.Split(_path);
    public bool InZip => ZipInfo != null;
    public bool InOnline => OnlineDrive.Is(_path);                // a folder of the online OneDrive (onedrive:\...)

    private Font _font = null!, _small = null!, _icons = null!, _iconsSmall = null!;
    private int _rowH, _hdrH, _barH, _statH, _icon, _btn, _radius;
    private bool _statusShown;
    private int _xPath, _wPath;                         // search results: relative folder of each hit, in its own column when there is room
    private int _xStatus, _wStatus, _xNameEnd;      // OneDrive status column: right of Ext, the name ends where Ext starts
    private int _xExt, _xSize, _xBytes, _xDate, _xTime, _xAttr, _wExt, _wSize, _wBytes, _wDate, _wTime, _wAttr, _gutter;
    private Rectangle _rBack, _rFwd, _rPlaces, _rAddr, _rCopy;
    private readonly Rectangle[] _rOpt = new Rectangle[3];      // search mode: option toggles (subfolders, contents, exact)
    private bool _hoverAddr;
    private string _hoverHdr = "";                                     // title of the hovered column header ("" none)
    private int _hoverIcon;                                           // 0 none, 1 copy path, 4 search options, 6 close search
    public Func<Keys, bool>? Intercept;                               // lets the main window grab keys first (Ctrl card navigation)
    public event Action<PaneView>? FavoriteToggled;
    public event Action<PaneView, string>? OnlineLinkEntered;      // a OneDrive sharing link was typed in the address bar
    public Func<string, bool>? IsFavorite, IsHomePath;
    private readonly TextBox _edit = new() { Visible = false, BorderStyle = BorderStyle.None };
    private bool _renaming;
    private Rectangle _editBox;
    private string _qs = "";
    private string _msg = "";
    private readonly System.Windows.Forms.Timer _msgTimer = new() { Interval = 4000 };
    private readonly System.Windows.Forms.Timer _watchTimer = new() { Interval = 400 };
    private FileSystemWatcher? _watcher;
    private readonly List<(Rectangle R, string Path)> _crumbs = new();
    private int _hoverCrumb = -1, _hoverBtn = -1;
    private bool _dragThumb, _hoverThumb;
    private int _dragY, _dragTop;
    private Point _dragFrom; private string? _dragItem;      // left button went down on a row: dragging the files out of the window starts after a few pixels
    private readonly List<(string Dir, string Name)> _pending = new();

    public PaneView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        Metrics();
        Controls.Add(_edit);
        InitSearch();
        _fwdTimer.Tick += (_, _) => FwdTick();
        InitRename();
        InitTips();
        _edit.KeyDown += EditKey;
        _edit.LostFocus += (_, _) => { if (_edit.Visible && !_closing) CancelEdit(false); };
        _msgTimer.Tick += (_, _) => { _msgTimer.Stop(); _msg = ""; Invalidate(); };
        _watchTimer.Tick += (_, _) => { _watchTimer.Stop(); if (!_edit.Visible) Refresh2(); };
        ShellIcons.Loaded += () => { if (IsHandleCreated) Invalidate(); };
        Theme.Changed += () => { ApplyEditTheme(); Invalidate(); };
    }

    // ---- metrics ------------------------------------------------------------------------------------------------
    private int Px(float v) => (int)Math.Round(v * DeviceDpi / 96f);

    // Fonts are replaced, never disposed: the inline editor may still hold the old one (a disposed font made its handle creation throw).
    private void Metrics()
    {
        float s = DeviceDpi / 96f;
        _font = Ui.Font(13f * s); _small = Ui.Font(12f * s); _icons = Ui.IconFont(14f * s); _iconsSmall = Ui.IconFont(10f * s);
        _rowH = Px(26); _hdrH = Px(28); _barH = Px(46); _statH = Px(28); _icon = Px(16); _btn = Px(30); _radius = Px(8);
        _wStatus = Px(56); _wExt = Px(56); _wSize = Px(74); _wBytes = Px(92); _wDate = Px(96); _wTime = Px(52); _wAttr = Px(46);
        ApplyEditTheme();
    }

    private void ApplyEditTheme()
    {
        var p = Theme.P;
        _edit.Font = _font;
        _edit.BackColor = p.Field;
        _edit.ForeColor = p.Text;
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Metrics(); Relayout(); RegisterDrop(); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); Metrics(); Relayout(); Invalidate(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); EnsureVisible(); }

    // Column visibility (shared by both panels, chosen from the header's context menu); narrow panels drop columns on their own.
    public bool ColStatus = true;
    public bool ColExt = true, ColSize = true, ColBytes, ColDate = true, ColTime = true, ColAttr;
    public event Action<PaneView, Point>? ColumnsRequested;
    public void ApplyColumns() { Relayout(); Invalidate(); }
    // Columns drop out from the right (Attr, Time, Date, Bytes, [Path in results], Size, Status, Ext) until the name keeps at least MinName.
    [Flags] private enum Cols { Ext = 1, Status = 2, Size = 4, Bytes = 8, Date = 16, Time = 32, Attr = 64, Path = 128 }
    private Cols _cols;
    private bool ShowAttr => (_cols & Cols.Attr) != 0;
    private bool ShowTime => (_cols & Cols.Time) != 0;
    private bool ShowDate => (_cols & Cols.Date) != 0;
    private bool ShowSize => (_cols & Cols.Size) != 0;          // friendly size (KB / MB)
    private bool ShowBytes => (_cols & Cols.Bytes) != 0;        // exact byte count
    // a vertical scrollbar takes its own strip instead of covering the right end of the rows
    private int Gutter => _items.Count > VisRows ? Px(12) : 0;
    private bool ShowExt => (_cols & Cols.Ext) != 0;
    private bool ShowStatus => (_cols & Cols.Status) != 0;
    private bool ShowPath => (_cols & Cols.Path) != 0;

    private Cols WantedCols()
    {
        bool results = _search && _sShowing;
        var want = (ColExt && !results ? Cols.Ext : 0) | (results ? Cols.Path : 0) | (ColStatus && _inCloud && !(_search && _sShowing) ? Cols.Status : 0) | (ColSize ? Cols.Size : 0)
            | (ColBytes ? Cols.Bytes : 0) | (ColDate ? Cols.Date : 0) | (ColTime ? Cols.Time : 0) | (ColAttr ? Cols.Attr : 0);
        int room = Width - Px(20) - Gutter - Px(26) - Px(260);
        var order = new (Cols c, int w)[] { (Cols.Ext, _wExt), (Cols.Status, _wStatus), (Cols.Size, _wSize), (Cols.Path, Px(150)), (Cols.Bytes, _wBytes), (Cols.Date, _wDate), (Cols.Time, _wTime), (Cols.Attr, _wAttr) };
        int used = 0; var res = (Cols)0;
        foreach (var (c, w) in order)
        {
            if ((want & c) == 0) continue;
            if (used + w > room) break;                         // this one and everything right of it are hidden
            used += w; res |= c;
        }
        if ((res & Cols.Path) != 0) _wPath = Math.Min(Px(380), Px(150) + room - used);      // the folder column also takes what the others leave over
        return res;
    }

    private void Relayout()
    {
        _gutter = Gutter; _cols = WantedCols();
        int x = Width - Px(20) - _gutter;
        _xAttr = ShowAttr ? x - _wAttr : x; if (ShowAttr) x = _xAttr;
        _xTime = ShowTime ? x - _wTime : x; if (ShowTime) x = _xTime;
        _xDate = ShowDate ? x - _wDate : x; if (ShowDate) x = _xDate;
        _xBytes = ShowBytes ? x - _wBytes : x; if (ShowBytes) x = _xBytes;
        _xSize = ShowSize ? x - _wSize : x; if (ShowSize) x = _xSize;
        _statusShown = ShowStatus; _xStatus = _statusShown ? x - _wStatus : x; if (_statusShown) x = _xStatus;
        _xPath = ShowPath ? x - _wPath : x; if (ShowPath) x = _xPath;
        _xExt = ShowExt ? x - _wExt : x; _xNameEnd = _xExt;
        int by = (_barH - _btn) / 2, bx = Px(8);
        _rBack = new Rectangle(bx, by, _btn, _btn);
        _rFwd = new Rectangle(bx + _btn + Px(2), by, _btn, _btn);
        int ax = _rFwd.X + (int)Math.Round(_btn * _fwdT) + Px(6);      // the address bar slides as the forward button appears / disappears
        _rAddr = new Rectangle(ax, by, Math.Max(Px(40), Width - ax - Px(8)), _btn);
        _rPlaces = new Rectangle(_rAddr.X + Px(3), _rAddr.Y + Px(3), _icon + Px(12), _rAddr.Height - Px(6));     // the folder icon doubles as the places button
        _rCopy = new Rectangle(_rAddr.Right - Px(30), _rAddr.Y, Px(28), _rAddr.Height);      // copy-path button, hover only
        for (int i = 0; i < 3; i++) _rOpt[i] = new Rectangle(_rCopy.X - Px(28) * (3 - i), _rCopy.Y, Px(28), _rCopy.Height);      // left of the close button
        PlaceSearchBox();
    }

    private int RowsTop => _barH + _hdrH;
    private int RowsHeight => Math.Max(0, Height - RowsTop - _statH);
    private int VisRows => Math.Max(1, RowsHeight / _rowH);

    // ---- focus / activation -------------------------------------------------------------------------------------
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Activated?.Invoke(this); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    private bool Active => ContainsFocus;

    public void ShowMessage(string m) { _msg = m; _msgTimer.Stop(); _msgTimer.Start(); Invalidate(); }

    // ---- navigation / loading -----------------------------------------------------------------------------------
    public void Navigate(string path, string? focus = null, bool push = true)
    {
        if (path.Length > 0 && path[0] == SearchMark) { RestoreSearch(path); return; }
        _backMark = push ? SnapshotSearch() : null;      // leaving search results: Back returns to them
        EndSearch(false); _ = LoadAsync(path, focus, push, false);
    }
    // reload, then rename the new item inline (copy-paste into the same folder, F5 with one panel)
    public void RefreshThenRename(string name) { RenameWhenLoaded(name); Refresh2(); }
    public void Refresh2() { if (_search && _sShowing) { PruneSearch(); return; } _ = LoadAsync(_path, Current?.Name, false, true); }

    public void SetFilter(string mask)
    {
        _filterText = mask.Trim();
        _filter = _filterText.Length == 0 || _filterText == "*" || _filterText == "*.*" ? null : MaskRegex(_filterText);
        if (_filter == null) _filterText = "";
        Refresh2();
    }

    public IEnumerable<string> History()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { _path };
        foreach (var p in _back) if (p.Length > 0 && p[0] != SearchMark && seen.Add(p)) yield return p;
    }

    private async Task LoadAsync(string path, string? focus, bool push, bool keepSel)
    {
        int gen = ++_gen;
        CancelEdit(false);
        _loadError = false;
        _loadBusy?.Dispose();      // a newer navigation ends the indicator of the one it replaces at once (the old request is only abandoned, its answer is dropped)
        _loadBusy = OnlineDrive.Is(path) ? Busy("Loading from OneDrive Online…") : null;
        try
        {
            bool hidden = ShowHidden; var flt = _filter;
            var (list, free) = await Task.Run(() => Read(path, hidden, flt));
            if (gen != _gen || IsDisposed) return;
            Apply(path, list, free, focus, push, keepSel);
        }
        catch (Exception ex) when (gen == _gen && !IsDisposed)
        {
            if (!_loaded)
            {
                var up = Parent2(path);
                _loaded = true;                       // avoid a fallback loop; "" (This PC) cannot fail
                if (up != null) _ = LoadAsync(up, null, false, false);
                return;
            }
            _loadError = true; ShowMessage(ex.Message);
        }
        catch { }      // the listing of a navigation that was replaced meanwhile failed: nobody waits for it
        finally { if (gen == _gen) { _loadBusy?.Dispose(); _loadBusy = null; } }
    }

    private static (List<Entry>, long) Read(string path, bool showHidden, Regex? filter)
    {
        var list = new List<Entry>(256);
        if (ZipPath.Split(path) is { } zp) return (ZipOps.Read(zp.Zip, zp.Inner, filter), -1);
        if (OnlineDrive.Is(path)) return (OnlineDrive.Read(path, filter), -1);
        if (path.Length == 0)
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                var e = new Entry { IsDir = true, IsDrive = true, Name = d.Name, Ext = "" };
                try
                {
                    if (d.IsReady) { e.Stem = d.Name + "  " + d.VolumeLabel; e.Size = d.TotalSize; }
                    else e.Stem = d.Name;
                }
                catch { e.Stem = d.Name; }
                list.Add(e);
            }
            return (list, -1);
        }
        var opt = new EnumerationOptions
        {
            IgnoreInaccessible = false, RecurseSubdirectories = false, ReturnSpecialDirectories = false,
            AttributesToSkip = showHidden ? 0 : (FileAttributes.Hidden | FileAttributes.System),
        };
        foreach (var e in new FileSystemEnumerable<Entry>(path, static (ref FileSystemEntry fe) => Make(ref fe), opt))
            if (filter == null || e.IsDir || filter.IsMatch(e.Name)) list.Add(e);
        long free = -1;
        try { var root = System.IO.Path.GetPathRoot(path); if (!string.IsNullOrEmpty(root)) free = new DriveInfo(root).AvailableFreeSpace; } catch { }
        return (list, free);
    }

    private static Entry Make(ref FileSystemEntry fe)
    {
        var name = fe.FileName.ToString();
        bool dir = fe.IsDirectory;
        var e = new Entry { Name = name, IsDir = dir, Attr = fe.Attributes, Hidden = (fe.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0, Time = fe.LastWriteTimeUtc.LocalDateTime };
        if (dir) e.Stem = name;
        else
        {
            e.Size = fe.Length;
            int i = name.LastIndexOf('.');
            if (i > 0 && i < name.Length - 1) { e.Stem = name[..i]; e.Ext = name[(i + 1)..]; } else e.Stem = name;
        }
        return e;
    }

    private void Apply(string path, List<Entry> list, long free, string? focus, bool push, bool keepSel)
    {
        bool same = string.Equals(path, _path, StringComparison.OrdinalIgnoreCase) && _loaded;
        string? curName = Current?.Name;
        HashSet<string>? sel = same && keepSel ? _items.Where(x => x.Sel).Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
        if (!same && _loaded)
        {
            if (curName != null) _lastFocus[_path] = curName;
            if (push) { _back.Push(_backMark ?? _path); _fwd.Clear(); }
        }
        _backMark = null;
        _dirGen++;
        if (path.Length > 0 && !OnlineDrive.IsOnlineRoot(path)) list.Insert(0, new Entry { IsUp = true, IsDir = true, Name = "..", Stem = ".." });
        if (sel != null) foreach (var e in list) if (sel.Contains(e.Name)) e.Sel = true;
        _items = list;
        _path = path; _free = free; _loaded = true; _qs = "";
        _inCloud = path.Length > 0 && Places.IsCloud(path);
        Sort();
        string? want = focus ?? (same ? curName : _lastFocus.GetValueOrDefault(path));
        int idx = want == null ? 0 : _items.FindIndex(x => string.Equals(x.Name, want, StringComparison.OrdinalIgnoreCase));
        _cursor = idx >= 0 ? idx : (same ? Math.Min(_cursor, _items.Count - 1) : 0);
        if (_pending.Count > 0)
        {
            foreach (var pd in _pending.Where(x => string.Equals(x.Dir, path, StringComparison.OrdinalIgnoreCase)))
            {
                var it = _items.FirstOrDefault(x => string.Equals(x.Name, pd.Name, StringComparison.OrdinalIgnoreCase));
                if (it != null && !it.IsUp) it.Sel = true;
            }
            _pending.Clear();
        }
        if (!same) _top = Math.Max(0, _cursor - VisRows / 2);
        EnsureVisible();
        Watch(path);
        SyncFwd();
        Invalidate();
        Navigated?.Invoke(this);
        if (_renameAfter != null)
        {
            var rn = _renameAfter; _renameAfter = null;
            if (_items.FindIndex(x => string.Equals(x.Name, rn, StringComparison.OrdinalIgnoreCase)) is var ri and >= 0 && IsHandleCreated)
            { _cursor = ri; EnsureVisible(); BeginInvoke(() => { if (Current?.Name == rn) BeginRename(false); }); }
        }
    }

    private void Watch(string path)
    {
        _watcher?.Dispose(); _watcher = null;
        if (path.Length == 0 || ZipPath.Split(path) != null || OnlineDrive.Is(path)) return;
        try
        {
            _watcher = new FileSystemWatcher(path)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite | NotifyFilters.Attributes,
                IncludeSubdirectories = false, EnableRaisingEvents = true,
            };
            void Kick(object? s, EventArgs a) { if (IsHandleCreated) BeginInvoke(() => { if (!_watchTimer.Enabled) _watchTimer.Start(); }); }
            _watcher.Created += Kick; _watcher.Deleted += Kick; _watcher.Changed += Kick; _watcher.Renamed += Kick;
        }
        catch { _watcher = null; }
    }

    public static string? Parent2(string p)
    {
        if (p.Length == 0) return null;
        if (OnlineDrive.Is(p)) return OnlineDrive.IsOnlineRoot(p) ? null : OnlineDrive.Parent(p);
        var d = System.IO.Path.GetDirectoryName(p.TrimEnd('\\'));
        return d ?? "";
    }

    public void GoUp()
    {
        var up = Parent2(_path);
        if (up == null) return;
        string leaf = up.Length == 0 ? _path : System.IO.Path.GetFileName(_path.TrimEnd('\\'));
        Navigate(up, leaf);
    }

    public void GoRoot()
    {
        if (OnlineDrive.Is(_path)) { var m = OnlineDrive.Split(_path).Mount; Navigate(m == null ? OnlineDrive.Root : OnlineDrive.Scheme + "\\" + OnlineDrive.SharedMark + m); return; }
        var root = System.IO.Path.GetPathRoot(_path); if (!string.IsNullOrEmpty(root)) Navigate(root); }
    public event Action<PaneView, Point, bool>? HistoryRequested;     // (pane, screen point, back?)
    // nearest first, each folder once (and not the current one); Index = position in the raw stack for GoHistory
    public List<(string Path, int Index)> HistoryList(bool back)
    {
        var res = new List<(string, int)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { _path };
        int i = 0;
        foreach (var p in (back ? _back : _fwd)) { if (seen.Add(p)) res.Add((p, i)); i++; }
        return res;
    }

    // Jump to the n-th entry (0 = nearest) of the back or forward list, keeping both stacks consistent.
    public void GoHistory(bool back, int n)
    {
        var from = back ? _back : _fwd; var to = back ? _fwd : _back;
        if (n < 0 || n >= from.Count) return;
        to.Push(_path);
        for (int i = 0; i < n; i++) to.Push(from.Pop());
        Navigate(from.Pop(), null, false);
    }

    public void GoBack() { if (_back.Count > 0) { _fwd.Push(_path); Navigate(_back.Pop(), null, false); } }
    public void GoForward() { if (_fwd.Count > 0) { _back.Push(_path); Navigate(_fwd.Pop(), null, false); } }

    public string PathOf(Entry e) => e.IsDrive ? e.Name : e.Folder != null ? System.IO.Path.Combine(_path, e.Folder, e.Name) : System.IO.Path.Combine(_path, e.Name);

    public void Open(Entry? e)
    {
        if (e == null) return;
        if (e.IsUp) { GoUp(); return; }
        var full = PathOf(e);
        if (e.IsDir) { Navigate(full, ".."); return; }
        if (InOnline) { OpenOnline(full, e.Name); return; }
        if (!InZip && e.Ext.Equals("zip", StringComparison.OrdinalIgnoreCase)) { Navigate(full, ".."); return; }
        if (ZipInfo is { } zi)
        {
            try { var tmp = ZipOps.ExtractToTemp(zi.Zip, zi.Inner.Length == 0 ? e.Name : zi.Inner + "/" + e.Name); Native.Open(tmp, System.IO.Path.GetDirectoryName(tmp)!); }
            catch (Exception ex) { ShowMessage(ex.Message); }
            return;
        }
        try { Native.Open(full, _path); }
        catch (Exception ex) { ShowMessage(ex.Message); }
    }

    // Enter on an online file: download a temporary copy and open it with its program (changes are not uploaded)
    private async void OpenOnline(string full, string name)
    {
        using var busy = Busy("Downloading " + name + "…");
        try { var tmp = await Task.Run(() => OnlineDrive.DownloadToTemp(full)); Native.Open(tmp, System.IO.Path.GetDirectoryName(tmp)!); }
        catch (Exception ex) { ShowMessage(ex.Message); }
    }

    // Find files / Ctrl+Shift+arrow: put the cursor on a file (going to its folder first) and set its selection mark.
    public void Locate(string full, bool select)
    {
        var dir = System.IO.Path.GetDirectoryName(full); var name = System.IO.Path.GetFileName(full);
        if (dir == null) return;
        if (_loaded && string.Equals(dir, _path, StringComparison.OrdinalIgnoreCase)) { SelectByName(name, select); return; }
        if (select) _pending.Add((dir, name));
        Navigate(dir, name);
    }

    private void SelectByName(string name, bool select)
    {
        int i = _items.FindIndex(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        if (i < 0) { ShowMessage("Not in the list (hidden or changed): " + name); return; }
        _cursor = i; _qs = "";
        if (!_items[i].IsUp && !_items[i].IsDrive) _items[i].Sel = select;
        EnsureVisible(); Invalidate();
    }

    // ---- sorting ------------------------------------------------------------------------------------------------
    public void SetSort(string key, bool toggle)
    {
        if (toggle && SortKey == key) SortDesc = !SortDesc;
        else { SortKey = key; SortDesc = false; }
        var cur = Current?.Name;
        Sort();
        if (cur != null) { int i = _items.FindIndex(x => x.Name == cur); if (i >= 0) _cursor = i; }
        EnsureVisible(); Invalidate(); Navigated?.Invoke(this);
    }

    private void Sort()
    {
        var cmp = StringComparer.CurrentCultureIgnoreCase;
        int Cmp(Entry a, Entry b)
        {
            if (a.IsUp != b.IsUp) return a.IsUp ? -1 : 1;
            if (a.IsDir != b.IsDir) return a.IsDir ? -1 : 1;
            int r = 0;
            switch (SortKey)
            {
                case "ext": if (!a.IsDir) r = cmp.Compare(a.Ext, b.Ext); break;
                case "size": if (!a.IsDir || a.IsDrive) r = a.Size.CompareTo(b.Size); break;
                case "date": r = a.Time.CompareTo(b.Time); break;
            }
            if (SortDesc) r = -r;
            return r != 0 ? r : NameCmp(a, b) * (SortDesc && SortKey == "name" ? -1 : 1);
        }
        // names that start with the same text: the shorter one first ("report.txt" before "report copy.txt"), otherwise normal culture order
        int NameCmp(Entry a, Entry b)
        {
            string x = a.IsDir ? a.Name : a.Stem, y = b.IsDir ? b.Name : b.Stem;
            if (x.Length != y.Length)
            {
                var (s, l) = x.Length < y.Length ? (x, y) : (y, x);
                if (l.StartsWith(s, StringComparison.CurrentCultureIgnoreCase)) return x.Length < y.Length ? -1 : 1;
            }
            int c = cmp.Compare(x, y);
            return c != 0 ? c : cmp.Compare(a.Name, b.Name);
        }
        if (_search && _sShowing && SortKey == "name") { _items.Sort(SearchCmp); return; }
        _items.Sort(Cmp);
    }

    // ---- selection ----------------------------------------------------------------------------------------------
    public List<Entry> Targets()
    {
        var sel = _items.Where(x => x.Sel).ToList();
        if (sel.Count > 0) return sel;
        var c = Current;
        return c != null && !c.IsUp && !c.IsDrive ? new List<Entry> { c } : new List<Entry>();
    }

    private static bool Selectable(Entry e) => !e.IsUp && !e.IsDrive;

    public void ClearSelection()
    {
        var names = _items.Where(x => x.Sel).Select(x => x.Name).ToList();
        if (names.Count > 0) _prevSel = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var e in _items) e.Sel = false;
        Invalidate();
    }

    public void RestoreSelection()
    {
        foreach (var e in _items) if (_prevSel.Contains(e.Name) && Selectable(e)) e.Sel = true;
        Invalidate();
    }

    public void MarkWhere(Func<Entry, bool> pred)
    {
        foreach (var e in _items) if (Selectable(e) && !e.IsDir) e.Sel = pred(e);
        Invalidate();
    }

    private void Toggle(Entry e) { if (Selectable(e)) e.Sel = !e.Sel; }

    private static Regex MaskRegex(string mask)
    {
        var parts = mask.Split(new[] { ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(m => "^" + Regex.Escape(m).Replace("\\*", ".*").Replace("\\?", ".") + "$");
        return new Regex(string.Join("|", parts), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private void SelectByMask(bool select)
    {
        var f = FindForm();
        var m = DarkDialog.Prompt(f!, select ? "Select" : "Deselect", select ? "Select files matching (e.g. *.txt):" : "Deselect files matching:", "*.*");
        if (string.IsNullOrWhiteSpace(m)) return;
        var rx = MaskRegex(m);
        foreach (var e in _items) if (Selectable(e) && !e.IsDir && rx.IsMatch(e.Name)) e.Sel = select;
        Invalidate();
    }

    private void SelectSame(bool select, bool nameOnly)
    {
        if (Current is not { } c || !Selectable(c) || c.IsDir) return;
        foreach (var e in _items)
            if (Selectable(e) && !e.IsDir && (nameOnly ? string.Equals(e.Stem, c.Stem, StringComparison.OrdinalIgnoreCase) : string.Equals(e.Ext, c.Ext, StringComparison.OrdinalIgnoreCase)))
                e.Sel = select;
        Invalidate();
    }

    public void SelectAllItems(bool select) { foreach (var e in _items) if (Selectable(e)) e.Sel = select; Invalidate(); }
    private void InvertAll() { foreach (var e in _items) if (Selectable(e)) e.Sel = !e.Sel; Invalidate(); }

    private (long Size, int Files, int Dirs) Summary(bool selOnly)
    {
        long size = 0; int files = 0, dirs = 0;
        foreach (var e in _items)
        {
            if (e.IsUp || e.IsDrive || (selOnly && !e.Sel)) continue;
            if (e.IsDir) { dirs++; if (e.DirSize >= 0) size += e.DirSize; } else { files++; size += e.Size; }
        }
        return (size, files, dirs);
    }

    public async void CalcDirSize(Entry e)
    {
        if (!e.IsDir || e.IsUp || e.IsDrive || InOnline) return;
        var full = PathOf(e);
        e.DirSize = 0; Invalidate();
        long total = await Task.Run(() =>
        {
            long t = 0;
            try
            {
                var o = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
                foreach (var l in new FileSystemEnumerable<long>(full, static (ref FileSystemEntry fe) => fe.IsDirectory ? 0 : fe.Length, o)) t += l;
            }
            catch { }
            return t;
        });
        e.DirSize = total; Invalidate();
    }

    public void CalcDirSizes(bool selectedOnly)
    {
        if (InZip || InOnline) return;
        foreach (var e in _items) if (e.IsDir && Selectable(e) && (!selectedOnly || e.Sel)) CalcDirSize(e);
    }

    // ---- cloud (OneDrive / Files On-Demand) ------------------------------------------------------------------------
    private const int RecallOnOpen = 0x40000, Pinned = 0x80000, RecallOnData = 0x400000;

    // Folders carry no usable "online only" flag (the reparse flag is hidden from us): scan the first level in the background. Any file that must be downloaded = online,
    // otherwise on this device. The result is cached per listing (stale values stay on screen until the rescan is done).
    private readonly Dictionary<string, (Cloud C, int Gen)> _dirCloud = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _dirCloudBusy = new(StringComparer.OrdinalIgnoreCase);
    private int _dirGen;

    private Cloud DirCloud(Entry e)
    {
        var full = PathOf(e);
        bool have = _dirCloud.TryGetValue(full, out var v);
        if ((!have || v.Gen != _dirGen) && _dirCloudBusy.Add(full))
        {
            int gen = _dirGen;
            Task.Run(() =>
            {
                Cloud c = Cloud.Local;
                try
                {
                    var opt = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false, AttributesToSkip = 0, ReturnSpecialDirectories = false };
                    foreach (var a in new FileSystemEnumerable<int>(full, (ref FileSystemEntry fe) => (int)fe.Attributes, opt))
                        if ((a & 0x10) == 0 && (a & (RecallOnData | RecallOnOpen)) != 0) { c = Cloud.Online; break; }
                }
                catch { }
                BeginInvoke(() => { _dirCloudBusy.Remove(full); if (_dirCloud.TryGetValue(full, out var o) && o.C == c) _dirCloud[full] = (c, gen); else { _dirCloud[full] = (c, gen); Invalidate(); } });
            });
        }
        return have ? v.C : Cloud.None;
    }

    public Cloud CloudOf(Entry e)
    {
        if (e.IsUp || e.IsDrive) return Cloud.None;
        int a = (int)e.Attr;
        if ((a & (RecallOnData | RecallOnOpen)) != 0) return Cloud.Online;
        if ((a & Pinned) != 0) return Cloud.Pinned;
        if (!_inCloud) return Cloud.None;
        return e.IsDir ? DirCloud(e) : Cloud.Local;
    }

    public static string CloudText(Cloud c) => c switch
    {
        Cloud.Online => "Available online only",
        Cloud.Local => "Available on this device",
        Cloud.Pinned => "Always on this device",
        _ => "",
    };

    // ---- cursor -------------------------------------------------------------------------------------------------
    private void MoveTo(int i)
    {
        if (_items.Count == 0) return;
        _cursor = Math.Clamp(i, 0, _items.Count - 1);
        _qs = "";
        EnsureVisible(); Invalidate();
    }

    // Shift+arrows / Home / End / PgUp / PgDn: select (or unselect, if the focused item is already selected) the items passed over.
    private void ShiftMove(int target, bool inclusive)
    {
        if (_items.Count == 0) return;
        int a = _cursor; target = Math.Clamp(target, 0, _items.Count - 1);
        bool mode = !_items[a].Sel;
        int lo = Math.Min(a, target), hi = Math.Max(a, target);
        for (int i = lo; i <= hi; i++)
        {
            if (!inclusive && i == target && target != a) continue;
            if (Selectable(_items[i])) _items[i].Sel = mode;
        }
        MoveTo(target);
    }

    private void GoSelected(int dir, bool end)
    {
        int n = _items.Count; if (n == 0) return;
        if (end) { int i = dir > 0 ? _items.FindLastIndex(x => x.Sel) : _items.FindIndex(x => x.Sel); if (i >= 0) MoveTo(i); return; }
        for (int i = _cursor + dir; i >= 0 && i < n; i += dir) if (_items[i].Sel) { MoveTo(i); return; }
    }

    private void EnsureVisible()
    {
        int vis = VisRows;
        if (_cursor < _top) _top = _cursor;
        else if (_cursor >= _top + vis) _top = _cursor - vis + 1;
        _top = Math.Clamp(_top, 0, Math.Max(0, _items.Count - vis));
    }

    private void Scroll(int rows)
    {
        _top = Math.Clamp(_top + rows, 0, Math.Max(0, _items.Count - VisRows));
        Invalidate();
    }

    // ---- keyboard -----------------------------------------------------------------------------------------------
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_edit.Visible || _sbox.Focused) return base.ProcessCmdKey(ref msg, keyData);
        if (Intercept?.Invoke(keyData) == true) return true;
        if (HandleKey(keyData)) return true;
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private bool HandleKey(Keys keyData)
    {
        var k = keyData & Keys.KeyCode;
        bool ctrl = (keyData & Keys.Control) != 0, shift = (keyData & Keys.Shift) != 0, alt = (keyData & Keys.Alt) != 0;
        if (k == Keys.Escape && !ctrl && !alt && !shift && _qs.Length == 0 && _items.Any(x => x.Sel)) { ClearSelection(); return true; }      // Esc: deselect first
        if (_search)
        {
            if (k == Keys.Escape && !ctrl && !alt) { EndSearch(true); return true; }
            if (k == Keys.Enter && !alt && !shift) { if (ctrl) RevealCurrent(); else Open(Current); return true; }
            if (k == Keys.Back && !ctrl && !alt && !shift)
            {
                if (_sbox.Text.Length == 0) EndSearch(true);
                else { _sbox.Focus(); _sbox.Text = _sbox.Text[..^1]; _sbox.SelectionStart = _sbox.Text.Length; }
                return true;
            }
        }
        if (k == Keys.Escape && _qs.Length > 0) { _qs = ""; Invalidate(); return true; }
        // type-ahead that found nothing + Enter: carry the phrase over to a real search in this folder
        if (k == Keys.Enter && !ctrl && !alt && !shift && _qs.Length > 0 && !InZip && _path.Length > 0 && !_search
            && !_items.Any(x => !x.IsUp && x.Name.StartsWith(_qs, StringComparison.CurrentCultureIgnoreCase)))
        { var q = _qs; _qs = ""; BeginSearch(q); return true; }
        if (k == Keys.Back && _qs.Length > 0 && !ctrl && !alt && !shift) { _qs = _qs[..^1]; QuickFind(); return true; }
        if (k == Keys.Space && _qs.Length > 0 && !ctrl && !alt) return false;   // goes to KeyPress

        if (!ctrl && !alt)
        {
            switch (k)
            {
                case Keys.Up: if (shift) ShiftMove(_cursor - 1, false); else MoveTo(_cursor - 1); return true;
                case Keys.Down: if (shift) ShiftMove(_cursor + 1, false); else MoveTo(_cursor + 1); return true;
                case Keys.PageUp: if (shift) ShiftMove(_cursor - VisRows + 1, false); else MoveTo(_cursor - VisRows + 1); return true;
                case Keys.PageDown: if (shift) ShiftMove(_cursor + VisRows - 1, false); else MoveTo(_cursor + VisRows - 1); return true;
                case Keys.Home: if (shift) ShiftMove(0, true); else MoveTo(0); return true;
                case Keys.End: if (shift) ShiftMove(_items.Count - 1, true); else MoveTo(_items.Count - 1); return true;
                case Keys.Left: case Keys.Right: return true;
                case Keys.Enter: if (!shift) { Open(Current); return true; } break;
                case Keys.Back: if (shift) GoRoot(); else GoUp(); return true;
                case Keys.Insert: if (!shift && Current is { } c) { Toggle(c); MoveTo(_cursor + 1); return true; } break;
                case Keys.Space:
                    if (!shift && Current is { } s) { if (s.IsDir && Selectable(s)) CalcDirSize(s); Toggle(s); MoveTo(_cursor + 1); return true; }
                    break;
                case Keys.Add: if (shift) SelectSame(true, false); else SelectByMask(true); return true;
                case Keys.Subtract: if (shift) SelectSame(false, false); else SelectByMask(false); return true;
                case Keys.Multiply: if (!shift) { foreach (var e in _items) if (Selectable(e) && !e.IsDir) e.Sel = !e.Sel; Invalidate(); return true; } break;
                case Keys.F2: BeginRename(); return true;
                case Keys.Apps: ContextOnItem = true; ContextRequested?.Invoke(this, ContextAnchor(), ContextKind.Quick); return true;
            }
            if (shift && k == Keys.F6) { BeginRename(); return true; }
            if (shift && k == Keys.F10) { ContextOnItem = true; ContextRequested?.Invoke(this, ContextAnchor(), ContextKind.Full); return true; }
            // Shift+A..Z = change drive (only while no quick search is running, so capitals still work in the search)
            if (shift && _qs.Length == 0 && k >= Keys.A && k <= Keys.Z)
            {
                var root = ((char)k) + ":\\";
                try { if (Directory.Exists(root)) { Navigate(root); return true; } } catch { }
            }
        }
        if (ctrl && !alt && !shift && (MapVirtualKey((uint)k, 2) & 0x7FFF) == '\\') { GoRoot(); return true; }   // Ctrl+\ on any layout
        if (ctrl && !alt && shift && k == Keys.A) { ClearSelection(); return true; }
        if (ctrl && !alt && !shift)
        {
            switch (k)
            {
                case Keys.PageUp: GoUp(); return true;
                case Keys.PageDown: if (Current is { IsDir: true, IsUp: false } d) Open(d); return true;
                case Keys.Back: GoRoot(); return true;
                case Keys.A: SelectAllItems(true); return true;
                case Keys.D: FavoriteToggled?.Invoke(this); Invalidate(); return true;      // Ctrl+D: favourite on / off (Salamander's deselect moved to Ctrl+Shift+A)
                case Keys.W: RestoreSelection(); return true;
                case Keys.R: Refresh2(); return true;
                case Keys.F3: SetSort("name", true); return true;
                case Keys.F4: SetSort("ext", true); return true;
                case Keys.F5: SetSort("date", true); return true;
                case Keys.F6: SetSort("size", true); return true;
                case Keys.Home: { int i = _items.FindIndex(x => !x.IsDir); if (i >= 0) MoveTo(i); return true; }
                case Keys.Up: Scroll(-1); return true;
                case Keys.Down: Scroll(1); return true;
                case Keys.Oemplus: SelectByMask(true); return true;
                case Keys.OemMinus: SelectByMask(false); return true;
                case Keys.Add: SelectAllItems(true); return true;
                case Keys.Subtract: SelectAllItems(false); return true;
                case Keys.Multiply: InvertAll(); return true;
                case Keys.T: FollowLink(); return true;
            }
        }
        if (ctrl && shift && !alt)
        {
            switch (k)
            {
                case Keys.Add: SelectSame(true, true); return true;
                case Keys.Subtract: SelectSame(false, true); return true;
                case Keys.C: CopyNames(true); return true;
            }
        }
        if (alt && !ctrl)
        {
            switch (k)
            {
                case Keys.Left: if (!shift) { GoBack(); return true; } break;
                case Keys.Right: if (!shift) { GoForward(); return true; } break;
                case Keys.Up: GoSelected(-1, false); return true;
                case Keys.Down: GoSelected(1, false); return true;
                case Keys.Home: GoSelected(-1, true); return true;
                case Keys.End: GoSelected(1, true); return true;
                case Keys.Enter: ShowProps(); return true;
                case Keys.Insert: CopyNames(!shift); return true;
                case Keys.F10: if (shift) { ContextRequested?.Invoke(this, ContextAnchor(), ContextKind.Directory); return true; } break;
            }
        }
        if (ctrl && alt && k == Keys.Insert) { if (_path.Length > 0) Clipboard.SetText(_path); return true; }
        return false;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);

    private void ShowProps()
    {
        var c = Current; var h = FindForm()!.Handle;
        if (InZip || InOnline) return;
        if (c != null && !c.IsUp) Native.Properties(h, PathOf(c)); else if (_path.Length > 0) Native.Properties(h, _path);
    }

    private void CopyNames(bool full)
    {
        var t = Targets();
        if (t.Count == 0) return;
        Clipboard.SetText(string.Join("\r\n", t.Select(e => full ? PathOf(e) : e.Name)));
        ShowMessage("Copied " + (full ? "full names" : "names"));
    }

    private void FollowLink()
    {
        if (InOnline || Current is not { IsDir: false } c || !c.Ext.Equals("lnk", StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell")!;
            dynamic sh = Activator.CreateInstance(t)!;
            string target = sh.CreateShortcut(PathOf(c)).TargetPath;
            if (Directory.Exists(target)) Navigate(target);
            else if (File.Exists(target)) Locate(target, false);
            else ShowMessage("Link target not found");
        }
        catch (Exception ex) { ShowMessage(ex.Message); }
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (_edit.Visible || char.IsControl(e.KeyChar)) return;
        if (_search) { _sbox.Focus(); _sbox.AppendText(e.KeyChar.ToString()); _sbox.SelectionStart = _sbox.Text.Length; e.Handled = true; return; }
        _qs += e.KeyChar;
        QuickFind();
        e.Handled = true;
    }

    private void QuickFind()
    {
        if (_qs.Length > 0)
        {
            int i = _items.FindIndex(x => !x.IsUp && x.Name.StartsWith(_qs, StringComparison.CurrentCultureIgnoreCase));
            if (i >= 0) { _cursor = i; EnsureVisible(); }
        }
        Invalidate();
    }

    private Point ContextAnchor()
    {
        int y = RowsTop + (_cursor - _top) * _rowH + _rowH;
        return PointToScreen(new Point(Px(60), Math.Clamp(y, RowsTop, Height)));
    }

    // ---- inline editing (rename / path) ---------------------------------------------------------------------------
    private void ShowEdit(Rectangle box)
    {
        // a fresh font object per use: the editor owns it, nothing else can dispose it
        _edit.Font = Ui.Font(13f * DeviceDpi / 96f);
        _edit.BackColor = Theme.P.Field; _edit.ForeColor = Theme.P.Text;
        _editBox = box;
        int h = _edit.PreferredHeight, pad = Px(8);
        _edit.SetBounds(box.X + pad, box.Y + (box.Height - h) / 2, Math.Max(Px(20), box.Width - 2 * pad), h);
        _edit.Visible = true; _edit.Focus();
        Invalidate();
    }

    private string? _renameAfter;
    // after the next listing that contains `name`: put the cursor on it and start renaming (used for a freshly created archive)
    public void RenameWhenLoaded(string name) => _renameAfter = name;

    // F2: the item under the cursor, or all marked items at once (one mask); marked = false renames only the cursor item
    public void BeginRename() => BeginRename(true);
    public void BeginRename(bool marked)
    {
        if (Current is not { IsUp: false, IsDrive: false } c) return;
        if (InZip) { ShowMessage("Cannot rename inside an archive"); return; }
        var several = marked ? _items.Where(x => x.Sel && Selectable(x)).ToList() : new List<Entry>();
        if (several.Count > 1) { if (InOnline) { ShowMessage("Rename online items one at a time"); return; } BeginMultiRename(several); return; }
        _renaming = true;
        int y = RowsTop + (_cursor - _top) * _rowH;
        ShowEdit(new Rectangle(Px(30), y, Math.Max(Px(120), _xNameEnd - Px(34)), _rowH));
        _edit.Text = c.Name;
        _edit.Select(0, c.IsDir ? c.Name.Length : c.Stem.Length);
        StartRnUi();
    }

    private Entry? _newEntry;
    private bool _closing;

    // F7: a placeholder folder row at the top of the list, named in place (Enter creates it, Esc discards it).
    public void BeginNewFolder() => BeginNew("New folder");

    private Action<string>? _newMaker;           // creates the file for a new-file row (null = a folder)
    public List<Entry> Marked() => _items.Where(x => x.Sel).ToList();

    // a placeholder row at the top of the list, named in place (Enter creates it, Esc discards it); `make` creates a file instead of a folder
    public void BeginNew(string name, string ext = "", Action<string>? make = null)
    {
        if (_path.Length == 0) return;
        if (InZip) { ShowMessage("Cannot create items inside an archive"); return; }
        CancelEdit(false);
        _newMaker = make;
        var ne = new Entry { IsDir = make == null, IsNew = true, Name = name, Ext = ext, Stem = ext.Length > 0 && name.EndsWith("." + ext, StringComparison.OrdinalIgnoreCase) ? name[..^(ext.Length + 1)] : name };
        int at = _items.Count > 0 && _items[0].IsUp ? 1 : 0;
        _items.Insert(at, ne); _newEntry = ne; _cursor = at; _renaming = true; _qs = "";
        EnsureVisible(); Invalidate();
        int y = RowsTop + (_cursor - _top) * _rowH;
        ShowEdit(new Rectangle(Px(30), y, Math.Max(Px(120), _xNameEnd - Px(34)), _rowH));
        _edit.Text = name;
        if (make == null) _edit.SelectAll(); else _edit.Select(0, ne.Stem.Length);
    }

    // ---- suggestions while naming a new item (type chosen with Up / Down, or by typing an extension) ----
    private List<NewChoice>? _ncAll, _ncShown;
    private NewChoice? _ncCur;
    private string _ncStem = "";
    private bool _ncSet;
    private NewPopup? _pop;

    private string UniqueName(string name)
    {
        string stem = System.IO.Path.GetFileNameWithoutExtension(name), ext = System.IO.Path.GetExtension(name);
        string n = name;
        for (int i = 2; File.Exists(System.IO.Path.Combine(_path, n)) || Directory.Exists(System.IO.Path.Combine(_path, n)); i++) n = $"{stem} ({i}){ext}";
        return n;
    }

    public void BeginNewItem(List<NewChoice> choices)
    {
        if (_path.Length == 0) return;
        if (InZip || InOnline) { BeginNewFolder(); return; }
        BeginNew(UniqueName("New folder"));
        _ncAll = _ncShown = choices; _ncCur = choices.FirstOrDefault(c => c.IsFolder); _ncStem = "New folder";
        _edit.TextChanged -= NewTextChanged; _edit.TextChanged += NewTextChanged;
        _pop ??= new NewPopup();
        _pop.Picked += PopPicked;
        if (choices.FirstOrDefault(c => c.IsDefault) is { } dc && dc != _ncCur) ApplyChoice(dc, true);
        RefreshPop();
        _pop.PlaceAt(_edit.RectangleToScreen(_edit.ClientRectangle), Px(300));
        _pop.Show(FindForm());
    }

    private void RefreshPop() { if (_pop != null && _ncShown != null) _pop.SetItems(_ncShown, _ncShown.IndexOf(_ncCur!)); }
    private void PopPicked(int i) { if (_ncShown != null && i < _ncShown.Count) { ApplyChoice(_ncShown[i], true); RefreshPop(); } }
    private void HidePop() { if (_pop != null) { _pop.Picked -= PopPicked; _pop.Hide(); } _edit.TextChanged -= NewTextChanged; _ncAll = _ncShown = null; _ncCur = null; }

    private void ApplyChoice(NewChoice c, bool setText)
    {
        var prev = _ncCur; _ncCur = c;
        if (_newEntry != null) { _newEntry.IsDir = c.IsFolder; _newEntry.Ext = c.IsFolder ? "" : c.Ext; }
        _newMaker = c.IsFolder ? null : c.Make;
        if (setText)
        {
            string t = _edit.Text;
            if (prev != null && !prev.IsFolder && prev.Ext.Length > 0 && t.EndsWith("." + prev.Ext, StringComparison.OrdinalIgnoreCase)) t = t[..^(prev.Ext.Length + 1)];
            string def = c.IsFolder ? "New folder" : c.DefaultStem ?? "New " + c.Label;
            bool untouched = string.Equals(t, _ncStem, StringComparison.OrdinalIgnoreCase) || string.Equals(t, UniqueName(_ncStem), StringComparison.OrdinalIgnoreCase);
            string stem = untouched ? def : t;
            if (untouched) _ncStem = def;
            string name = c.IsFolder ? stem : stem + "." + c.Ext;
            if (untouched) name = UniqueName(name);
            _ncSet = true;
            try { _edit.Text = name; } finally { _ncSet = false; }
            int selLen = c.IsFolder ? name.Length : Math.Max(0, name.Length - c.Ext.Length - 1);
            _edit.Select(0, selLen);
        }
        Invalidate();
    }

    // typing an extension narrows the suggestions to the matching types and picks the first one
    private void NewTextChanged(object? s, EventArgs e)
    {
        if (_ncSet || _ncAll == null) return;
        string t = _edit.Text; int d = t.LastIndexOf('.');
        string ext = d >= 0 ? t[(d + 1)..] : "";
        var cur = _ncCur;
        if (ext.Length == 0 || cur != null && cur.Ext.Length > 0 && cur.Ext.Equals(ext, StringComparison.OrdinalIgnoreCase)) { if (_ncShown != _ncAll) { _ncShown = _ncAll; } }
        else
        {
            var m = _ncAll.Where(c => !c.IsFolder && c.Ext.StartsWith(ext, StringComparison.OrdinalIgnoreCase)).ToList();
            if (m.Count > 0) { _ncShown = m; if (!m.Contains(_ncCur!)) ApplyChoice(m[0], false); }
            else _ncShown = _ncAll;
        }
        RefreshPop();
    }

    private void DropNewEntry()
    {
        HidePop();
        if (_newEntry == null) return;
        _items.Remove(_newEntry); _newEntry = null;
        _cursor = Math.Clamp(_cursor, 0, Math.Max(0, _items.Count - 1));
    }

    private static bool LooksLikePath(string t) =>
        t.IndexOfAny(new[] { '\\', '/', ':' }) >= 0 || t.StartsWith("~") || t.StartsWith("%") || t.StartsWith(".");

    public void BeginPathEdit()
    {
        if (_search) { _sbox.Focus(); _sbox.SelectAll(); return; }
        if (_path.Length > 0 && !InZip)      // the address bar is the search box: the path is selected, anything else typed searches
        {
            BeginSearch(); _sbox.Text = _path; _sbox.SelectAll();
            return;
        }
        _renaming = false;
        ShowEdit(_rAddr);
        _edit.Text = _path; _edit.SelectAll();
    }

    private void EditKey(object? s, KeyEventArgs e)
    {
        if (RnKey(e)) { e.SuppressKeyPress = true; e.Handled = true; return; }
        if (_ncShown != null && e.KeyCode is Keys.Up or Keys.Down && !e.Alt && !e.Control)
        {
            e.SuppressKeyPress = true; e.Handled = true;
            int i = _ncShown.IndexOf(_ncCur!) + (e.KeyCode == Keys.Down ? 1 : -1);
            i = (i + _ncShown.Count) % _ncShown.Count;
            ApplyChoice(_ncShown[i], true); RefreshPop();
        }
        else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CancelEdit(true); }
        else if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CommitEdit(); }
    }

    private void CancelEdit(bool focus)
    {
        if (!_edit.Visible) return;
        _edit.Visible = false;
        EndRnUi();
        DropNewEntry();
        if (focus) Focus();
        Invalidate();
    }

    private void CommitEdit()
    {
        if (_rnTargets != null && _renaming && _newEntry == null) { CommitMulti(_rnTargets, _edit.Text); return; }
        var text = _edit.Text.Trim();
        bool renaming = _renaming;
        var cur = Current;
        bool isNew = _newEntry != null;
        var maker = _newMaker; _newMaker = null;
        var nc = _ncCur;
        _closing = true; try { _edit.Visible = false; } finally { _closing = false; }     // hiding fires LostFocus while still "Visible": it must not cancel the commit
        EndRnUi();
        Focus();
        if (isNew)
        {
            DropNewEntry(); Invalidate();
            if (maker != null && text.Length > 0 && text.LastIndexOf('.') <= 0 && nc != null && nc.Ext.Length > 0) text += "." + nc.Ext;      // a file type without an extension typed
            if (text.Length == 0) return;
            if (text.IndexOfAny(new[] { ':', '*', '?', '"', '<', '>', '|' }) >= 0) { ShowMessage("Invalid characters in name"); return; }
            try
            {
                if (InOnline) { _ = CreateOnline(text); return; }
                var full = System.IO.Path.Combine(_path, text);
                if (Directory.Exists(full) || File.Exists(full)) { ShowMessage("Already exists: " + text); Navigate(_path, text, false); return; }
                if (maker != null) { Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!); maker(full); } else Directory.CreateDirectory(full);
                Navigate(_path, text.Split('\\', '/')[0], false);
            }
            catch (Exception ex) { ShowMessage(ex.Message); }
            return;
        }
        if (renaming)
        {
            if (cur != null && RenameMask.HasVars(text)) text = RenameMask.Expand(text, cur, RnFolder(cur), 0).Trim();
            if (cur == null || text.Length == 0 || text == cur.Name) return;
            if (text.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0) { ShowMessage("Invalid characters in name"); return; }
            try
            {
                if (InOnline) { _ = RenameOnline(PathOf(cur), text); return; }
                var src = PathOf(cur); var dst = System.IO.Path.Combine(_path, text);
                if (cur.IsDir) Directory.Move(src, dst); else File.Move(src, dst);
                Navigate(_path, text, false);
            }
            catch (Exception ex) { ShowMessage(ex.Message); }
        }
        else
        {
            if (OnlineDrive.IsLink(text)) { OnlineLinkEntered?.Invoke(this, text.Trim().Trim('"')); return; }
            var r = Places.Resolve(text, _path);
            // like a browser's address bar: a path goes there, anything else is a search in the folder that was shown
            if (r != null) Navigate(r.Value.Dir, r.Value.Focus);
            else if (LooksLikePath(text) || _path.Length == 0 || InZip || InOnline) ShowMessage("Path not found: " + text);
            else { BeginSearch(text); Focus(); }
        }
    }

    private async Task CreateOnline(string name)
    {
        if (name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0) { ShowMessage("Invalid characters in name"); return; }
        using var busy = Busy("Creating the folder…");
        try { await Task.Run(() => OnlineDrive.CreateFolder(_path, name)); Navigate(_path, name, false); }
        catch (Exception ex) { ShowMessage(ex.Message); }
    }

    private async Task RenameOnline(string src, string name)
    {
        using var busy = Busy("Renaming…");
        try { await Task.Run(() => OnlineDrive.Rename(src, name)); Navigate(_path, name, false); }
        catch (Exception ex) { ShowMessage(ex.Message); }
    }

    // ---- mouse --------------------------------------------------------------------------------------------------
    private int RowAt(int y) => y < RowsTop || y >= RowsTop + RowsHeight ? -1 : _top + (y - RowsTop) / _rowH;

    // sortable header under the mouse ("" = none)
    private string HeaderAt(Point pt)
    {
        if (pt.Y < _barH || pt.Y >= RowsTop) return "";
        if (pt.X < _xNameEnd) return pt.X >= Px(26) ? "Name" : "";
        if (ShowExt && pt.X < _xExt + _wExt) return "Ext";
        if (ShowStatus && pt.X >= _xStatus && pt.X < _xStatus + _wStatus) return "Status";
        if (ShowSize && pt.X >= _xSize && pt.X < _xSize + _wSize) return "Size";
        if (ShowBytes && pt.X >= _xBytes && pt.X < _xBytes + _wBytes) return "Bytes";
        if (ShowDate && pt.X >= _xDate && pt.X < _xDate + _wDate) return "Date";
        if (ShowTime && pt.X >= _xTime && pt.X < _xTime + _wTime) return "Time";
        return "";
    }

    // header title -> sort key (Bytes sorts like Size, Time like Date)
    private static string? SortKeyOf(string header) => header switch
    {
        "Name" => "name", "Ext" => "ext", "Size" or "Bytes" => "size", "Date" or "Time" => "date", _ => null,
    };

    private Rectangle ThumbRect()
    {
        int n = _items.Count, vis = VisRows;
        if (n <= vis) return Rectangle.Empty;
        int track = RowsHeight, h = Math.Max(Px(28), track * vis / n);
        int y = RowsTop + (int)((long)(track - h) * _top / (n - vis));
        int w = _hoverThumb || _dragThumb ? Px(8) : Px(4);
        return new Rectangle(Width - Px(6) - w, y, w, h);
    }

    // ---- tooltips for the address-bar buttons (themed, with the shortcut) ----
    private readonly ToolTip _tip = new() { OwnerDraw = true, InitialDelay = 450, ReshowDelay = 150, AutoPopDelay = 8000 };
    private string _tipText = "";
    private void InitTips()
    {
        _tip.Popup += (_, e) =>
        {
            var t = _tip.GetToolTip(e.AssociatedControl!);
            var sz = TextRenderer.MeasureText(t, _small, Size.Empty, TextFormatFlags.NoPadding);
            e.ToolTipSize = new Size(sz.Width + Px(18), sz.Height + Px(12));
        };
        _tip.Draw += (_, e) =>
        {
            var p = Theme.P;
            e.Graphics.Clear(Theme.Blend(p.Dialog, p.Text, 0.05));
            using (var pen = new Pen(Theme.Blend(p.Stroke, p.Text, 0.14))) e.Graphics.DrawRectangle(pen, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
            TextRenderer.DrawText(e.Graphics, e.ToolTipText, _small, e.Bounds, p.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        };
    }
    private void UpdateTip(int btn, int icon)
    {
        string t = btn switch { 0 => "Back (Alt+Left)", 1 => "Forward (Alt+Right)", 2 => "Places (Alt+F1 / Alt+F2)", _ => "" };
        if (t.Length == 0) t = icon switch { 1 => "Copy folder path", 11 => "Include subfolders", 12 => "Search in file contents", 13 => "Exact match (* ? wildcards, regular expression)", 6 => "Close search (Esc)", _ => "" };
        if (t == _tipText) return;
        _tipText = t;
        _tip.Hide(this);
        _tip.SetToolTip(this, t.Length == 0 ? null : t);
    }

    private int ButtonAt(Point p) => _rBack.Contains(p) ? 0 : _fwd.Count > 0 && _fwdT > 0.6 && _rFwd.Contains(p) ? 1 : _rPlaces.Contains(p) ? 2 : -1;

    // Diagnostics: synthesize a left click at a client point (`--shot ... --click x,y`).
    public void DebugNewFolder(string name) { BeginNewFolder(); _edit.Text = name; CommitEdit(); }
    public void DebugType(string keys) { foreach (var ch in keys) { if (ch == (char)8) HandleKey(Keys.Back); else { _qs += ch; QuickFind(); } } }

    public void DebugClick(int x, int y)
    {
        var a = new MouseEventArgs(MouseButtons.Left, 1, x, y, 0);
        OnMouseMove(a); Update();
        OnMouseDown(a); OnMouseUp(a); Update();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _dragItem = null;
        Focus();
        if (e.Button == MouseButtons.XButton1) { GoBack(); return; }
        if (e.Button == MouseButtons.XButton2) { GoForward(); return; }
        if (_edit.Visible) CancelEdit(true);
        if (e.Y < _barH)
        {
            if (e.Button == MouseButtons.Right && ButtonAt(e.Location) is var rb && rb is 0 or 1)
            {
                var r = rb == 0 ? _rBack : _rFwd;
                HistoryRequested?.Invoke(this, PointToScreen(new Point(r.X, r.Bottom + Px(2))), rb == 0);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            switch (ButtonAt(e.Location))
            {
                case 0: GoBack(); return;
                case 1: GoForward(); return;
                case 2: PlacesRequested?.Invoke(this, PointToScreen(new Point(_rPlaces.X, _rPlaces.Bottom + Px(2)))); return;
            }
            if (!_rAddr.Contains(e.Location)) return;
            if (_search && _rCopy.Contains(e.Location)) { EndSearch(true); return; }      // in search mode the copy slot is the close button
            if (_search) for (int i = 0; i < 3; i++) if (_rOpt[i].Contains(e.Location)) { ToggleSearchOption(i); return; }
            if (_path.Length > 0 && _rCopy.Contains(e.Location)) { Clipboard.SetText(_path); ShowMessage("Path copied to clipboard"); return; }
            for (int i = 0; i < _crumbs.Count; i++)
                if (_crumbs[i].R.Contains(e.Location)) { if (_crumbs[i].Path.Length > 0 || _path.Length == 0) Navigate(_crumbs[i].Path); return; }
            BeginPathEdit();
            return;
        }
        if (e.Y < RowsTop)
        {
            if (e.Button == MouseButtons.Right) { ColumnsRequested?.Invoke(this, PointToScreen(e.Location)); return; }
            if (e.Button != MouseButtons.Left) return;
            if (SortKeyOf(HeaderAt(e.Location)) is { } key) SetSort(key, true);
            return;
        }
        var tr = ThumbRect();
        if (e.Button == MouseButtons.Left && !tr.IsEmpty && e.X >= Width - Px(16) && e.Y >= RowsTop && e.Y < RowsTop + RowsHeight)
        {
            if (tr.Contains(e.Location) || (e.X >= tr.X - Px(4) && e.Y >= tr.Top && e.Y <= tr.Bottom)) { _dragThumb = true; _dragY = e.Y; _dragTop = _top; Capture = true; }
            else Scroll(e.Y < tr.Top ? -VisRows : VisRows);
            return;
        }
        int idx = RowAt(e.Y);
        ContextOnItem = idx >= 0 && idx < _items.Count;
        if (idx < 0 || idx >= _items.Count) return;
        _qs = "";
        if (e.Button == MouseButtons.Left)
        {
            if ((ModifierKeys & Keys.Control) != 0) { Toggle(_items[idx]); _cursor = idx; }
            else if ((ModifierKeys & Keys.Shift) != 0)
            {
                int a = Math.Min(_cursor, idx), b = Math.Max(_cursor, idx);
                for (int i = a; i <= b; i++) if (Selectable(_items[i])) _items[i].Sel = true;
                _cursor = idx;
            }
            else { _cursor = idx; if (e.Clicks == 1 && Selectable(_items[idx]) && !InZip) { _dragItem = PathOf(_items[idx]); _dragFrom = e.Location; } }
        }
        else if (e.Button == MouseButtons.Right) _cursor = idx;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragItem = null;
        if (_dragThumb) { _dragThumb = false; Capture = false; Invalidate(); return; }
        if (e.Button == MouseButtons.Right && e.Y >= RowsTop)
        {
            ContextOnItem = RowAt(e.Y) is var i && i >= 0 && i < _items.Count;
            ContextRequested?.Invoke(this, PointToScreen(e.Location), (ModifierKeys & Keys.Shift) != 0 ? ContextKind.Full : ContextKind.Quick);
        }
    }

    // Drag the marked items (or the one under the mouse) to other windows, e.g. onto an Outlook message to attach them.
    private void DragOut(string path)
    {
        // by path: the list may have been reloaded since the button went down (new Entry objects)
        bool marked = _items.Any(x => x.Sel && PathOf(x) == path);
        if (InOnline)
        {
            // OneDrive items: virtual files for other programs, the private list for Twin panels (see OnlineDrag.cs)
            var ents = marked ? Targets() : _items.Where(x => PathOf(x) == path).Take(1).ToList();
            if (ents.Count == 0) return;
            Capture = false;
            DoDragDrop(new OnlineData(ents.Select(e => new OnlineData.Src(PathOf(e), e.IsDir, e.Time, e.Size)).ToList()), DragDropEffects.Copy | DragDropEffects.Move);
            return;
        }
        var paths = marked ? Targets().Select(PathOf).ToList() : new List<string> { path };
        Capture = false;
        if (ShellDrag.Run(Handle, paths)) Refresh2();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && RowAt(e.Y) is var i && i >= 0 && i < _items.Count) Open(_items[i]);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragItem is { } di && e.Button == MouseButtons.Left)
        {
            var ds = SystemInformation.DragSize;
            if (Math.Abs(e.X - _dragFrom.X) >= ds.Width || Math.Abs(e.Y - _dragFrom.Y) >= ds.Height) { _dragItem = null; DragOut(di); return; }
        }
        if (_dragThumb)
        {
            int n = _items.Count, vis = VisRows, track = RowsHeight, h = Math.Max(Px(28), track * vis / Math.Max(1, n));
            int span = Math.Max(1, track - h);
            _top = Math.Clamp(_dragTop + (int)((long)(e.Y - _dragY) * (n - vis) / span), 0, Math.Max(0, n - vis));
            Invalidate(); return;
        }
        int hc = -1, hb = -1, hi = 0;
        bool ha = false;
        if (e.Y < _barH)
        {
            hb = ButtonAt(e.Location);
            ha = _rAddr.Contains(e.Location);
            if (ha && _path.Length > 0) hi = _search ? (_rCopy.Contains(e.Location) ? 6 : Array.FindIndex(_rOpt, r => r.Contains(e.Location)) is var oi and >= 0 ? 11 + oi : 0) : _rCopy.Contains(e.Location) ? 1 : 0;
            if (hb < 0 && hi == 0) for (int i = 0; i < _crumbs.Count; i++) if (_crumbs[i].R.Contains(e.Location)) { hc = i; break; }
        }
        bool ht = e.Y >= RowsTop && e.X >= Width - Px(18) && !ThumbRect().IsEmpty;
        UpdateTip(hb, hi);
        string hh = HeaderAt(e.Location);
        if (hh != _hoverHdr) { _hoverHdr = hh; Invalidate(); }
        if (hc != _hoverCrumb || hb != _hoverBtn || ht != _hoverThumb || ha != _hoverAddr || hi != _hoverIcon)
        { _hoverCrumb = hc; _hoverBtn = hb; _hoverThumb = ht; _hoverAddr = ha; _hoverIcon = hi; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverHdr.Length > 0) { _hoverHdr = ""; Invalidate(); }
        if (_hoverCrumb != -1 || _hoverBtn != -1 || _hoverThumb || _hoverAddr) { _hoverCrumb = -1; _hoverBtn = -1; _hoverThumb = false; _hoverAddr = false; _hoverIcon = 0; Invalidate(); }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int lines = Math.Max(1, SystemInformation.MouseWheelScrollLines);
        Scroll(-Math.Sign(e.Delta) * lines);
    }

    // ---- painting -----------------------------------------------------------------------------------------------
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; var p = Theme.P;
        if (Gutter != _gutter || WantedCols() != _cols) Relayout();
        if (DrawBusyOnly(g, p, e.ClipRectangle)) return;
        using (var b = new SolidBrush(p.Surround)) g.FillRectangle(b, e.ClipRectangle);
        var card = new Rectangle(0, 0, Width, Height);
        using var cardPath = Gfx.Round(new RectangleF(0, 0, Width, Height), _radius);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var b = new SolidBrush(p.Back)) g.FillPath(b, cardPath);
        g.SmoothingMode = SmoothingMode.Default;
        var state = g.Save();
        g.SetClip(cardPath, CombineMode.Intersect);
        DrawBar(g, p);
        DrawHeader(g, p);
        DrawRows(g, p, e.ClipRectangle);
        DrawBusyNote(g, p);
        DrawDropMark(g, p);
        DrawStatus(g, p);
        DrawBusy(g, p);
        if (_edit.Visible && _renaming)
        {
            Gfx.FillRound(g, p.Field, _editBox, Px(5));
            Gfx.StrokeRound(g, p.Accent, _editBox, Px(5));
        }
        g.Restore(state);
        Gfx.StrokeRound(g, Active ? Theme.Blend(p.Stroke, p.Accent, 0.55) : p.Stroke, card, _radius);
    }

    private void DrawNav(Graphics g, Palette p, Rectangle r, string glyph, bool enabled, int idx, double alpha = 1)
    {
        if (idx == _hoverBtn && enabled && alpha >= 0.99) Gfx.FillRound(g, p.Hover, r, Px(5));
        var col = enabled ? p.Text : Theme.Blend(p.Dim, p.Back, 0.55);
        if (alpha < 0.99) col = Color.FromArgb((int)(255 * alpha), col);
        Gfx.Glyph(g, glyph, _icons, r, col);
    }

    private void DrawBar(Graphics g, Palette p)
    {
        DrawNav(g, p, _rBack, "", _back.Count > 0, 0);
        if (_fwdT > 0.02) DrawNav(g, p, _rFwd, "", true, 1, _fwdT * _fwdT);

        var box = _rAddr;
        Gfx.FillRound(g, p.Field, box, Px(6));
        Gfx.StrokeRound(g, p.Stroke, box, Px(6));
        if (Active)
        {
            var st = g.Save();
            using (var gp = Gfx.Round(box, Px(6))) g.SetClip(gp, CombineMode.Intersect);
            using var b = new SolidBrush(p.Accent);
            g.FillRectangle(b, box.X, box.Bottom - Px(2), box.Width, Px(2));
            g.Restore(st);
        }

        _crumbs.Clear();
        if (_search) { DrawSearchBar(g, p); return; }
        if (_edit.Visible && !_renaming) return;
        var parts = new List<(string Label, string Path)>();
        if (_path.Length == 0) parts.Add(("This PC", ""));
        else if (OnlineDrive.Is(_path))
        {
            if (OnlineDrive.Split(_path).Mount == null) parts.Add(("OneDrive Online", OnlineDrive.Root));      // a shared link is a root of its own
            var acc = OnlineDrive.Root;
            foreach (var s in OnlineDrive.Segments(_path)) { acc = OnlineDrive.Join(acc, s); parts.Add((s.TrimStart(OnlineDrive.SharedMark), acc)); }
        }
        else
        {
            var root = System.IO.Path.GetPathRoot(_path) ?? "";
            parts.Add((root.TrimEnd('\\').Length > 0 ? root.TrimEnd('\\') : root, root));
            var rest = _path[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            var acc = root;
            foreach (var s in rest) { acc = System.IO.Path.Combine(acc, s); parts.Add((s, acc)); }
        }
        const TextFormatFlags mf = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        int sep = Px(16), pad = Px(7), ch = Px(22);
        if (_hoverBtn == 2) Gfx.FillRound(g, p.Hover, _rPlaces, Px(5));
        int left = box.X + Px(9);
        // the folder's own icon (OneDrive, Downloads… have their own) instead of a separate cloud mark
        var ic = _path.Length == 0 || InOnline ? null : ShellIcons.Get(new Entry { IsDir = true, IsDrive = _path.TrimEnd('\\').Length <= 2,
            Name = _path, Stem = _path, Attr = FileAttributes.System }, _path);     // System: always load this folder's own icon
        if (ic != null) g.DrawImage(ic, new Rectangle(left, box.Y + (box.Height - _icon) / 2, _icon, _icon));
        else if (_path.Length == 0 || InOnline) Gfx.Glyph(g, InOnline ? "\uE753" : "", _icons, new Rectangle(left, box.Y, _icon, box.Height), p.Dim);
        left += _icon + Px(6);
        int limit = _rCopy.X - Px(2);                   // the right end is reserved for the copy-path button
        int avail = limit - left;
        var widths = parts.Select(t => TextRenderer.MeasureText(g, t.Label, _font, Size.Empty, mf).Width + 2 * pad).ToList();
        int start = 0;
        int Total() { int t = 0; for (int i = start; i < parts.Count; i++) t += widths[i] + (i > start ? sep : 0); return t + (start > 0 ? Px(24) : 0); }
        while (start < parts.Count - 1 && Total() > avail) start++;
        int x = left, cy = box.Y + (box.Height - ch) / 2;
        if (start > 0)
        {
            var r = new Rectangle(x, cy, Px(24), ch);
            if (_crumbs.Count == _hoverCrumb) Gfx.FillRound(g, p.Hover, r, Px(4));
            Gfx.Glyph(g, "", _icons, r, p.Dim);
            _crumbs.Add((r, parts[start - 1].Path)); x += Px(24);
        }
        for (int i = start; i < parts.Count; i++)
        {
            if (i > start) { Gfx.Glyph(g, "", _iconsSmall, new Rectangle(x, cy, sep, ch), p.Dim); x += sep; }
            int w = Math.Min(widths[i], Math.Max(Px(24), limit - x));
            var r = new Rectangle(x, cy, w, ch);
            if (_crumbs.Count == _hoverCrumb) Gfx.FillRound(g, p.Hover, r, Px(4));
            TextRenderer.DrawText(g, parts[i].Label, _font, Rectangle.Inflate(r, -pad, 0), i == parts.Count - 1 ? p.Text : p.Dim, Gfx.Cell);
            _crumbs.Add((r, parts[i].Path));
            x += w;
        }

        // right end of the address bar: the copy-path button while the mouse is over the bar, else a house for the home folder or a filled star for a favourite
        if (_path.Length > 0 && _hoverAddr)
        {
            if (_hoverIcon == 1) Gfx.FillRound(g, p.Hover, Rectangle.Inflate(_rCopy, -Px(1), -Px(4)), Px(4));
            Gfx.Glyph(g, "", _icons, _rCopy, p.Text);
        }
        else if (_path.Length > 0 && IsHomePath?.Invoke(_path) == true) Gfx.Glyph(g, "\uE80F", _icons, _rCopy, p.AccentText);      // the home folder: a house
        else if (_path.Length > 0 && IsFavorite?.Invoke(_path) == true) Gfx.Glyph(g, "", _icons, _rCopy, p.AccentText);
    }
    private void DrawHeader(Graphics g, Palette p)
    {
        int y = _barH;
        Gfx.Line(g, p.Stroke, Px(8), y + _hdrH - 1, Width - Px(8), y + _hdrH - 1);
        void H(string t, int x, int w, string key)              // titles are always left-aligned
        {
            if (w <= Px(14)) return;
            if (key.Length > 0 && t == _hoverHdr) Gfx.FillRound(g, Color.FromArgb(p.Hover.A * 25 / 100, p.Hover), new Rectangle(x + Px(2), y + Px(4), w - Px(4), _hdrH - Px(8)), Px(4));
            bool sorted = SortKey == key && key.Length > 0;
            var col = sorted ? p.Text : p.HeaderText;
            int arrow = sorted ? Px(14) : 0;
            var r = new Rectangle(x + Px(6), y, Math.Max(0, w - Px(12) - arrow), _hdrH);
            TextRenderer.DrawText(g, t, _small, r, col, Gfx.Cell);
            if (sorted)
            {
                int tw = TextRenderer.MeasureText(g, t, _small, Size.Empty, TextFormatFlags.NoPadding).Width;
                int ax = r.X + Math.Min(tw, r.Width) + Px(2);
                Gfx.Glyph(g, SortDesc ? "" : "", _iconsSmall, new Rectangle(ax, y, Px(12), _hdrH), p.HeaderText);
            }
        }
        H("Name", Px(26), _xNameEnd - Px(26), "name");
        if (ShowStatus) H("Status", _xStatus, _wStatus, "");
        if (ShowPath) H("Path", _xPath, _wPath, "");
        if (ShowExt) H("Ext", _xExt, _wExt, "ext");
        if (ShowSize) H("Size", _xSize, _wSize, "size");
        if (ShowBytes) H("Bytes", _xBytes, _wBytes, "size");
        if (ShowDate) H("Date", _xDate, _wDate, "date");
        if (ShowTime) H("Time", _xTime, _wTime, "date");
        if (ShowAttr) H("Attr", _xAttr, _wAttr, "");
    }

    private void DrawRows(Graphics g, Palette p, Rectangle clip)
    {
        var area = new Rectangle(0, RowsTop, Width, RowsHeight);
        var st = g.Save();
        g.SetClip(Rectangle.Intersect(area, clip), CombineMode.Intersect);
        bool on = Active;
        for (int r = 0; r < VisRows; r++)
        {
            int i = _top + r; if (i >= _items.Count) break;
            int y = RowsTop + r * _rowH;
            if (y + _rowH < clip.Top || y > clip.Bottom) continue;
            DrawRow(g, p, _items[i], i == _cursor, y, on);
        }
        var tr = ThumbRect();
        if (!tr.IsEmpty) Gfx.FillRound(g, _dragThumb || _hoverThumb ? p.ThumbHot : p.Thumb, tr, tr.Width / 2);
        g.Restore(st);
    }

    private void DrawRow(Graphics g, Palette p, Entry it, bool cur, int y, bool on)
    {
        var rowR = new Rectangle(Px(6), y + 1, Width - Px(12) - _gutter, _rowH - 2);
        if (cur)
        {
            Gfx.FillRound(g, on ? p.CursorOn : p.CursorOff, rowR, Px(5));
            // hairline (always one device pixel, whatever the DPI) in a soft tone: crisp, not heavy
            Gfx.StrokeRound(g, on ? Theme.Blend(p.CursorOn, p.Accent, 0.28) : Theme.Blend(p.CursorOff, p.Text, 0.07), rowR, Px(5), 1f);
        }
        else if (it.Sel) Gfx.FillRound(g, Theme.Blend(p.Back, p.SelText, 0.10), rowR, Px(5));

        var fg = it.Sel ? p.SelText : it.Hidden ? p.Dim : p.Text;
        int ix = Px(12), iy = y + (_rowH - _icon) / 2;
        var ir = new Rectangle(ix, iy, _icon, _icon);
        if (it.IsUp) Gfx.Glyph(g, "", _icons, ir, p.Accent);
        else
        {
            var bmp = ShellIcons.Get(it, it.IsNew ? "" : PathOf(it));
            if (bmp != null)
            {
                var old = g.InterpolationMode; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(bmp, ir); g.InterpolationMode = old;
            }
            var cl = CloudOf(it);
            if (cl != Cloud.None && !_statusShown) { int bd = Px(11); DrawBadge(g, p, new Rectangle(ir.Right - bd + Px(3), ir.Bottom - bd + Px(3), bd, bd), cl); }
        }
        int tx = ix + _icon + Px(8);
        bool inSearch = _search && _sShowing && it.Folder != null;      // results: whole name + dim folder, the Ext column makes room
        string shown = it.IsDir ? (it.IsDrive ? it.Stem : it.Name) : (ShowExt && !inSearch ? it.Stem : it.Name);     // no Ext column: show the whole file name
        int nameEnd = inSearch && !ShowPath ? _xSize - Px(8) : _xNameEnd - Px(2);
        // quick search (type a name): the typed part is marked on the cursor row and a caret follows it, like Salamander
        int caretX = -1;
        if (cur && _qs.Length > 0 && it.Name.StartsWith(_qs, StringComparison.CurrentCultureIgnoreCase))
        {
            var pre = shown.Substring(0, Math.Min(_qs.Length, shown.Length));
            int pw = pre.Length == 0 ? 0 : TextRenderer.MeasureText(g, pre, _font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
            if (_qs.Length > shown.Length) pw += Px(2);
            Gfx.FillRound(g, Theme.Blend(p.CursorOn, p.Accent, 0.55), new Rectangle(tx - Px(1), y + Px(4), pw + Px(2), _rowH - Px(8)), Px(3));
            caretX = tx + pw;
        }
        TextRenderer.DrawText(g, shown, _font, new Rectangle(tx, y, Math.Max(0, nameEnd - tx), _rowH), fg, Gfx.Cell);
        if (caretX >= 0) { using var cb = new SolidBrush(p.Text); g.FillRectangle(cb, caretX + Px(1), y + Px(5), Math.Max(1, Px(1)), _rowH - Px(10)); }
        if (ShowPath && inSearch) { if (it.Folder is { Length: > 0 } pf) TextRenderer.DrawText(g, pf, _small, new Rectangle(_xPath + Px(6), y, _wPath - Px(10), _rowH), p.Dim, Gfx.Cell | TextFormatFlags.PathEllipsis); }
        else if (it.Folder is { Length: > 0 } fl)
        {
            int nw = TextRenderer.MeasureText(g, shown, _font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
            int fx = tx + nw + Px(10), fw = nameEnd - fx - Px(2);
            if (fw > Px(30)) TextRenderer.DrawText(g, fl, _small, new Rectangle(fx, y, fw, _rowH), p.Dim, Gfx.Cell);
        }
        if (_statusShown && !it.IsUp && !it.IsDrive && !it.IsNew && CloudOf(it) is var sc && sc != Cloud.None)
        {
            int sd = Px(12);
            DrawBadge(g, p, new Rectangle(_xStatus + Px(8), y + (_rowH - sd) / 2, sd, sd), sc, false);
        }
        if (ShowExt && it.Ext.Length > 0 && !inSearch)
            TextRenderer.DrawText(g, it.Ext, _small, new Rectangle(_xExt + Px(6), y, _wExt - Px(8), _rowH), it.Sel ? fg : p.Dim, Gfx.Cell);
        if (ShowSize)
        {
            string size = it.IsDir ? (it.IsDrive ? Native.FormatSize(it.Size) : (it.DirSize >= 0 ? Native.FormatSize(it.DirSize) : "")) : Native.FormatSize(it.Size);
            if (it.IsDir && !it.IsDrive && it.DirSize < 0) size = it.IsNew ? "" : "<DIR>";
            TextRenderer.DrawText(g, size, _small, new Rectangle(_xSize, y, _wSize - Px(8), _rowH), it.IsDir && it.DirSize < 0 && !it.IsDrive ? p.Dim : fg, Gfx.Cell | TextFormatFlags.Right);
        }
        if (ShowBytes)
        {
            string size = it.IsDir ? (it.IsDrive ? Native.FormatSize(it.Size) : (it.DirSize >= 0 ? it.DirSize.ToString("N0") : "")) : it.Size.ToString("N0");
            if (it.IsDir && !it.IsDrive && it.DirSize < 0) size = "";
            TextRenderer.DrawText(g, size, _small, new Rectangle(_xBytes, y, _wBytes - Px(8), _rowH), it.IsDir && it.DirSize < 0 && !it.IsDrive ? p.Dim : fg, Gfx.Cell | TextFormatFlags.Right);
        }
        if (!it.IsUp && !it.IsDrive && !it.IsNew)
        {
            var sub = it.Sel ? fg : p.Dim;
            if (ShowDate && it.Time != default) TextRenderer.DrawText(g, it.Time.ToString("d MMM yyyy"), _small, new Rectangle(_xDate + Px(6), y, _wDate - Px(6), _rowH), sub, Gfx.Cell);
            if (ShowTime && it.Time != default) TextRenderer.DrawText(g, it.Time.ToString("HH:mm"), _small, new Rectangle(_xTime + Px(6), y, _wTime - Px(6), _rowH), sub, Gfx.Cell);
            if (ShowAttr) TextRenderer.DrawText(g, AttrText(it.Attr), _small, new Rectangle(_xAttr + Px(6), y, _wAttr - Px(6), _rowH), sub, Gfx.Cell);
        }
    }

    // OneDrive status on the file icon: cloud = online only, ring + tick = on this device, filled tick = always keep.
    private void DrawBadge(Graphics g, Palette p, Rectangle r, Cloud c, bool halo = true)
    {
        var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
        if (halo) { using var hb = new SolidBrush(p.Back); g.FillEllipse(hb, Rectangle.Inflate(r, Px(1), Px(1))); }
        if (c == Cloud.Online)
        {
            g.SmoothingMode = old;
            using var f = Ui.IconFont(r.Width * 1.15f);
            Gfx.Glyph(g, "", f, Rectangle.Inflate(r, Px(2), Px(2)), p.Blue);
            return;
        }
        if (c == Cloud.Pinned) { using var b = new SolidBrush(p.Green); g.FillEllipse(b, r); }
        else { using var pen = new Pen(p.Green, Math.Max(1f, Px(1))); g.DrawEllipse(pen, r.X + .5f, r.Y + .5f, r.Width - 1, r.Height - 1); }
        using (var pen = new Pen(c == Cloud.Pinned ? Color.White : p.Green, Math.Max(1f, DeviceDpi / 96f * 1.2f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, u = r.Width / 10f;
            g.DrawLines(pen, new[] { new PointF(cx - 2.3f * u, cy + .1f * u), new PointF(cx - .6f * u, cy + 1.9f * u), new PointF(cx + 2.4f * u, cy - 1.8f * u) });
        }
        g.SmoothingMode = old;
    }

    private static string AttrText(FileAttributes a)
    {
        var sb = new StringBuilder(4);
        if ((a & FileAttributes.Archive) != 0) sb.Append('A');
        if ((a & FileAttributes.ReadOnly) != 0) sb.Append('R');
        if ((a & FileAttributes.Hidden) != 0) sb.Append('H');
        if ((a & FileAttributes.System) != 0) sb.Append('S');
        return sb.ToString();
    }

    private void DrawStatus(Graphics g, Palette p)
    {
        int y = Height - _statH;
        Gfx.Line(g, p.Stroke, Px(8), y, Width - Px(8), y);
        string text; Color col = p.Dim;
        if (_busy > 0) { text = _msg.Length > 0 ? _msg : _busyText; col = p.AccentText; }
        else if (_msg.Length > 0) { text = _msg; col = p.SelText; }
        else if (_search && _sShowing) { text = SearchStatus(); col = p.AccentText; }
        else if (_qs.Length > 0) { text = "Search: " + _qs; col = p.AccentText; }
        else
        {
            var sel = Summary(true);
            var all = Summary(false);
            if (sel.Files + sel.Dirs > 0) { text = $"{sel.Files + sel.Dirs} of {all.Files + all.Dirs} selected · {Native.FormatSize(sel.Size)}"; col = p.SelText; }
            else text = _path.Length == 0 ? $"{_items.Count} drives" : $"{all.Files} files, {all.Dirs} folders · {Native.FormatSize(all.Size)}" + (_filterText.Length > 0 ? $" · filter {_filterText}" : "");
        }
        string right = _free >= 0 ? Native.FormatSize(_free) + " free" : "";
        if (Current is { } c && CloudOf(c) != Cloud.None && _msg.Length == 0)
            right = CloudText(CloudOf(c)) + (right.Length > 0 ? "  ·  " + right : "");
        int rw = right.Length > 0 ? Math.Min(Width / 2, TextRenderer.MeasureText(g, right, _small, Size.Empty, TextFormatFlags.NoPadding).Width + Px(4)) : 0;
        if (rw > 0) TextRenderer.DrawText(g, right, _small, new Rectangle(Width - Px(12) - rw, y, rw, _statH), p.Dim, Gfx.Cell | TextFormatFlags.Right);
        TextRenderer.DrawText(g, text, _small, new Rectangle(Px(12), y, Math.Max(0, Width - Px(28) - rw), _statH), col, Gfx.Cell);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _watcher?.Dispose(); _msgTimer.Dispose(); StopBusy(); _watchTimer.Dispose(); _fwdTimer.Dispose(); _tip.Dispose(); }
        base.Dispose(disposing);
    }
}
