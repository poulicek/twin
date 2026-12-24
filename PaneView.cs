using System.Drawing.Drawing2D;
using System.IO.Enumeration;
using System.Text;
using System.Text.RegularExpressions;

namespace Twin;

internal enum Cloud { None, Online, Local, Pinned, Syncing }
internal enum ContextKind { Quick, Full, Directory, Drive }

internal sealed class Entry
{
    public string Name = "", Stem = "", Ext = "";
    public bool IsDir, IsUp, IsDrive, Hidden;
    public long Size = -1;
    public long DirSize = -1;
    public DateTime Time;
    public FileAttributes Attr;
    public bool Sel;
    public bool IsShortcut;      // a folder that only points to another one (Google Drive): a search does not go into it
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
    private double _fwdT, _viewT;                                      // 0..1: how far the forward button and the view button have slid in
    private readonly System.Windows.Forms.Timer _fwdTimer = new() { Interval = 15 };
    private void SyncFwd()
    {
        if (!IsHandleCreated) { _fwdT = _nav.Forward.Count > 0 ? 1 : 0; _viewT = HasViewButton ? 1 : 0; return; }
        if (!_fwdTimer.Enabled) _fwdTimer.Start();
    }
    private void FwdTick()
    {
        double target = _nav.Forward.Count > 0 ? 1 : 0, view = HasViewButton ? 1 : 0;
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
        if (!IsHandleCreated || !Visible || Narrow || _search || (_edit.Visible && !_renaming) || PaneLocation.Same(from.Path, to.Path)) return;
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
    public bool Editing => _edit.Visible || _sbox.Focused || _editor?.Typing == true || TitleFocused;      // a text box has the keys
    public bool QuickActive => _qs.Length > 0;
    public bool ContextOnItem { get; private set; }
    public string FilterText => _filterText;
    public bool InCloud => _inCloud;
    // inside a .zip archive: (archive file, folder inside it with '/' separators)
    public PaneLocation Where => _loc;
    public ArchiveAddress? ZipInfo => _loc.Archive;
    public bool InZip => _loc.Kind == LocationKind.Zip;
    public bool InOnline => _loc.Kind == LocationKind.Online;                // a folder of the online OneDrive (onedrive:\...)

    private Font _font = null!, _small = null!, _icons = null!, _iconsSmall = null!;
    private int _rowH, _hdrH, _barH, _statH, _icon, _btn, _radius;
    private bool _statusShown;
    private int _xPath, _wPath;                         // search results: relative folder of each hit, in its own column when there is room
    private int _xStatus, _wStatus, _xGit, _wGit, _xNameEnd;      // OneDrive status column: right of Ext, the name ends where Ext starts
    private int _xExt, _xSize, _xBytes, _xDate, _xTime, _xAttr, _wExt, _wSize, _wBytes, _wDate, _wTime, _wAttr, _gutter;
    private Rectangle _rBack, _rFwd, _rPlaces, _rAddr, _rCopy;
    private readonly Rectangle[] _rOpt = new Rectangle[2];      // search mode: option toggles (subfolders, contents)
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
    private readonly List<(Rectangle R, string Path, string Tip)> _crumbs = new();      // Tip: what is not to be seen of it ("" = nothing)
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
        BackColor = p.Back;      // (the field of the title is cleared with it)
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
    private int Gutter => GutterAt(RowsTop);
    private int GutterAt(int top) => Tiles ? 0 : _items.Count > RowsFrom(top) ? Px(12) : 0;
    private bool ShowExt => (_cols & Cols.Ext) != 0;
    private bool ShowStatus => (_cols & Cols.Status) != 0;
    private bool ShowPath => (_cols & Cols.Path) != 0;
    private bool ShowGit => (_cols & Cols.Git) != 0;

    private bool _nameOnly;      // no room for a column beside the name (whether or not one is switched on): the address bar becomes a button and the header goes at the same width
    private Cols WantedCols()
    {
        bool results = InResults;
        var want = (ColExt && !results ? Cols.Ext : 0) | (results ? Cols.Path : 0) | (ColStatus && (_inCloud || InOnline) && !results ? Cols.Status : 0) | (ColGit && _git != null && !results ? Cols.Git : 0) | (ColSize ? Cols.Size : 0)
            | (ColBytes ? Cols.Bytes : 0) | (ColDate ? Cols.Date : 0) | (ColTime ? Cols.Time : 0) | (ColAttr ? Cols.Attr : 0);
        int room = Width - Px(20) - GutterAt(_barH + _hdrH) - Px(26) - Px(260);      // (as if the header were there: it must not depend on what is decided here)
        var order = new (Cols c, int w)[] { (Cols.Ext, _wExt), (Cols.Status, _wStatus), (Cols.Git, _wGit), (Cols.Size, _wSize), (Cols.Path, Px(150)), (Cols.Bytes, _wBytes), (Cols.Date, _wDate), (Cols.Time, _wTime), (Cols.Attr, _wAttr) };
        _nameOnly = order.Where(o => (want & o.c) != 0).Select(o => o.w).FirstOrDefault(_wExt) > room;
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
        _cols = WantedCols(); _gutter = Gutter;      // (in this order: whether there is a header decides how many rows fit)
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
        PlaceAddress();
        if (_edit.Visible && _renaming && RowsTop != _editTop) { _edit.Top += RowsTop - _editTop; _editBox.Y += RowsTop - _editTop; }      // (the field of a name stays on its row)
        _editTop = RowsTop;
    }

    private int _editTop;      // RowsTop as it was laid out last
    private bool HasHeader => !_nameOnly;      // (list and tiles alike)
    private int RowsTop => _barH + (HasHeader ? _hdrH : 0);
    private int RowsHeight => Math.Max(0, Height - RowsTop - _statH);
    private int VisRows => RowsFrom(RowsTop);
    private int RowsFrom(int top) => Math.Max(1, (Height - top - _statH) / _rowH);

    // ---- focus / activation -------------------------------------------------------------------------------------
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); if (HandBack()) return; Activated?.Invoke(this); Invalidate(); _viewer?.Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); _viewer?.Invalidate(); }
    // (over a picture the keys stay with the list, though the view is the active one)
    private bool Active => _viewer is { } v && v != this && _f3.Active && Focused ? false : ContainsFocus || _of is { _f3.Active: true, Focused: true };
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
    public void Navigate(string path, string? focus = null, bool push = true, PanelView? view = null)
    {
        ForgetKept(); CancelEdit(false);
        _wantView = view is { } v ? (path, v) : null;      // (null: the views stay as they are)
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
    public void Refresh2(IReadOnlyCollection<string>? removed = null) { if (removed != null) _made.Gone(removed); if (_results is { } r) { DropGone(r, removed); return; } _nav.Refresh(); }

    public void SetFilter(string mask)
    {
        _filterText = mask.Trim();
        _filter = _filterText.Length == 0 || _filterText == "*" || _filterText == "*.*" ? null : PaneList.MaskRegex(_filterText);
        if (_filter == null) _filterText = "";
        Refresh2();
    }

    public IEnumerable<string> History()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { _path };
        foreach (var v in _nav.Back) if (v.Search == null && v.Path.Length > 0 && seen.Add(v.Path)) yield return v.Path;
    }

    // ---- new items on OneDrive: in the list from the moment they are named, while the request runs and until the server lists them too ----
    private readonly PendingItems _made = new();
    private System.Windows.Forms.Timer? _madeTimer;

    // A listing has come: what it does not know yet is added to it, and it is asked again in a moment. For a minute and a half at most.
    private void AddMade(string path, List<Entry> items)
    {
        if (_made.Merge(path, items) is not int again) return;
        if (_madeTimer == null) { _madeTimer = new() { Interval = again }; _madeTimer.Tick += (_, _) => { _madeTimer.Stop(); if (InOnline && !InResults && _made.Count > 0) _nav.Refresh(); }; }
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
            SetSearchOptions(q.Sub, q.Content);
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
        if (_viewer == this) CloseFull();      // (it covers this list: the new place has to be seen; a view over the other panel stays)
        if (_tiles) Thumbnails.Shared.OnScreen(this, []);
        _tiles = false; _savedAll = null;      // (another place: the list again; the view button follows what the new list holds)
        _dirGen++; _counting.Cancel(); _counting = new(); _sizing = new();
        _dirCloudCache?.Trim(_dirGen, 4000); _syncCache?.Trim(_dirGen, 4000);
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
        if (_wantView is { } want) { _wantView = null; if (PaneLocation.Same(want.Path, path)) Apply(want.View); }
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
        if (e.IsUp) { if (_viewer != null) LeaveView(); GoUp(); return; }
        var full = PathOf(e);
        // Going somewhere with the view open (its button, Enter while it is the active one): the list that changes is the active one then.
        if (_viewer != null && (e.IsDir || !InOnline && !InZip && e.Ext.Equals("zip", StringComparison.OrdinalIgnoreCase))) LeaveView();
        if (e.IsDir) { Navigate(full, ".."); return; }
        if (InOnline) { OpenOnlineFile(e, full); return; }
        if (!InZip && e.Ext.Equals("zip", StringComparison.OrdinalIgnoreCase)) { Navigate(full, ".."); return; }
        if (ZipInfo is { } zi) { var inner = zi.EntryOf(e); OpenCopy("Extracting " + e.Name + "…", () => ZipOps.CopyToOpen(zi.Zip, inner)); return; }
        try { Native.Open(full, _path); }
        catch (Exception ex) { ShowMessage(ex); }
    }

    // The name inside the archive of an item shown here (a search hit lies in a folder below the one searched).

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

    public void MarkFiles(Func<Entry, bool> which) { _list.MarkFiles(which); Invalidate(); }

    private void Toggle(Entry e) { if (Selectable(e)) e.Sel = !e.Sel; }

    private void SelectByMask(bool select)
    {
        var f = FindForm();
        var m = DarkDialog.Prompt(f!, select ? "Select" : "Deselect", select ? "Select files matching (e.g. *.txt;*.md):" : "Deselect files matching:", "*.*");
        if (string.IsNullOrWhiteSpace(m)) return;
        _list.MarkMatching(PaneList.MaskRegex(m), select);
        Invalidate();
    }

    private void SelectSame(bool select, bool nameOnly) { _list.MarkSame(select, nameOnly); Invalidate(); }
    public void SelectAllItems(bool select) { _list.MarkAll(select); Invalidate(); }
    private void InvertAll() { _list.Invert(); Invalidate(); }
    private (long Size, int Files, int Dirs) Summary(bool selOnly) => _list.Summary(selOnly);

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
    // Folders carry no usable "online only" flag (the reparse flag is hidden from us): the first level is scanned in the background (CloudBadge.cs), the answer cached per listing.
    private DirCloudCache? _dirCloudCache;
    private int _dirGen;

    private DirCloudCache DirClouds => _dirCloudCache ??= new(new DiskDirScan(), a => Task.Run(a), a => BeginInvoke(a), Invalidate);
    private DirCloudCache? _syncCache;
    private DirCloudCache Syncs => _syncCache ??= new(new SyncScan(), a => Task.Run(a), a => BeginInvoke(a), Invalidate);

    public Cloud CloudOf(Entry e) => CloudRule.Of(e.IsUp, e.IsDrive, e.IsDir, (int)e.Attr, InOnline, _inCloud, () => DirClouds.Get(PathOf(e), _dirGen), () => Syncs.Get(PathOf(e), _dirGen) == Cloud.Syncing);

    public static string CloudText(Cloud c) => c switch
    {
        Cloud.Online => "Available online only",
        Cloud.Local => "Available on this device",
        Cloud.Pinned => "Always on this device",
        Cloud.Syncing => "Syncing…",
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
        ForgetKept(); _list.ShiftMark(target, inclusive);
        MoveTo(_cursor);
    }

    private void GoSelected(int dir, bool end)
    {
        if (_list.NextMarked(dir, end) is var i and >= 0) MoveTo(i);
    }

    private void EnsureVisible() { if (Tiles) Grid.Reveal(_cursor); else _view.Follow(); }
    private void Scroll(int rows) { if (Tiles) Grid.ScrollBy(rows * (Grid.Wish + Grid.Gap)); else _view.Scroll(rows); Invalidate(); }






    protected override void Dispose(bool disposing)
    {
        if (disposing) { _watch.Dispose(); _msgTimer.Dispose(); StopBusy(); _watchTimer.Dispose(); _fwdTimer.Dispose(); _tip.Dispose(); _propTimer.Dispose(); _previewTimer.Dispose(); }
        base.Dispose(disposing);
    }
}
