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
    public int Width, Height;      // pixels of a picture or video as it is shown (0 = not known yet, -1 = it has none); see MediaSize
    public byte Orient;            // its EXIF orientation (0 = not known)
    public string? Folder;  // search results: folder of the item relative to the search root ("" = directly in it)

    public void Rename(string name)      // sets Name, Stem and Ext (IsDir must be known: a folder has no extension)
    {
        Name = Stem = name; Ext = "";
        int i = IsDir ? -1 : name.LastIndexOf('.');
        if (i > 0 && i < name.Length - 1) { Stem = name[..i]; Ext = name[(i + 1)..]; }
    }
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

    private readonly PaneList _list = new();
    private List<Entry> _items => _list.Items;
    private int _cursor { get => _list.Cursor; set => _list.Cursor = value; }
    private readonly Navigation _nav;
    private PaneLocation _loc = PaneLocation.ThisPc;      // where this panel is; _path = its path
    private string _path => _loc.Path;
    private readonly Viewport _view;
    private int _top => _view.Top;
    private bool _inCloud;
    private IDisposable? _loadBusy;      // indicator of the listing in progress
    private long _free = -1;
    private double _fwdT, _viewT;                                      // 0..1: how far the forward button and the view button (tiles) have slid in
    private readonly System.Windows.Forms.Timer _fwdTimer = new() { Interval = 15 };
    private void SyncFwd()
    {
        if (!IsHandleCreated) { _fwdT = _nav.Forward.Count > 0 ? 1 : 0; _viewT = _canTiles ? 1 : 0; return; }
        if (!_fwdTimer.Enabled) _fwdTimer.Start();
    }
    private void FwdTick()
    {
        double target = _nav.Forward.Count > 0 ? 1 : 0, view = _canTiles ? 1 : 0;
        _fwdT = target > _fwdT ? Math.Min(target, _fwdT + 0.16) : Math.Max(target, _fwdT - 0.16);
        _viewT = view > _viewT ? Math.Min(view, _viewT + 0.16) : Math.Max(view, _viewT - 0.16);
        if (_fwdT == target && _viewT == view) _fwdTimer.Stop();
        Relayout(); Invalidate(new Rectangle(0, 0, Width, _barH));
    }
    // The address bar animates when the place changes, a Wipe with a soft edge on the part that changed only: an added part is uncovered from the left,
    // a removed one is covered from the right; when both, first the old part goes, then the new one comes. The crumb where they meet changes its colour meanwhile.
    // Only the bar is repainted, by time (not by frames counted), so a slow machine skips frames instead of falling behind.
    private double _slide = 1; private int _slideCommon, _slideOld, _slideNew; private PaneLocation _slideFrom = PaneLocation.ThisPc;
    private long _slideStart; private int _slideMs; private System.Windows.Forms.Timer? _slideTimer;
    private const int SlideMs = 230;
    private void SlideFrom(PaneLocation from, PaneLocation to)
    {
        if (!IsHandleCreated || !Visible || _search || (_edit.Visible && !_renaming) || PaneLocation.Same(from.Path, to.Path)) return;
        _slideFrom = from;
        var a = from.Crumbs(); var b = to.Crumbs(); _slideCommon = 0;
        while (_slideCommon < a.Count && _slideCommon < b.Count && PaneLocation.Same(a[_slideCommon].Path, b[_slideCommon].Path)) _slideCommon++;
        _slideOld = a.Count; _slideNew = b.Count;
        _slideMs = a.Count > _slideCommon && b.Count > _slideCommon ? SlideMs * 3 / 2 : SlideMs;
        _slide = 0; _slideStart = Environment.TickCount64;
        if (_slideTimer == null)
        {
            _slideTimer = new() { Interval = 10 };
            _slideTimer.Tick += (_, _) =>
            {
                _slide = Math.Min(1, (Environment.TickCount64 - _slideStart) / (double)_slideMs);
                if (_slide >= 1) _slideTimer!.Stop();
                Invalidate(_rAddr);
            };
        }
        _slideTimer.Start();
    }
    private readonly Dictionary<string, string> _lastFocus = new(StringComparer.OrdinalIgnoreCase);
    private Regex? _filter;
    private string _filterText = "";

    public string SortKey { get => _list.SortKey; set => _list.SortKey = value; }
    public bool SortDesc { get => _list.SortDesc; set => _list.SortDesc = value; }
    public bool ShowHidden { get; set; } = true;
    public string Path => _path;
    public IReadOnlyList<Entry> Items => _items;
    public Entry? Current => _list.Current;
    public bool Editing => _edit.Visible || _sbox.Focused;
    public bool QuickActive => _qs.Length > 0;
    public bool ContextOnItem { get; private set; }
    public string FilterText => _filterText;
    public bool InCloud => _inCloud;
    // inside a .zip archive: (archive file, folder inside it with '/' separators)
    public PaneLocation Where => _loc;
    public (string Zip, string Inner)? ZipInfo => _loc.Archive;
    public bool InZip => _loc.Kind == LocationKind.Zip;
    public bool InOnline => _loc.Kind == LocationKind.Online;                // a folder of the online OneDrive (onedrive:\...)

    private Font _font = null!, _small = null!, _icons = null!, _iconsSmall = null!;
    private int _rowH, _hdrH, _barH, _statH, _icon, _btn, _radius;
    private bool _statusShown;
    private int _xPath, _wPath;                         // search results: relative folder of each hit, in its own column when there is room
    private int _xStatus, _wStatus, _xGit, _wGit, _xNameEnd;      // OneDrive status column: right of Ext, the name ends where Ext starts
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
    private string _msg = ""; private bool _kept;
    private readonly System.Windows.Forms.Timer _msgTimer = new() { Interval = 4000 };
    private readonly System.Windows.Forms.Timer _watchTimer = new() { Interval = 400 };
    private readonly FolderWatch _watch;
    private readonly List<(Rectangle R, string Path)> _crumbs = new();
    private int _hoverCrumb = -1, _hoverBtn = -1;
    private bool _dragThumb, _hoverThumb;
    private int _dragY, _dragTop;
    private Point _dragFrom; private string? _dragItem;      // left button went down on a row: dragging the files out of the window starts after a few pixels

    public PaneView()
    {
        _watch = new(() => { if (IsHandleCreated) BeginInvoke(() => { if (!_watchTimer.Enabled) _watchTimer.Start(); }); });
        _view = new(() => _items.Count, () => VisRows, () => _cursor);
        _nav = new(path => { bool hidden = ShowHidden; var filter = _filter; return Task.Run(() => PaneLocation.Of(path).List(hidden, filter)); }, path => Task.Run(() => PaneLocation.Nearest(path)));
        _nav.Arrived += a => { if (!IsDisposed) OnArrived(a); };
        _nav.Failed += m => ShowMessage(m, keep: true);
        _nav.Waiting += path => { _loadBusy?.Dispose(); _loadBusy = path != null && OnlinePath.Is(path) ? Busy("Loading from " + OnlinePath.TitleOf(path) + "…") : null; };
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        Metrics();
        Controls.Add(_edit);
        InitSearch();
        _fwdTimer.Tick += (_, _) => FwdTick();
        InitEditEvents();
        InitTips();
        _edit.KeyDown += EditKey;
        _edit.GotFocus += (_, _) => Activated?.Invoke(this);
        _edit.LostFocus += (_, _) => { if (!_closing) WhenLeft(_edit, () => CancelEdit(false)); };
        _msgTimer.Tick += (_, _) => { _msgTimer.Stop(); _msg = ""; Invalidate(); };
        _watchTimer.Tick += (_, _) => { _watchTimer.Stop(); Refresh2(); };
        ShellIcons.Loaded += () => { if (IsHandleCreated) Invalidate(); };
        InitPreview();
        Theme.Changed += () => { ApplyEditTheme(); Invalidate(); _pop?.Invalidate(); _rnPop?.Invalidate(); };
    }

    // ---- metrics ------------------------------------------------------------------------------------------------
    private int Px(float v) => (int)Math.Round(v * DeviceDpi / 96f);

    // Fonts are replaced, never disposed: the inline editor may still hold the old one (a disposed font made its handle creation throw).
    private void Metrics()
    {
        float s = DeviceDpi / 96f;
        _font = Ui.Font(13f * s); _small = Ui.Font(12f * s); _icons = Ui.IconFont(14f * s); _iconsSmall = Ui.IconFont(10f * s); _iconsBig = Ui.IconFont(30f * s);
        _rowH = Px(26); _hdrH = Px(28); _barH = Px(46); _statH = Px(28); _icon = Px(16); _btn = Px(30); _radius = Px(8);
        _wStatus = Px(56); _wGit = Px(40); _wExt = Px(56); _wSize = Px(74); _wBytes = Px(92); _wDate = Px(96); _wTime = Px(52); _wAttr = Px(46);
        ApplyEditTheme();
    }

    private void ApplyEditTheme()
    {
        var p = Theme.P;
        _edit.Font = _font;
        _edit.BackColor = _sbox.BackColor = p.Field;
        _edit.ForeColor = _sbox.ForeColor = p.Text;
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Metrics(); Relayout(); RegisterDrop(); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); Metrics(); Relayout(); Invalidate(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); _view.Keep(); }

    // Column visibility (shared by both panels, chosen from the header's context menu); narrow panels drop columns on their own.
    public bool ColStatus = true, ColGit = true;
    public bool ColExt = true, ColSize = true, ColBytes, ColDate = true, ColTime = true, ColAttr;
    public event Action<PaneView, Point>? ColumnsRequested;
    public void ApplyColumns() { Relayout(); Invalidate(); }
    // Columns drop out from the right (Attr, Time, Date, Bytes, [Path in results], Size, Status, Ext) until the name keeps at least MinName.
    [Flags] private enum Cols { Ext = 1, Status = 2, Size = 4, Bytes = 8, Date = 16, Time = 32, Attr = 64, Path = 128, Git = 256 }
    private Cols _cols;
    private bool ShowAttr => (_cols & Cols.Attr) != 0;
    private bool ShowTime => (_cols & Cols.Time) != 0;
    private bool ShowDate => (_cols & Cols.Date) != 0;
    private bool ShowSize => (_cols & Cols.Size) != 0;          // friendly size (KB / MB)
    private bool ShowBytes => (_cols & Cols.Bytes) != 0;        // exact byte count
    // a vertical scrollbar takes its own strip instead of covering the right end of the rows
    private int Gutter => Tiles ? 0 : _items.Count > VisRows ? Px(12) : 0;
    private bool ShowExt => (_cols & Cols.Ext) != 0;
    private bool ShowStatus => (_cols & Cols.Status) != 0;
    private bool ShowPath => (_cols & Cols.Path) != 0;
    private bool ShowGit => (_cols & Cols.Git) != 0;

    private Cols WantedCols()
    {
        bool results = InResults;
        var want = (ColExt && !results ? Cols.Ext : 0) | (results ? Cols.Path : 0) | (ColStatus && (_inCloud || InOnline) && !results ? Cols.Status : 0) | (ColGit && _git != null && !results ? Cols.Git : 0) | (ColSize ? Cols.Size : 0)
            | (ColBytes ? Cols.Bytes : 0) | (ColDate ? Cols.Date : 0) | (ColTime ? Cols.Time : 0) | (ColAttr ? Cols.Attr : 0);
        int room = Width - Px(20) - Gutter - Px(26) - Px(260);
        var order = new (Cols c, int w)[] { (Cols.Ext, _wExt), (Cols.Status, _wStatus), (Cols.Git, _wGit), (Cols.Size, _wSize), (Cols.Path, Px(150)), (Cols.Bytes, _wBytes), (Cols.Date, _wDate), (Cols.Time, _wTime), (Cols.Attr, _wAttr) };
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
        _xGit = ShowGit ? x - _wGit : x; if (ShowGit) x = _xGit;
        _statusShown = ShowStatus; _xStatus = _statusShown ? x - _wStatus : x; if (_statusShown) x = _xStatus;
        _xPath = ShowPath ? x - _wPath : x; if (ShowPath) x = _xPath;
        _xExt = ShowExt ? x - _wExt : x; _xNameEnd = _xExt;
        int by = (_barH - _btn) / 2, bx = Px(8);
        _rBack = new Rectangle(bx, by, _btn, _btn);
        _rFwd = new Rectangle(bx + _btn + Px(2), by, _btn, _btn);
        int ax = _rFwd.X + (int)Math.Round(_btn * _fwdT) + Px(6);      // the address bar slides as the forward button appears / disappears
        _rView = new Rectangle(Width - Px(8) - _btn, by, _btn, _btn);      // the view button, right of the address bar: it slides in the same way (the bar makes room)
        int right = Width - Px(8) - (int)Math.Round((_btn + Px(6)) * _viewT);
        _rAddr = new Rectangle(ax, by, Math.Max(Px(40), right - ax), _btn);
        _rPlaces = new Rectangle(_rAddr.X + Px(3), _rAddr.Y + Px(3), _icon + Px(12), _rAddr.Height - Px(6));     // the folder icon doubles as the places button
        _rCopy = new Rectangle(_rAddr.Right - Px(30), _rAddr.Y, Px(28), _rAddr.Height);      // copy-path button, hover only
        for (int i = 0; i < 3; i++) _rOpt[i] = new Rectangle(_rAddr.Right - Px(2) - Px(28) * (3 - i), _rCopy.Y, Px(28), _rCopy.Height);      // at the right end of the box
        PlaceSearchBox();
    }

    private int RowsTop => _barH + _hdrH;
    private int RowsHeight => Math.Max(0, Height - RowsTop - _statH);
    private int VisRows => Math.Max(1, RowsHeight / _rowH);

    // ---- focus / activation -------------------------------------------------------------------------------------
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Activated?.Invoke(this); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    private bool Active => ContainsFocus;
    private bool InBox => _sbox.Visible && _sbox.Focused;      // the address / search box has the keys: the cursor row is only outlined

    // The user went on from this box to something else in the window. Another window in front does not count: what was typed waits for the way back.
    private void WhenLeft(TextBox box, Action then)
    {
        if (IsHandleCreated) BeginInvoke(() => { if (!IsDisposed && box.Visible && !box.Focused && FindForm()?.ContainsFocus == true) then(); });      // (only now the focus is where it goes)
    }

    public void ShowMessage(string m, bool keep = false) { _msg = m; _kept = keep; _msgTimer.Stop(); if (!keep) _msgTimer.Start(); Invalidate(); }
    public void ShowMessage(Exception ex) => ShowMessage(ex.Message, ex is OnlineException);      // a failed connection stays in the status bar until the user does something else
    private void ForgetKept() { if (!_kept) return; _kept = false; _msg = ""; Invalidate(); }

    // ---- navigation / loading -----------------------------------------------------------------------------------
    public void Navigate(string path, string? focus = null, bool push = true)
    {
        ForgetKept(); CancelEdit(false);
        if (!InResults) EndSearch(false);      // results stay until the place has opened
        _nav.Go(path, focus, push ? Here() : null);
    }

    // The first place of the panel (a saved one may be gone). An online folder opens at once, empty, and fills when OneDrive answers.
    public void Start(string path, string otherwise)
    {
        if (OnlinePath.Is(path)) Show(path, new(), -1, null);
        _nav.Start(path, otherwise, shown: OnlinePath.Is(path));
    }

    // Something new is at `full`: when the panel still shows that folder, the cursor goes there (rename: its name can be edited at once).
    public void Arrived(string full, bool rename = false)
    {
        var dir = PaneLocation.ParentOf(full) ?? "";
        if (!InResults && !_nav.Going && PaneLocation.Same(dir, _path)) _nav.Refresh(OnlinePath.Leaf(full), rename);
        else ShowMessage($"Created {OnlinePath.Leaf(full)} in {dir}");
    }

    // Something may have changed on disk (removed: what Twin deleted or moved away). Reload is what the user asks for.
    public void Refresh2(IReadOnlyCollection<string>? removed = null) { if (removed != null) _made.RemoveAll(m => removed.Contains(OnlinePath.Join(m.Dir, m.E.Name))); if (_results is { } r) { DropGone(r, removed); return; } _nav.Refresh(); }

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
        foreach (var v in _nav.Back) if (v.Search == null && v.Path.Length > 0 && seen.Add(v.Path)) yield return v.Path;
    }

    // ---- new items on OneDrive: in the list from the moment they are named, while the request runs and until the server lists them too ----
    private sealed class Made { public string Dir = ""; public Entry E = null!; public long Done; }      // Done: when the request was finished (0 = still running)
    private readonly List<Made> _made = new();
    private System.Windows.Forms.Timer? _madeTimer;

    // A listing has come: what it does not know yet is added to it, and it is asked again in a moment. For a minute and a half at most.
    private void AddMade(string path, List<Entry> items)
    {
        _made.RemoveAll(m => PaneLocation.Same(m.Dir, path) && items.Any(x => x.Name.Equals(m.E.Name, StringComparison.OrdinalIgnoreCase)) || m.Done != 0 && Environment.TickCount64 - m.Done > 90_000);
        var here = _made.Where(m => PaneLocation.Same(m.Dir, path)).ToList();
        items.AddRange(here.Select(m => m.E));
        if (!here.Any(m => m.Done != 0)) return;
        if (_madeTimer == null) { _madeTimer = new() { Interval = 2500 }; _madeTimer.Tick += (_, _) => { _madeTimer.Stop(); if (InOnline && !InResults && _made.Count > 0) _nav.Refresh(); }; }
        _madeTimer.Stop(); _madeTimer.Start();
    }

    private void OnArrived(Navigation.Arrival a)
    {
        if (_made.Count > 0) AddMade(a.Path, a.Items);
        if (a.Refreshed)
        {
            if (InResults) return;
            _dirGen++;
            _list.Renew(Shape(a.Path, a.Items));
            _free = a.Free; _loc = PaneLocation.Of(a.Path);
            StartGit(a.Path);      // (a file changed, or Ctrl+R: git may say something else now)
            bool there = a.Focus != null && _list.Focus(a.Focus);
            if (there) EnsureVisible(); else _view.Keep();
            Relayout(); Invalidate();
            if (_tiles && _items.Count == 0) LeaveTiles();      // the last picture is gone
            UpdateCanTiles();
            if (!_watch.On) Watch();
            Navigated?.Invoke(this);
            if (there && a.Rename && IsHandleCreated) BeginInvoke(() => { if (Current is { } c && PaneList.Key(c) == a.Focus) BeginRename(false); });
            return;
        }
        CancelEdit(false);      // a name being edited belongs to the folder that is left
        EndSearch(false);
        Show(a.Path, a.Items, a.Free, a.Focus);
        if (a.Visit is { Search: { } q } v)      // back in the results of a search: it runs again
        {
            SetSearchOptions(q.Sub, q.Content, q.Exact);
            BeginSearch(q.Text);
            _focusHit = v.Focus;
        }
    }

    private static List<Entry> WithUp(string path, List<Entry> items)
    {
        if (PaneLocation.ParentOf(path) != null) items.Insert(0, new Entry { IsUp = true, IsDir = true, Name = "..", Stem = ".." });
        return items;
    }

    private void Show(string path, List<Entry> items, long free, string? focus)
    {
        if (Current is { Folder: null } c && !PaneLocation.Same(path, _path)) _lastFocus[_path] = c.Name;
        if (_tiles) Thumbs.Want(this, new());
        _tiles = false; _savedAll = null;      // (another place: the list again; the view button follows what the new list holds)
        _dirGen++; _counting.Cancel(); _counting = new(); _sizing = new();
        var before = _loc;
        _loc = PaneLocation.Of(path); _free = free; _qs = "";
        SlideFrom(before, _loc);
        _inCloud = path.Length > 0 && Places.IsCloud(path);
        StartGit(path);
        _list.Show(WithUp(path, items), focus ?? _lastFocus.GetValueOrDefault(path));
        _view.Center();
        Watch();
        UpdateCanTiles(); Relayout(); SyncFwd();
        Invalidate();
        Navigated?.Invoke(this);
    }

    // ---- git ---------------------------------------------------------------------------------------------------
    // What git says about the folder shown (null: no git, or the folder is not in a repository). Asked in the background after every listing; what was known stays
    // on screen until the answer is there, but not when the panel went to another folder.
    private GitState? _git; private string _gitPath = ""; private int _gitGen;
    public GitState? GitInfo => _git;

    private void StartGit(string path)
    {
        int gen = ++_gitGen;
        bool local = Git.Available && path.Length > 0 && _loc.Kind == LocationKind.Folder;
        if (!local || !PaneLocation.Same(path, _gitPath)) { if (_git != null) { _git = null; } }
        _gitPath = path;
        if (!local) return;
        Task.Run(() => Git.Read(path)).ContinueWith(t =>
        {
            if (!IsHandleCreated || IsDisposed) return;
            var found = t.IsCompletedSuccessfully ? t.Result : null;
            BeginInvoke(() => { if (gen != _gitGen) return; bool had = _git != null; _git = found; if (had != (found != null)) Relayout(); Invalidate(); });
        });
    }

    public GitMark GitMarkOf(Entry e) => _git == null || e.IsUp || e.IsDrive || e.IsNew || InResults ? GitMark.None : _git.Of(e.Name);

    private void DrawGitMark(Graphics g, Palette p, Rectangle r, GitMark m)
    {
        // the same light look as the OneDrive marks: a ring and a sign in the same colour, all of one size
        var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
        var c = m switch { GitMark.Clean => p.Green, GitMark.Changed => p.Amber, GitMark.New => p.Blue, _ => p.Danger };
        float w = Math.Max(1f, Px(1)), cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, u = r.Width / 10f;
        using (var ring = new Pen(c, w)) g.DrawEllipse(ring, r.X + .5f, r.Y + .5f, r.Width - 1, r.Height - 1);
        using var pen = new Pen(c, Math.Max(1f, DeviceDpi / 96f * 1.2f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        if (m == GitMark.Clean) g.DrawLines(pen, new[] { new PointF(cx - 2.3f * u, cy + .1f * u), new PointF(cx - .6f * u, cy + 1.9f * u), new PointF(cx + 2.4f * u, cy - 1.8f * u) });
        else if (m == GitMark.New) { g.DrawLine(pen, cx - 2.3f * u, cy, cx + 2.3f * u, cy); g.DrawLine(pen, cx, cy - 2.3f * u, cx, cy + 2.3f * u); }
        else if (m == GitMark.Conflict) { g.DrawLine(pen, cx - 1.9f * u, cy - 1.9f * u, cx + 1.9f * u, cy + 1.9f * u); g.DrawLine(pen, cx - 1.9f * u, cy + 1.9f * u, cx + 1.9f * u, cy - 1.9f * u); }
        else { g.DrawLine(pen, cx, cy - 2.6f * u, cx, cy + .6f * u); using var dot = new SolidBrush(c); g.FillEllipse(dot, cx - .7f * u, cy + 1.7f * u, 1.4f * u, 1.4f * u); }
        g.SmoothingMode = old;
    }

    private void Watch() => _watch.Show(_loc.CanWatch && !_away ? _path : null);

    // Not on the screen (only one panel is shown): the folder is not watched, and read again when the panel comes back.
    private bool _away;
    public bool Away { set { if (value == _away) return; _away = value; Watch(); if (!value) Refresh2(); } }

    public void GoUp()
    {
        var up = _loc.Parent;
        if (up == null) return;
        string leaf = up.Length == 0 ? _path : System.IO.Path.GetFileName(_path.TrimEnd('\\'));
        Navigate(up, leaf);
    }

    public void GoRoot() { if (_loc.Root is { } root) Navigate(root); }

    public event Action<PaneView, Point, bool>? HistoryRequested;     // (pane, screen point, back?)
    // nearest first, each folder or search once (and not the current folder); Index = position in the raw stack for GoHistory
    public List<(string Label, int Index)> HistoryList(bool back)
    {
        var res = new List<(string, int)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!InResults) seen.Add(new Navigation.Visit(_path).Label);
        int i = 0;
        foreach (var v in (back ? _nav.Back : _nav.Forward)) { if (seen.Add(v.Label)) res.Add((v.Label, i)); i++; }
        return res;
    }

    // Jump to the n-th entry (0 = nearest) of the back or forward list, once that place has opened.
    public void GoHistory(bool back, int n)
    {
        ForgetKept(); CancelEdit(false);
        _nav.Jump(back, n, Here());
    }

    public void GoBack() { if (_search) EndSearch(true); else GoHistory(true, 0); }      // in a search Back closes it
    public void GoForward() => GoHistory(false, 0);

    public string PathOf(Entry e) => e.IsDrive ? e.Name : (e.Folder != null ? System.IO.Path.Combine(_path, e.Folder, e.Name) : System.IO.Path.Combine(_path, e.Name)) is var p && _loc.Kind == LocationKind.Folder ? Native.Exact(p) : p;

    public void Open(Entry? e)
    {
        if (e == null) return;
        if (e.IsUp) { GoUp(); return; }
        var full = PathOf(e);
        if (e.IsDir) { Navigate(full, ".."); return; }
        if (InOnline) { OpenCopy("Downloading " + e.Name + "…", () => OnlineServices.Of(full).CopyToOpen(full, e.Time)); return; }
        if (!InZip && e.Ext.Equals("zip", StringComparison.OrdinalIgnoreCase)) { Navigate(full, ".."); return; }
        if (ZipInfo is { } zi) { var inner = ZipEntryOf(e); OpenCopy("Extracting " + e.Name + "…", () => ZipOps.CopyToOpen(zi.Zip, inner)); return; }
        try { Native.Open(full, _path); }
        catch (Exception ex) { ShowMessage(ex); }
    }

    // The name inside the archive of an item shown here (a search hit lies in a folder below the one searched).
    public string ZipEntryOf(Entry e) => string.Join('/', new[] { ZipInfo!.Value.Inner, e.Folder?.Replace('\\', '/') ?? "", e.Name }.Where(p => p.Length > 0));

    // Enter on a file online or in an archive: a temporary copy opens with its program (read-only: changes do not go back)
    private async void OpenCopy(string text, Func<string> copy)
    {
        using var busy = Busy(text);
        try { var tmp = await Task.Run(copy); Native.Open(tmp, System.IO.Path.GetDirectoryName(tmp)!); }
        catch (Exception ex) { ShowMessage(ex); }
    }

    // Ctrl+Shift+arrow, link target: put the cursor on a file (going to its folder first).
    public void Locate(string full)
    {
        var dir = System.IO.Path.GetDirectoryName(full); var name = System.IO.Path.GetFileName(full);
        if (dir == null) return;
        if (_nav.Started && !InResults && PaneLocation.Same(dir, _path)) { SelectByName(name); return; }
        Navigate(dir, name);
    }

    private void SelectByName(string name)
    {
        int i = _list.Find(name);
        if (i < 0) { ShowMessage("Not in the list (hidden or changed): " + name); return; }
        _cursor = i; _qs = "";
        if (!_items[i].IsUp && !_items[i].IsDrive) _items[i].Sel = false;
        EnsureVisible(); Invalidate();
    }

    // ---- sorting ------------------------------------------------------------------------------------------------
    public void SetSort(string key, bool toggle)
    {
        if (toggle && SortKey == key) SortDesc = !SortDesc;
        else { SortKey = key; SortDesc = false; }
        _list.Sort();
        EnsureVisible(); Invalidate(); Navigated?.Invoke(this);
    }

    // ---- selection ----------------------------------------------------------------------------------------------
    public List<Entry> Targets() => _list.Targets();
    private static bool Selectable(Entry e) => PaneList.Selectable(e);
    public void ClearSelection() { _list.Unmark(); Invalidate(); }
    public void RestoreSelection() { _list.Remark(); Invalidate(); }

    public void MarkWhere(Func<Entry, bool> pred)
    {
        foreach (var e in _items) if (Selectable(e) && !e.IsDir) e.Sel = pred(e);
        Invalidate();
    }

    private void Toggle(Entry e) { if (Selectable(e)) e.Sel = !e.Sel; }

    // Several masks: "*.jpg;*.png" (a space can be a part of a name)
    internal static Regex MaskRegex(string mask)
    {
        var parts = mask.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(m => m == "*.*" ? "*" : m).Select(m => "^" + Regex.Escape(m).Replace("\\*", ".*").Replace("\\?", ".") + "$");
        return new Regex(string.Join("|", parts), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private void SelectByMask(bool select)
    {
        var f = FindForm();
        var m = DarkDialog.Prompt(f!, select ? "Select" : "Deselect", select ? "Select files matching (e.g. *.txt;*.md):" : "Deselect files matching:", "*.*");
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

    private CancellationTokenSource _counting = new();      // folder sizes of the place that is shown
    private HashSet<string> _sizing = new(StringComparer.OrdinalIgnoreCase);      // the folders being counted

    public async void CalcDirSize(Entry e)
    {
        if (!e.IsDir || e.IsUp || e.IsDrive || InZip || InOnline || e.DirSize == FolderSize.Counting) return;
        var full = PathOf(e); var stop = _counting.Token; var sizing = _sizing;
        sizing.Add(full); e.DirSize = FolderSize.Counting; Invalidate();
        long total;
        try { total = await Task.Run(() => FolderSize.Of(full, stop), stop); } catch (OperationCanceledException) { return; }
        if (stop.IsCancellationRequested) return;
        sizing.Remove(full);
        if (_items.Find(x => x.IsDir && !x.IsUp && PathOf(x) == full) is { } now) now.DirSize = total;      // the list may have been read again since
        foreach (var x in _items) if (x.DirSize == FolderSize.Counting && !sizing.Contains(PathOf(x))) x.DirSize = -1;      // renamed meanwhile
        Invalidate();
    }

    public void CalcDirSizes(bool selectedOnly)
    {
        if (selectedOnly && !_items.Any(e => e.IsDir && e.Sel)) selectedOnly = false;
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
        if (InOnline) return Cloud.Online;      // nothing of it is on this device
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
        ForgetKept(); _cursor = Math.Clamp(i, 0, _items.Count - 1);
        _qs = "";
        EnsureVisible(); Invalidate();
    }

    // Shift+arrows / Home / End / PgUp / PgDn: select (or unselect, if the focused item is already selected) the items passed over.
    private void ShiftMove(int target, bool inclusive)
    {
        if (_items.Count == 0) return;
        ForgetKept(); int a = _cursor; target = Math.Clamp(target, 0, _items.Count - 1);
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

    private void EnsureVisible() { if (Tiles) Grid.Reveal(_cursor); else _view.Follow(); }
    private void Scroll(int rows) { if (Tiles) Grid.ScrollBy(rows * (Grid.Wish + Grid.Gap)); else _view.Scroll(rows); Invalidate(); }

    // ---- keyboard -----------------------------------------------------------------------------------------------
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_edit.Visible && keyData is Keys.Tab or (Keys.Shift | Keys.Tab)) { if (_ses != null) { _ses.Key(EditSession.EditKey.Tab); ShowSession(); } return true; }      // Tab confirms the suggestion, it does not leave the editor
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
                EndSearch(true);      // Backspace on the list: back to the folder that was searched (the box is for typing)
                return true;
            }
        }
        if (k == Keys.Escape && _qs.Length > 0) { _qs = ""; Invalidate(); return true; }
        // type-ahead that found nothing + Enter: carry the phrase over to a real search in this folder
        if (k == Keys.Enter && !ctrl && !alt && !shift && _qs.Length > 0 && !InZip && !_search
            && !_items.Any(x => !x.IsUp && x.Name.StartsWith(_qs, Search.Same)))
        { var q = _qs; _qs = ""; BeginSearch(q); Focus(); return true; }      // the keys stay with the list
        if (k == Keys.Back && _qs.Length > 0 && !ctrl && !alt && !shift) { _qs = _qs[..^1]; QuickFind(); return true; }
        if (k == Keys.Space && _qs.Length > 0 && !ctrl && !alt) return false;   // goes to KeyPress
        if (Tiles && !ctrl && !alt && TileKey(k, shift)) return true;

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
                case Keys.Apps: ContextOnItem = true; ContextRequested?.Invoke(this, ContextAnchor(), ContextKind.Quick); return true;
            }
            if (shift && k == Keys.F10) { ContextOnItem = true; ContextRequested?.Invoke(this, ContextAnchor(), ContextKind.Full); return true; }
            // Shift+A..Z = change drive (only while no quick search is running, so capitals still work in the search)
            if (shift && _qs.Length == 0 && k >= Keys.A && k <= Keys.Z)
            {
                var root = ((char)k) + ":\\";
                if (Environment.GetLogicalDrives().Contains(root, StringComparer.OrdinalIgnoreCase)) { Navigate(root); return true; }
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
                case Keys.F10: if (shift) { ContextRequested?.Invoke(this, ContextAnchor(), ContextKind.Directory); return true; } break;
            }
        }
        if (ctrl && alt && k == Keys.Insert) { if (_path.Length > 0) Clipboard.SetText(_path); return true; }
        return false;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);

    public void ShowProps()
    {
        var c = Current; var h = FindForm()!.Handle;
        if (c != null && !c.IsUp) Native.Properties(h, PathOf(c)); else if (_path.Length > 0) Native.Properties(h, _path);
    }

    public void CopyNames(bool full)
    {
        var t = Targets();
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
            else if (File.Exists(target)) Locate(target);
            else ShowMessage("Link target not found");
        }
        catch (Exception ex) { ShowMessage(ex); }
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
            int i = _items.FindIndex(x => !x.IsUp && x.Name.StartsWith(_qs, Search.Same));
            if (i >= 0) { _cursor = i; EnsureVisible(); }
        }
        Invalidate();
    }

    private Point ContextAnchor()
    {
        if (Tiles) { var t = TileRect(_cursor); return PointToScreen(new Point(t.X + t.Width / 2, Math.Clamp(t.Bottom, RowsTop, Height))); }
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
        _nav.Hold();      // the rows stay where they are while a name is typed
        Invalidate();
    }

    // F2: the item under the cursor, or all marked items at once (one mask); marked = false renames only the cursor item
    public void BeginRename() => BeginRename(true);
    public void BeginRename(bool marked)
    {
        if (Current is not { IsUp: false, IsDrive: false } c) return;
        var several = marked ? _items.Where(x => x.Sel && Selectable(x)).ToList() : new List<Entry>();
        if (several.Count > 1) { BeginMultiRename(several); return; }
        _renaming = true; EnsureVisible();
        ShowEdit(EditRect());
        StartSession(EditSession.RenameOneItem(RnContext(new List<Entry> { c })));
    }

    private Entry? _newEntry;
    private bool _closing;

    // F7: a placeholder folder row at the top of the list, named in place (Enter creates it, Esc discards it).
    public void BeginNewFolder() => BeginNewItem(new List<NewChoice> { new() { Label = "Folder", Icon = ShellIcons.FolderIcon(), IsFolder = true } });

    public List<Entry> Marked() => _list.Marked;

    // a placeholder row at the top of the list, named in place (Enter creates it, Esc discards it)
    private void BeginNew(string name)
    {
        if (_path.Length == 0) return;
        LeaveTiles();
        ForgetKept(); CancelEdit(false);
        var ne = new Entry { IsDir = true, IsNew = true, Name = name, Stem = name };
        int at = _items.Count > 0 && _items[0].IsUp ? 1 : 0;
        _items.Insert(at, ne); _newEntry = ne; _cursor = at; _renaming = true; _qs = "";
        EnsureVisible(); Invalidate();
        int y = RowsTop + (_cursor - _top) * _rowH;
        ShowEdit(new Rectangle(Px(30), y, Math.Max(Px(120), _xNameEnd - Px(34)), _rowH));
        _edit.Text = name;
        _edit.SelectAll();
    }

    // ---- naming a new item: the editing session decides (EditSession.cs), this only shows it and carries out what Enter comes to ----
    private EditSession? _ses;      // the session of the new item being named; null otherwise
    private bool _writing;      // the editor is being written to from the session: its change events are not the user's
    public event Action<string, bool>? PatternUsed;      // (pattern, folder?) a new item was named with variables
    public event Action<string, bool>? PatternForgotten;      // (pattern, folder?) its × or Shift+Del
    private NewPopup? _pop;

    public void BeginNewItem(List<NewChoice> choices, IReadOnlyList<string>? folderPatterns = null, IReadOnlyList<string>? filePatterns = null)
    {
        if (_path.Length == 0) return;
        ForgetKept(); CancelEdit(false);
        string folder = _path; bool online = InOnline;
        var ses = EditSession.NewItem(new(folder, online,
            () => _items.Where(e => !e.IsUp && e != _newEntry).Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase),
            n => !online && System.IO.Path.Exists(System.IO.Path.Combine(folder, n)),
            choices, folderPatterns ?? Array.Empty<string>(), filePatterns ?? Array.Empty<string>()));
        BeginNew(ses.Text);
        StartSession(ses);
    }

    private void InitEditEvents()
    {
        _edit.TextChanged += (_, _) => { if (_ses != null && !_writing) { _ses.Typed(_edit.Text, _edit.SelectionStart, _edit.SelectionLength); ShowSession(); } };
        _edit.KeyUp += (_, _) => NewMoved();
        _edit.MouseUp += (_, _) => NewMoved();
    }
    private void NewMoved() { if (_ses == null || _writing) return; _ses.Moved(_edit.Text, _edit.SelectionStart, _edit.SelectionLength); ShowSession(); }

    // What the session offers, shown: the editor's text and selection, then the popups. A new item shows the types (and the type of the new row) or the
    // variables of an open "[", renaming the variables or the remembered names and the preview of the new names.
    private void ShowSession()
    {
        if (_ses == null || _rnPop == null) return;
        foreach (var (pattern, folder) in _ses.TakeForgotten()) PatternForgotten?.Invoke(pattern, folder);
        var v = _ses.View;
        _writing = true;
        try
        {
            if (_edit.Text != v.Text) _edit.Text = v.Text;
            if (_edit.SelectionStart != v.SelStart || _edit.SelectionLength != v.SelLen) _edit.Select(v.SelStart, v.SelLen);
        }
        finally { _writing = false; }
        if (_ses.Mode == EditSession.Kind.Address) return;      // the text only
        var at = _edit.RectangleToScreen(_edit.ClientRectangle);
        if (_ses.Mode != EditSession.Kind.NewItem)
        {
            _rnPop.SetState(v.Vars.ToList(), v.VarSel, v.Preview.Select(p => new RenamePopup.Prev(p.Old, p.New, p.Bad)).ToList(), v.More, v.Hint, v.Pats.ToList(), v.PatSel);
            _rnPop.PlaceAt(at, Px(380));
            return;
        }
        if (_pop == null) return;
        if (_newEntry != null && v.Shape is { } shape && (_newEntry.IsDir != shape.IsFolder || _newEntry.Ext != (shape.IsFolder ? "" : shape.Ext)))
        {
            _newEntry.IsDir = shape.IsFolder; _newEntry.Ext = shape.IsFolder ? "" : shape.Ext; Invalidate();
        }
        bool vars = v.Vars.Count > 0;
        if (vars) { _rnPop.SetState(v.Vars.ToList(), v.VarSel, new(), 0, v.Note); _rnPop.PlaceAt(at, Px(380)); }
        else { _pop.SetItems(v.Rows.ToList(), v.RowSel); _pop.SetNote(v.Note, v.NoteBad); _pop.PlaceAt(at, Px(300)); }
        Form show = vars ? _rnPop : _pop, hide = vars ? _pop : _rnPop;
        if (!show.Visible) show.Show(FindForm());
        if (hide.Visible) hide.Hide();
    }

    // A click on the list: the name stays selected (the editor keeps the focus; after the click is through, once more, in case Windows moved it)
    private void PopPicked(int i)
    {
        if (_ses == null) return;
        _ses.PickRow(i); ShowSession();
        BeginInvoke(() => { if (_ses != null && _edit.Visible) { if (!_edit.Focused) _edit.Focus(); var v = _ses.View; _edit.Select(v.SelStart, v.SelLen); } });
    }
    // A remembered name goes from the list and the settings; what is typed stays.
    private void ForgetPattern(int i)
    {
        if (_ses == null) return;
        _ses.Forget(i); ShowSession();
        BeginInvoke(() => { if (_ses != null && _edit.Visible && !_edit.Focused) _edit.Focus(); });
    }
    private void HidePop() { if (_pop != null) { _pop.Picked -= PopPicked; _pop.Hide(); } _ses = null; }

    private void DropNewEntry()
    {
        HidePop();
        if (_newEntry == null) return;
        var e = _newEntry; _newEntry = null;
        _list.Keep(l => l.Remove(e));
    }

    // Enter: the session says what it comes to, this carries it out.
    private void CommitSession(EditSession ses)
    {
        var outcome = ses.Commit();
        if (outcome is EditSession.Refused { KeepOpen: true } stay) { ShowMessage(stay.Message); return; }      // all or none: the editor stays to be corrected
        _closing = true; try { _edit.Visible = false; } finally { _closing = false; }     // hiding fires LostFocus while still "Visible": it must not cancel the commit
        EndRnUi();
        Focus();
        _nav.Release();
        DropNewEntry(); Invalidate();
        if (outcome.Remember is { } r) PatternUsed?.Invoke(r.Pattern, r.Folder);
        switch (outcome)
        {
            case EditSession.Refused refused: ShowMessage(refused.Message); break;
            case EditSession.MakeItem make: MakeNew(make); break;
            case EditSession.RenameOne one: RenameNow(one); break;
            case EditSession.RenameMany many: RenameManyNow(many); break;
            case EditSession.GoTo go: Navigate(go.Dir, go.Focus); break;
            case EditSession.OpenLink link: OnlineLinkEntered?.Invoke(this, link.Link); break;
            case EditSession.Search search: BeginSearch(search.Text); Focus(); break;
        }
    }

    private void MakeNew(EditSession.MakeItem make)
    {
        string text = make.Name; var nc = make.Type;
        try
        {
            if (InOnline) { _ = CreateOnline(text, nc is { IsFolder: false, Make: not null } ? nc : null); return; }
            var full = System.IO.Path.Combine(_path, text);
            if (Directory.Exists(full) || File.Exists(full)) { ShowMessage("Already exists: " + text); _list.Focus(text); EnsureVisible(); return; }
            if (nc is not { IsFolder: false }) Directory.CreateDirectory(full);
            else
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
                if (nc.Pack is { } pack) { pack(full); return; }
                nc.Make?.Invoke(full);
            }
            Arrived(System.IO.Path.Combine(_path, text.Split('\\', '/')[0]));
        }
        catch (Exception ex) { ShowMessage(ex); }
    }

    public void BeginPathEdit()
    {
        if (_search) { _sbox.Focus(); _sbox.SelectAll(); return; }
        if (!InZip)      // the address bar is the search box: the path is selected, anything else typed searches
        {
            BeginSearch(); _sbox.Text = _path; _sbox.SelectAll();
            return;
        }
        _renaming = false;
        ShowEdit(_rAddr);
        StartSession(EditSession.AddressItem(new(_path, t => Places.Resolve(t, _path), !(_path.Length == 0 || InZip || InOnline))));
    }

    private void EditKey(object? s, KeyEventArgs e)
    {
        if (_ses != null && !e.Alt && !e.Control)
        {
            EditSession.EditKey? k = e.KeyCode switch { Keys.Up => EditSession.EditKey.Up, Keys.Down => EditSession.EditKey.Down, Keys.Enter => EditSession.EditKey.Enter, Keys.Delete when e.Shift => EditSession.EditKey.Forget, _ => null };
            if (k != null && _ses.Key(k.Value))
            {
                e.SuppressKeyPress = true; e.Handled = true; ShowSession();
                if (k == EditSession.EditKey.Forget) BeginInvoke(() => { if (_ses != null && _edit.Visible && !_edit.Focused) _edit.Focus(); });
                return;
            }
        }
        if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CancelEdit(true); }
        else if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CommitEdit(); }
    }

    private void CancelEdit(bool focus)
    {
        if (!_edit.Visible) return;
        _edit.Visible = false;
        EndRnUi();
        DropNewEntry();
        if (focus) Focus();
        _nav.Release();
        Invalidate();
    }

    // Enter in the editor: the session says what it comes to.
    private void CommitEdit() { if (_ses != null) CommitSession(_ses); }

    // file = a file type from the New list: made empty (or from its template) in a temporary folder and uploaded; null = a folder
    private async Task CreateOnline(string name, NewChoice? file = null)
    {
        if (name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0) { ShowMessage("Invalid characters in name"); return; }
        if (_items.Any(x => !x.IsUp && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { ShowMessage("Already exists: " + name); return; }
        var dir = _path;
        var made = new Made { Dir = dir, E = new Entry { IsDir = file == null, Size = file == null ? -1 : 0, Time = DateTime.Now } }; made.E.Rename(name);
        _made.Add(made);
        if (!InResults) { _list.Renew(_items.Append(made.E).ToList()); _list.Focus(PaneList.Key(made.E)); EnsureVisible(); Invalidate(); }
        using var busy = Busy(file == null ? "Creating the folder…" : "Creating the file…");
        try
        {
            await Task.Run(() =>
            {
                if (file == null) { OnlineServices.Of(dir).CreateFolder(dir, name); return; }
                var tmp = TempCopies.Default.NewFolder("new");
                try { var f = System.IO.Path.Combine(tmp, name); file.Make!(f); OnlineServices.Of(dir).CreateFile(dir, name, File.ReadAllBytes(f)); }
                finally { try { Directory.Delete(tmp, true); } catch { } }
            });
            made.Done = Environment.TickCount64;
            if (InResults || !PaneLocation.Same(dir, _path)) ShowMessage($"Created {name} in {dir}"); else _nav.Refresh();
        }
        catch (Exception ex)
        {
            _made.Remove(made);
            _list.Keep(l => l.Remove(made.E));
            Invalidate(); ShowMessage(ex);
        }
    }

    private async Task RenameOnline(Entry e, string name)
    {
        using var busy = Busy("Renaming…");
        var src = PathOf(e);
        try { await Task.Run(() => OnlineServices.Of(src).Rename(src, name)); Renamed(new() { (e, name) }); }
        catch (Exception ex) { ShowMessage(ex); }
    }

    // ---- mouse --------------------------------------------------------------------------------------------------
    private int RowAt(int y) => Tiles || y < RowsTop || y >= RowsTop + VisRows * _rowH ? -1 : _top + (y - RowsTop) / _rowH;

    // sortable header under the mouse ("" = none)
    private string HeaderAt(Point pt)
    {
        if (pt.Y < _barH || pt.Y >= RowsTop) return "";
        if (Tiles) return TileChips().FirstOrDefault(c => c.R.Contains(pt)).Title ?? "";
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
        var (y, h) = Tiles ? Grid.Thumb(RowsHeight, Px(28)) : _view.Thumb(RowsHeight, Px(28));
        int w = _hoverThumb || _dragThumb ? Px(8) : Px(4);
        return h == 0 ? Rectangle.Empty : new Rectangle(Width - Px(6) - w, RowsTop + y, w, h);
    }

    // On the strip of the scrollbar (not on the row beside it)?
    private bool OnBar(Point p) => p.X >= Width - Px(16) && p.Y >= RowsTop && p.Y < RowsTop + RowsHeight && !ThumbRect().IsEmpty;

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
        string t = btn switch { 0 => "Back (Alt+Left)", 1 => "Forward (Alt+Right)", 2 => "Places (Alt+F1 / Alt+F2)", 3 => TileTip(), _ => "" };
        if (t.Length == 0) t = icon switch { 1 => "Copy folder path", 11 => "Include subfolders", 12 => "Search in file contents", 13 => "Exact match (* ? wildcards, regular expression)", 6 => "Close search (Esc)", _ => "" };
        if (t == _tipText) return;
        _tipText = t;
        _tip.Hide(this);
        _tip.SetToolTip(this, t.Length == 0 ? null : t);
    }

    private int ButtonAt(Point p) => _rBack.Contains(p) ? 0 : _nav.Forward.Count > 0 && _fwdT > 0.6 && _rFwd.Contains(p) ? 1 : _rPlaces.Contains(p) ? 2 : _canTiles && _viewT > 0.6 && _rView.Contains(p) ? 3 : -1;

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
        var hit = _edit.Visible && e.Y >= RowsTop && RowAt(e.Y) is var at and >= 0 && at < _items.Count ? _items[at] : null;
        Focus();
        if (e.Button == MouseButtons.XButton1) { GoBack(); return; }
        if (e.Button == MouseButtons.XButton2) { GoForward(); return; }
        if (_edit.Visible) CancelEdit(true);
        if (hit != null && _items.IndexOf(hit) is var now and >= 0 && RowAt(e.Y) != now) e = new(e.Button, e.Clicks, e.X, RowsTop + (now - _top) * _rowH + _rowH / 2, e.Delta);      // the row of the new item went away: what was under the mouse has moved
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
                case 3: ToggleTiles(); return;
            }
            if (!_rAddr.Contains(e.Location)) return;
            if (_search) for (int i = 0; i < 3; i++) if (_rOpt[i].Contains(e.Location)) { ToggleSearchOption(i); return; }
            if (_path.Length > 0 && _rCopy.Contains(e.Location)) { Clipboard.SetText(_path); ShowMessage("Path copied to clipboard"); return; }
            for (int i = 0; i < _crumbs.Count; i++)
                if (_crumbs[i].R.Contains(e.Location)) { if (_crumbs[i].Path.Length > 0 || _path.Length == 0) Navigate(_crumbs[i].Path); return; }
            BeginPathEdit();
            return;
        }
        if (e.Y < RowsTop)
        {
            if (e.Button == MouseButtons.Right) { if (!Tiles) ColumnsRequested?.Invoke(this, PointToScreen(e.Location)); return; }
            if (e.Button != MouseButtons.Left) return;
            if (SortKeyOf(HeaderAt(e.Location)) is { } key) SetSort(key, true);
            return;
        }
        var tr = ThumbRect();
        if (e.Button == MouseButtons.Left && OnBar(e.Location))
        {
            if (tr.Contains(e.Location) || (e.X >= tr.X - Px(4) && e.Y >= tr.Top && e.Y <= tr.Bottom)) { _dragThumb = true; _dragY = e.Y; _dragTop = Tiles ? Grid.Scroll : _top; Capture = true; }
            else { int page = Tiles ? Math.Max(1, RowsHeight / (Grid.Wish + Grid.Gap)) : VisRows; Scroll(e.Y < tr.Top ? -page : page); }
            return;
        }
        if (Tiles) { TileDown(e); return; }
        int idx = RowAt(e.Y);
        ContextOnItem = idx >= 0 && idx < _items.Count;
        if (e.Button == MouseButtons.Left && e.Y >= RowsTop && e.Y < RowsTop + RowsHeight && !InZip && (idx < 0 || idx >= _items.Count || e.X < Px(6))) { BeginBand(e); return; }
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
        EnsureVisible(); Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragItem = null;
        if (_band) { _band = false; Capture = false; Invalidate(); return; }
        if (_dragThumb) { _dragThumb = false; Capture = false; Invalidate(); return; }
        if (e.Button == MouseButtons.Right && e.Y >= RowsTop)
        {
            ContextOnItem = Tiles ? TileAt(e.Location) >= 0 : RowAt(e.Y) is var i && i >= 0 && i < _items.Count;
            ContextRequested?.Invoke(this, PointToScreen(e.Location), (ModifierKeys & Keys.Shift) != 0 ? ContextKind.Full : ContextKind.Quick);
        }
    }

    // ---- marking with a rubber band: press on the empty part of the list (or its left edge) and drag; Ctrl keeps the marks that were there ----
    private bool _band;
    private int _bandY0, _bandX0, _bandX1, _bandY1;      // the corner where it began (y counted from the first row of the list, so scrolling moves it) and the live one
    private HashSet<string> _bandKept = new();      // by key: a refresh during the drag brings new entries

    private void BeginBand(MouseEventArgs e)
    {
        _qs = ""; CancelEdit(false);
        bool keep = (ModifierKeys & Keys.Control) != 0;
        _bandKept = keep ? _items.Where(x => x.Sel).Select(PaneList.Key).ToHashSet() : new();
        if (!keep) _list.Unmark();
        _band = true; Capture = true;
        _bandX0 = _bandX1 = e.X; _bandY0 = _bandY1 = e.Y - RowsTop + BandOffset;
        Invalidate();
    }

    private void UpdateBand(Point p)
    {
        if (Tiles) { TileBand(p); return; }
        if (p.Y < RowsTop) Scroll(-1); else if (p.Y >= RowsTop + RowsHeight) Scroll(1);
        _bandX1 = Math.Clamp(p.X, 0, Width); _bandY1 = Math.Max(0, p.Y - RowsTop + _top * _rowH);
        int a = Math.Min(_bandY0, _bandY1) / _rowH, b = Math.Max(_bandY0, _bandY1) / _rowH;
        for (int i = 0; i < _items.Count; i++)
            _items[i].Sel = Selectable(_items[i]) && (_bandKept.Contains(PaneList.Key(_items[i])) || i >= a && i <= b);
        _cursor = Math.Clamp(_bandY1 / _rowH, 0, Math.Max(0, _items.Count - 1));
        Invalidate();
    }

    private void DrawBand(Graphics g, Palette p)
    {
        int top = RowsTop - BandOffset;
        var r = Rectangle.FromLTRB(Math.Min(_bandX0, _bandX1), top + Math.Min(_bandY0, _bandY1), Math.Max(_bandX0, _bandX1), top + Math.Max(_bandY0, _bandY1));
        using (var br = new SolidBrush(Color.FromArgb(46, p.Accent))) g.FillRectangle(br, r);
        using (var pen = new Pen(Color.FromArgb(150, p.Accent))) g.DrawRectangle(pen, r.X, r.Y, Math.Max(0, r.Width - 1), Math.Max(0, r.Height - 1));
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
        using var free = FolderWatch.LetGo(paths);
        if (ShellDrag.Run(Handle, paths)) Refresh2();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && !OnBar(e.Location) && !(Tiles && OnBadge(e.Location)) && (Tiles ? TileAt(e.Location) : RowAt(e.Y)) is var i && i >= 0 && i < _items.Count) Open(_items[i]);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_previewRect.IsEmpty && _previewRect.Contains(e.Location)) { _previewRect = Rectangle.Empty; Invalidate(); }
        if (_band) { UpdateBand(e.Location); return; }
        if (Tiles && TileAt(e.Location) is var th && th != _tileHover) { _tileHover = th; Invalidate(); }
        if (_dragItem is { } di && e.Button == MouseButtons.Left)
        {
            var ds = SystemInformation.DragSize;
            if (Math.Abs(e.X - _dragFrom.X) >= ds.Width || Math.Abs(e.Y - _dragFrom.Y) >= ds.Height) { _dragItem = null; DragOut(di); return; }
        }
        if (_dragThumb)
        {
            if (Tiles) Grid.Drag(_dragTop, e.Y - _dragY, RowsHeight, Px(28)); else _view.Drag(_dragTop, e.Y - _dragY, RowsHeight, Px(28));
            Invalidate(); return;
        }
        int hc = -1, hb = -1, hi = 0;
        bool ha = false;
        if (e.Y < _barH)
        {
            hb = ButtonAt(e.Location);
            ha = _rAddr.Contains(e.Location);
            if (ha && (_search || _path.Length > 0)) hi = _search ? (Array.FindIndex(_rOpt, r => r.Contains(e.Location)) is var oi and >= 0 ? 11 + oi : 0) : _rCopy.Contains(e.Location) ? 1 : 0;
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
        if (_tileHover != -1) { _tileHover = -1; Invalidate(); }
        if (_hoverCrumb != -1 || _hoverBtn != -1 || _hoverThumb || _hoverAddr) { _hoverCrumb = -1; _hoverBtn = -1; _hoverThumb = false; _hoverAddr = false; _hoverIcon = 0; Invalidate(); }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Tiles) { TileWheel(e); return; }
        _view.Wheel(e.Delta, SystemInformation.MouseWheelScrollLines);
        Invalidate();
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
        DrawNav(g, p, _rBack, "", _nav.Back.Count > 0 || _search, 0);
        if (_fwdT > 0.02) DrawNav(g, p, _rFwd, "", true, 1, _fwdT * _fwdT);

        if (_items.Count != _canCount) UpdateCanTiles();      // (a safety net: the buttons always follow the list)
        if (_viewT > 0.02)      // the switch: a grid (to tiles) or a list (back); it slides in like the forward button when the place has pictures or videos
        {
            if (Tiles) Gfx.FillRound(g, Color.FromArgb((int)(255 * _viewT * _viewT), Theme.Blend(p.Back, p.Accent, 0.22)), _rView, Px(5));
            DrawNav(g, p, _rView, _tiles ? "\uE8FD" : "\uE80A", true, 3, _viewT * _viewT);
        }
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
        if (_slide < 1)      // only the part that changed animates, in place (see SlideFrom)
        {
            static double Ease(double t) => t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;      // ease in and out
            bool both = _slideOld > _slideCommon && _slideNew > _slideCommon;
            double eOut = Ease(both ? Math.Min(1, _slide * 2) : _slide), eIn = Ease(both ? Math.Max(0, _slide * 2 - 1) : _slide);
            var stc = g.Save();
            g.SetClip(new Rectangle(box.X + Px(2), box.Y + Px(2), _rCopy.X - box.X - Px(2), box.Height - Px(4)), CombineMode.Intersect);
            DrawCrumbRow(g, p, box, _slideFrom, false, _slideCommon, 2, eOut);
            DrawCrumbRow(g, p, box, _loc, true, _slideCommon, 1, eIn);
            g.Restore(stc);
        }
        else DrawCrumbRow(g, p, box, _loc, true, 0, 0, 1);

        // right end of the address bar: the copy-path button while the mouse is over the bar, else a house for the home folder or a filled star for a favourite
        if (_path.Length > 0 && _hoverAddr)
        {
            if (_hoverIcon == 1) Gfx.FillRound(g, p.Hover, Rectangle.Inflate(_rCopy, -Px(1), -Px(4)), Px(4));
            Gfx.Glyph(g, "", _icons, _rCopy, p.Text);
        }
        else if (_path.Length > 0 && IsHomePath?.Invoke(_path) == true) Gfx.Glyph(g, "\uE80F", _icons, _rCopy, p.AccentText);      // the home folder: a house
        else if (_path.Length > 0 && IsFavorite?.Invoke(_path) == true) Gfx.Glyph(g, "", _icons, _rCopy, p.AccentText);
    }
    // The path of the address bar. `common` crumbs are the same before and after a change; mode 0 = at rest, 1 = the new path (its part after the common crumbs
    // is uncovered from the left), 2 = the old path (only that part: it is covered from the right); e = 0..1 how far. `live` = hover, click targets.
    private void DrawCrumbRow(Graphics g, Palette p, Rectangle box, PaneLocation loc, bool live, int common, int mode, double e)
    {
        string path = loc.Path; bool online = loc.Kind == LocationKind.Online;
        var parts = loc.Crumbs();
        const TextFormatFlags mf = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        int sep = Px(16), pad = Px(7), ch = Px(22);
        int left = box.X + Px(9), iconX = left;
        left += _icon + Px(6);
        int limit = _rCopy.X - Px(2), avail = limit - left;
        var widths = parts.Select(t => TextRenderer.MeasureText(g, t.Label, _font, Size.Empty, mf).Width + 2 * pad).ToList();
        int start = 0;
        int Total() { int t = 0; for (int i = start; i < parts.Count; i++) t += widths[i] + (i > start ? sep : 0); return t + (start > 0 ? Px(24) : 0); }
        while (start < parts.Count - 1 && Total() > avail) start++;
        int x = left, cy = box.Y + (box.Height - ch) / 2;
        var cut = new Rectangle(0, 0, 0, 0);       // the "..." button
        if (start > 0) { cut = new Rectangle(x, cy, Px(24), ch); x += Px(24); }
        var rs = new Rectangle[parts.Count];
        for (int i = start; i < parts.Count; i++)
        {
            if (i > start) x += sep;
            int w = Math.Min(widths[i], Math.Max(Px(24), limit - x));
            rs[i] = new Rectangle(x, cy, w, ch);
            x += w;
        }
        // what moves: everything from crumb `first` on (with the icon when nothing is common)
        int first = Math.Max(common, start);
        bool all = mode != 0 && common <= 0;
        int x0 = !(mode != 0) ? 0 : all ? box.X + Px(2) : first >= parts.Count ? x : first > start ? rs[first].X - sep : rs[first].X;
        int tailW = Math.Max(0, x - x0);
        // Only the uncovered slice of the part that changes is drawn: a clip, which TextRenderer obeys only with PreserveGraphicsClipping.
        int soft = Px(18);      // the soft edge of the wipe; it travels past the end so the last letters are uncovered gently too
        int wipe = (int)Math.Round((tailW + soft) * e);
        int shownW = Math.Min(mode == 1 ? wipe : mode == 2 ? tailW + soft - wipe : 0, _rCopy.X - x0);      // new part: uncovered from the left; old part: covered from the right
        int by = box.Y + Px(2), bh = box.Height - Px(4);
        bool wiping = mode != 0 && shownW > 0 && tailW > 0;
        if (mode == 2 && !wiping) return;      // nothing of the old part is left to show
        var shown = new Rectangle(x0, by, Math.Max(0, shownW), bh);
        const TextFormatFlags keepClip = TextFormatFlags.PreserveGraphicsClipping;
        const TextFormatFlags glyphF = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

        if (live && _hoverBtn == 2) Gfx.FillRound(g, p.Hover, _rPlaces, Px(5));
        // the folder's own icon (OneDrive, Downloads… have their own) instead of a separate cloud mark
        if (all ? wiping : mode != 2)
        {
            var sti = g.Save();
            if (all) g.SetClip(shown, CombineMode.Intersect);
            if (mode == 1 && !all && e <= 0) { path = _slideFrom.Path; online = _slideFrom.Kind == LocationKind.Online; }      // the icon changes when the new part starts to come
            var ic = path.Length == 0 || online ? null : ShellIcons.Get(new Entry { IsDir = true, IsDrive = path.TrimEnd('\\').Length <= 2,
                Name = path, Stem = path, Attr = FileAttributes.System }, path);     // System: always load this folder's own icon
            if (ic != null) g.DrawImage(ic, new Rectangle(iconX, box.Y + (box.Height - _icon) / 2, _icon, _icon));
            else if (path.Length == 0 || online) TextRenderer.DrawText(g, online ? "\uE753" : "\uE7F4", _icons, new Rectangle(iconX, box.Y, _icon, box.Height), p.Dim, glyphF | keepClip);
            g.Restore(sti);
        }
        if (start > 0 && mode != 2)
        {
            if (live && _crumbs.Count == _hoverCrumb) Gfx.FillRound(g, p.Hover, cut, Px(4));
            Gfx.Glyph(g, "\uE712", _icons, cut, p.Dim);
            if (live) _crumbs.Add((cut, parts[start - 1].Path));
        }
        for (int i = start; i < parts.Count; i++)
        {
            bool moves = mode != 0 && i >= first;
            if (moves && !wiping) continue;      // not uncovered yet
            if (mode == 2 && !moves) continue;
            Color c = i == parts.Count - 1 ? p.Text : p.Dim;
            if (mode == 1 && i == first - 1 && _slideOld == first != (_slideNew == first))      // the crumb where old and new meet: it becomes / stops being the last one
                c = _slideNew == first ? Theme.Blend(p.Dim, p.Text, e) : Theme.Blend(p.Text, p.Dim, e);
            var st = g.Save();
            if (moves) g.SetClip(shown, CombineMode.Intersect);
            if (i > start) TextRenderer.DrawText(g, "\uE76C", _iconsSmall, new Rectangle(rs[i].X - sep, cy, sep, ch), p.Dim, glyphF | keepClip);
            var r = rs[i];
            if (live && !moves && _crumbs.Count == _hoverCrumb) Gfx.FillRound(g, p.Hover, r, Px(4));
            TextRenderer.DrawText(g, parts[i].Label, _font, Rectangle.Inflate(r, -pad, 0), c, Gfx.Cell | keepClip);
            g.Restore(st);
            if (live) _crumbs.Add((r, parts[i].Path));
        }
        if (wiping && shownW < tailW + soft)      // the soft edge: the field colour fades in over the last `soft` pixels of what is uncovered
        {
            var st = g.Save();
            g.SetClip(shown, CombineMode.Intersect);
            var fr = new Rectangle(x0 + shownW - soft, by, soft, bh);
            using (var lb = new LinearGradientBrush(new Rectangle(fr.X - 1, fr.Y, fr.Width + 2, fr.Height), Color.FromArgb(0, p.Field), p.Field, LinearGradientMode.Horizontal))
                g.FillRectangle(lb, fr);
            g.Restore(st);
        }
    }

    private void DrawHeader(Graphics g, Palette p)
    {
        if (Tiles) { DrawTileHeader(g, p); return; }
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
        if (ShowGit) H("Git", _xGit, _wGit, "");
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
        if (Tiles) { _previewRect = Rectangle.Empty; DrawTiles(g, p, clip); g.Restore(st); return; }
        bool on = Active && !InBox;
        for (int r = 0; r < VisRows; r++)
        {
            int i = _top + r; if (i >= _items.Count) break;
            int y = RowsTop + r * _rowH;
            if (y + _rowH < clip.Top || y > clip.Bottom) continue;
            DrawRow(g, p, _items[i], i == _cursor, y, on);      // (on = the list has the keys)
        }
        if (_band) DrawBand(g, p);
        var tr = ThumbRect();
        if (!tr.IsEmpty) Gfx.FillRound(g, _dragThumb || _hoverThumb ? p.ThumbHot : p.Thumb, tr, tr.Width / 2);
        DrawPreview(g, p);
        g.Restore(st);
    }

    // ---- preview: the thumbnail of the file under the cursor (when the shell has one), a small card beside it ----
    private readonly System.Windows.Forms.Timer _previewTimer = new() { Interval = 450 };
    private string _previewKey = "";
    private bool _previewReady;
    private Rectangle _previewRect;

    private void InitPreview()
    {
        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); _previewReady = true; Invalidate(); };
        Thumbs.Loaded += () => { if (IsHandleCreated && (_previewReady || Tiles)) Invalidate(); };
    }

    private void DrawPreview(Graphics g, Palette p)
    {
        _previewRect = Rectangle.Empty;
        string key = "";
        var it = Active && !InBox && !_edit.Visible && !InZip && _cursor >= 0 && _cursor < _items.Count && _items.Count(e => e.Sel) < 2 ? _items[_cursor] : null;
        if (it is { IsUp: false, IsDir: false, IsDrive: false, IsNew: false } && PathOf(it) is var path && Thumbs.Allowed(path, it.Attr)) key = path + "|" + it.Time.Ticks;
        if (key != _previewKey)
        {
            _previewKey = key; _previewReady = false; _previewTimer.Stop(); Thumbs.Moved();
            if (key.Length > 0) _previewTimer.Start();
            if (key.Length > 0 && it!.Width == 0 && Media.Is(it) && PathOf(it) is var mp && !OnlinePath.Is(mp) && !MediaSize.Fill(it, mp))      // (its shape and orientation, to turn a thumbnail made unturned)
            {
                var (e, at) = (it, mp);
                Task.Run(() => MediaSize.Read(e, at)).ContinueWith(_ => { try { BeginInvoke(() => Invalidate()); } catch { } });
            }
        }
        if (!_previewReady || key.Length == 0) return;
        if (it!.Width == 0 && Media.Is(it) && !OnlinePath.Is(PathOf(it))) return;      // (the shape is being read: a moment)
        var bmp = Thumbs.Get(PathOf(it), it.Time, it.Size);
        if (bmp == null) return;
        int turn = OnlinePath.Is(PathOf(it)) ? 0 : MediaSize.Turn(it, bmp.Width, bmp.Height);      // (a thumbnail made from the unturned pixels: turned as the picture is shown)
        int bw = turn == 0 ? bmp.Width : bmp.Height, bh = turn == 0 ? bmp.Height : bmp.Width;
        int box = Px(150), pad = Px(6);
        double k = Math.Min(1.0, Math.Min((double)box / bw, (double)box / bh));
        int w = Math.Max(1, (int)(bw * k)), h = Math.Max(1, (int)(bh * k));
        int cw = w + 2 * pad, ch = h + 2 * pad;
        int rowTop = RowsTop + (_cursor - _top) * _rowH;
        int x = Width - Px(18) - _gutter - cw;
        int y = rowTop + _rowH + Px(4);
        if (y + ch > RowsTop + RowsHeight) y = rowTop - Px(4) - ch;
        if (y < RowsTop) return;                                       // no room
        var card = new Rectangle(Math.Max(Px(6), x), y, cw, ch);
        if (card.Contains(PointToClient(Cursor.Position))) return;     // the mouse is over it: out of the way
        _previewRect = card;
        Gfx.FillRound(g, Theme.Blend(p.Dialog, p.Text, 0.05), card, Px(6));
        Gfx.StrokeRound(g, Theme.Blend(p.Stroke, p.Text, 0.14), card, Px(6));
        var old = g.InterpolationMode; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        if (turn == 0) g.DrawImage(bmp, new Rectangle(card.X + pad, card.Y + pad, w, h));
        else
        {
            var st = g.Save();
            g.TranslateTransform(card.X + pad + w / 2f, card.Y + pad + h / 2f); g.RotateTransform(turn);
            g.DrawImage(bmp, new RectangleF(-h / 2f, -w / 2f, h, w));      // (before the turn the picture is h wide and w high)
            g.Restore(st);
        }
        g.InterpolationMode = old;
    }

    private void DrawRow(Graphics g, Palette p, Entry it, bool cur, int y, bool on)
    {
        var rowR = new Rectangle(Px(6), y + 1, Width - Px(12) - _gutter, _rowH - 2);
        if (cur)
        {
            if (!InBox) Gfx.FillRound(g, on ? p.CursorOn : p.CursorOff, rowR, Px(5));
            // hairline (always one device pixel, whatever the DPI) in a soft tone: crisp, not heavy
            Gfx.StrokeRound(g, on ? Theme.Blend(p.CursorOn, p.Accent, 0.28) : InBox ? Theme.Blend(p.CursorOn, p.Accent, 0.5) : Theme.Blend(p.CursorOff, p.Text, 0.07), rowR, Px(5), 1f);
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
        bool inSearch = InResults && it.Folder != null;      // results: whole name + dim folder, the Ext column makes room
        string shown = it.IsDir ? (it.IsDrive ? it.Stem : it.Name) : (ShowExt && !inSearch ? it.Stem : it.Name);     // no Ext column: show the whole file name
        int nameEnd = inSearch && !ShowPath ? _xSize - Px(8) : _xNameEnd - Px(2);
        // quick search (type a name): the typed part is marked on the cursor row and a caret follows it, like Salamander
        int caretX = -1;
        if (cur && _qs.Length > 0 && it.Name.StartsWith(_qs, Search.Same))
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
        if (ShowGit && GitMarkOf(it) is var gm && gm != GitMark.None)
        {
            int gd = Px(12);
            DrawGitMark(g, p, new Rectangle(_xGit + Px(8), y + (_rowH - gd) / 2, gd, gd), gm);
        }
        if (ShowExt && it.Ext.Length > 0 && !inSearch)
            TextRenderer.DrawText(g, it.Ext, _small, new Rectangle(_xExt + Px(6), y, _wExt - Px(8), _rowH), it.Sel ? fg : p.Dim, Gfx.Cell);
        if (ShowSize)
        {
            string size = it.IsDir ? (it.IsDrive ? Native.FormatSize(it.Size) : (it.DirSize >= 0 ? Native.FormatSize(it.DirSize) : "")) : Native.FormatSize(it.Size);
            if (it.IsDir && !it.IsDrive && it.DirSize < 0) size = it.IsNew ? "" : it.DirSize == FolderSize.Counting ? "…" : "<DIR>";
            TextRenderer.DrawText(g, size, _small, new Rectangle(_xSize, y, _wSize - Px(8), _rowH), it.IsDir && it.DirSize < 0 && !it.IsDrive ? p.Dim : fg, Gfx.Cell | TextFormatFlags.Right);
        }
        if (ShowBytes)
        {
            string size = it.IsDir ? (it.IsDrive ? Native.FormatSize(it.Size) : (it.DirSize >= 0 ? it.DirSize.ToString("N0") : "")) : it.Size.ToString("N0");
            if (it.IsDir && !it.IsDrive && it.DirSize < 0) size = it.DirSize == FolderSize.Counting ? "…" : "";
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
        else if (_results is { } found) { text = SearchStatus(found); col = p.AccentText; }
        else if (_qs.Length > 0) { text = "Search: " + _qs; col = p.AccentText; }
        else
        {
            var sel = Summary(true);
            var all = Summary(false);
            if (sel.Files + sel.Dirs > 0) { text = $"{sel.Files + sel.Dirs} of {all.Files + all.Dirs} selected · {Native.FormatSize(sel.Size)}"; col = p.SelText; }
            else if (Tiles) text = $"{Media.Count(_items)} · {Native.FormatSize(all.Size)}";
            else text = _path.Length == 0 ? $"{_items.Count} drives" : $"{all.Files} files, {all.Dirs} folders · {Native.FormatSize(all.Size)}" + (_filterText.Length > 0 ? $" · filter {_filterText}" : "");
        }
        string right = _free >= 0 ? Native.FormatSize(_free) + " free" : "";
        if (Current is { } c && CloudOf(c) != Cloud.None && _msg.Length == 0)
            right = CloudText(CloudOf(c)) + (right.Length > 0 ? "  ·  " + right : "");
        if (_git != null && _msg.Length == 0 && !InResults && _git.Branch.Length > 0)
            right = "git " + _git.Summary + (_git.Changes > 0 ? $" · {_git.Changes} changed" : "") + (right.Length > 0 ? "  ·  " + right : "");
        int rw = right.Length > 0 ? Math.Min(Width / 2, TextRenderer.MeasureText(g, right, _small, Size.Empty, TextFormatFlags.NoPadding).Width + Px(4)) : 0;
        if (rw > 0) TextRenderer.DrawText(g, right, _small, new Rectangle(Width - Px(12) - rw, y, rw, _statH), p.Dim, Gfx.Cell | TextFormatFlags.Right);
        TextRenderer.DrawText(g, text, _small, new Rectangle(Px(12), y, Math.Max(0, Width - Px(28) - rw), _statH), col, Gfx.Cell);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _watch.Dispose(); _msgTimer.Dispose(); StopBusy(); _watchTimer.Dispose(); _fwdTimer.Dispose(); _tip.Dispose(); _previewTimer.Dispose(); }
        base.Dispose(disposing);
    }
}
