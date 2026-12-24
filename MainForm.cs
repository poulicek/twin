using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Twin;

internal sealed partial class MainForm : ThemedForm
{
    private readonly Settings _s = Settings.Load();
    private readonly SavedPlaces _saved;
    private PaneView _l = new(), _r = new();      // left and right (they change places: SwapPanels)
    private readonly KeyBar _bar = new();
    private bool _barWanted;                                   // Ctrl+B setting; the bar is still hidden when it would not fit
    private readonly SplitBar _split = new();
    private PaneView _active;
    private readonly FileCommands _files;
    private readonly RunningWork _work = new();
    private readonly SplitRatio _ratio;
    private readonly SplitGlide _glide;
    private readonly System.Windows.Forms.Timer _glideTimer = new() { Interval = 10 };
    private readonly System.Diagnostics.Stopwatch _glideClock = System.Diagnostics.Stopwatch.StartNew();
    private bool _maxPane;
    private Point? _testClick;
    private string[]? _testDrop; private string[] _testDropFiles = Array.Empty<string>();
    private int _testBusy;
    private bool _testHint, _testDlg, _testFavKey;
    private string? _testNewDir;
    private string? _testType, _testSearch, _testAddr;
    private bool _argContent, _argNoSub;
    private readonly HintOverlay _hint = new();
    private readonly System.Windows.Forms.Timer _hintTimer = new() { Interval = 60 };
    private long _ctrlSince;
    private bool _hintBlocked;

    // Startup without a white flash, keeping the standard Windows open animation. Windows 11 plays the open animation only on a
    // window's very first show (a later hide/show, uncloak or off-screen move does not animate), and DWM takes the frames for it
    // from the window surface right after the window becomes visible - before WinForms gets to paint (WM_ACTIVATE handling alone
    // takes ~10 ms, and the double-buffered controls ignore WM_ERASEBKGND), so the surface was often still white (always on a
    // slow start). Therefore: the first show is held back until both panels have their first listing; on the first message that
    // sees the window visible, the whole client area (panel areas included) is filled with the theme colours in one GDI call;
    // then everything is painted synchronously inside the show (WM_WINDOWPOSCHANGED with SWP_SHOWWINDOW).
    private int _testSearchBack;
    private bool _ready = true, _held, _filled;
    private int _firstLoads;
    [DllImport("user32.dll")] private static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr rgn, uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr GetDCEx(IntPtr h, IntPtr clip, uint flags);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
    protected override void SetVisibleCore(bool value)
    {
        if (value && !_ready) { if (!IsHandleCreated) CreateHandle(); _held = true; value = false; }
        base.SetVisibleCore(value);
    }
    private void ShowWhenReady()
    {
        if (_ready) return;
        _ready = true;
        if (_held) { _held = false; Visible = true; Activate(); }
    }
    private void FillFirstFrame()
    {
        _filled = true;
        var dc = GetDCEx(Handle, IntPtr.Zero, 0x2 /*DCX_CACHE, children not clipped*/);
        if (dc == IntPtr.Zero) return;
        try
        {
            using var g = Graphics.FromHdc(dc);
            g.Clear(Theme.P.Surround);
            using var b = new SolidBrush(Theme.P.Back);
            foreach (var p in new[] { _l, _r }) if (p.Visible) g.FillRectangle(b, p.Bounds);
        }
        finally { ReleaseDC(Handle, dc); GdiFlush(); }
    }
    private void PaintNow()
    {
        // RDW_INVALIDATE | RDW_ERASE | RDW_FRAME | RDW_ALLCHILDREN | RDW_UPDATENOW | RDW_ERASENOW
        RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, 0x1 | 0x4 | 0x400 | 0x80 | 0x100 | 0x200);
    }

    private PaneView Other => _active == _l ? _r : _l;

    // One panel or two (max 2 for now). Ctrl+P: the active panel stays when one is removed, the window shrinks / grows by one
    // panel so the visible one keeps its size; the added panel opens the active panel's folder. Narrowing the window by hand
    // collapses to one panel on its own (not saved) and widening brings the second one back, unless the user removed it.
    private bool _inToggle;
    private int _lastCw;                                      // client width at the previous resize: panels are added back only while growing
    private int TwoMin => Px(800) + (Width - ClientSize.Width);          // window width below which two panels do not fit

    private void ShowOther()
    {
        if (Other.Path != _active.Path) Other.Navigate(_active.Path); else Other.Refresh2();
    }

    private void TogglePanes()
    {
        int delta = (_maxPane ? _active.Width : Other.Width) + Px(10);
        bool wasMax = WindowState == FormWindowState.Maximized;
        _inToggle = true;
        try
        {
            _maxPane = !_maxPane; bool single = _maxPane; _s.Change(s => s.SinglePane = single);
            if (!wasMax)
            {
                var wa = Screen.FromControl(this).WorkingArea;
                int dir = _maxPane ? -1 : 1, w = Math.Max(_maxPane ? MinimumSize.Width : TwoMin + Px(60), Width + dir * delta), left = Left;
                if (_active == _r) left -= dir * delta;          // the right panel stays where it is
                if (left < wa.Left) left = wa.Left;
                if (left + w > wa.Right) { left = Math.Max(wa.Left, wa.Right - w); w = Math.Min(w, wa.Width); }
                SetBounds(left, Top, w, Height);
            }
            PerformLayout();
            if (!_maxPane) ShowOther();
            _active.Focus();
        }
        finally { _inToggle = false; _lastCw = ClientSize.Width; }
    }

    protected override void OnLoad(EventArgs e) { base.OnLoad(e); _lastCw = ClientSize.Width; AutoPanes(); }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e); AutoPanes();
    }

    private void AutoPanes()
    {
        if (_inToggle || !IsHandleCreated || _bar == null || _active == null || WindowState == FormWindowState.Minimized) return;
        int cw = ClientSize.Width;
        bool grew = cw > _lastCw; _lastCw = cw;
        if (!_maxPane && cw < Px(800)) { _maxPane = true; PerformLayout(); }
        else if (_maxPane && grew && cw >= Px(860)) { _maxPane = false; PerformLayout(); }      // widened by hand: second panel comes back
    }

    public MainForm(string[] args)
    {
        _saved = new(_s);
        MainWindow = true;
        OnlineTransport.Config = _s;
        OnlineAuth.Notify = m => { if (IsHandleCreated) BeginInvoke(() => _active?.ShowMessage(m)); };
        OnlineAuth.AskClientId = () => IsHandleCreated ? (string?)Invoke(() => DarkDialog.Prompt(this, "OneDrive",
            "Paste the Application (client) ID of your own app registration (see README, \"OneDrive\"):", "")) : null;
        GoogleAuth.Notify = m => { if (IsHandleCreated) BeginInvoke(() => _active?.ShowMessage(m)); };
        GoogleAuth.AskClient = () => IsHandleCreated ? ((string, string)?)Invoke(() => DarkDialog.Fields(this, "Connect Google Drive",
            "Google gives apps like Twin no shared sign-in, so Twin needs an OAuth client of your own. It takes a few minutes, once:\n\n" +
            "1.  In the Google Cloud console, create a project and turn on the Google Drive API.\n" +
            "2.  Under Google Auth Platform, set up the consent screen (add your Google account as a test user, or publish the app).\n" +
            "3.  Create an OAuth client of type Desktop app and paste its two values here.\n\n" +
            "Twin keeps them in its settings file on this PC. The README has the details.",
            "Client ID", "Client secret", "Continue", "Open Google Cloud console", () => OnlineAuth.OpenBrowser("https://console.cloud.google.com/auth/clients"),
            (id, secret) => !id.EndsWith(".apps.googleusercontent.com", StringComparison.OrdinalIgnoreCase) ? "That does not look like a client ID. It ends with .apps.googleusercontent.com"
                : secret.Length < 10 ? "The client secret is missing. It is shown next to the client ID when you create the client." : null)) : null;
        // Diagnostics: --shot <png> [--light|--dark] [--size W,H] [--find mask] [--click x,y] renders the window to a PNG after the
        // panes loaded, then exits (screen capture is useless while the session is locked).
        string? shot = null; Size? shotSize = null;
        var rest = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--shot" && i + 1 < args.Length) shot = args[++i];
            else if (args[i] == "--click" && i + 1 < args.Length) { var xy = args[++i].Split(','); _testClick = new Point(int.Parse(xy[0]), int.Parse(xy[1])); }
            else if (args[i] == "--drop" && i + 2 < args.Length) { _testDrop = args[++i].Split(','); _testDropFiles = args[++i].Split('|'); }      // x,y,keys,commit(0/1)[,zip to open] file|file
            else if (args[i] == "--size" && i + 1 < args.Length) { var wh = args[++i].Split(','); shotSize = new Size(int.Parse(wh[0]), int.Parse(wh[1])); }
            else if (args[i] == "--newdir" && i + 1 < args.Length) _testNewDir = args[++i];
            else if (args[i] == "--type" && i + 1 < args.Length) _testType = args[++i];
            else if (args[i] == "--search" && i + 1 < args.Length) _testSearch = args[++i];
            else if (args[i] == "--addr" && i + 1 < args.Length) _testAddr = args[++i];
            else if (args[i] == "--searchback") _testSearchBack = 1;
            else if (args[i] == "--scontent") _argContent = true;
            else if (args[i] == "--nosub") _argNoSub = true;
            else if (args[i] == "--favkey") _testFavKey = true;
            else if (args[i] == "--busytest") _testBusy = 1;
            else if (args[i] == "--hint") _testHint = true;
            else if (args[i] == "--dlg") _testDlg = true;
            else if (args[i] == "--light") _s.Theme = "light";
            else if (args[i] == "--dark") _s.Theme = "dark";
            else rest.Add(args[i]);
        }
        args = rest.ToArray();
        if (shot != null)
        {
            _s.KeepFile = true;      // a picture must not change the user's settings
            _s.X = int.MinValue; _s.Maximized = false; _s.W = shotSize?.Width ?? 1100; _s.H = shotSize?.Height ?? 680;
            Shown += (_, _) => RunShot(shot);
        }
        ShellNew.Prefetch();
        _ready = shot != null;
        if (!_ready) { var ft = new System.Windows.Forms.Timer { Interval = 2500 }; ft.Tick += (_, _) => { ft.Stop(); ShowWhenReady(); }; ft.Start(); }      // safety: never stay hidden

        Theme.Mode = _s.Theme;
        TextEditor.CheckSpelling = _s.CheckSpelling;
        TextEditor.SpellingSwitched += () => _s.Change(s => s.CheckSpelling = TextEditor.CheckSpelling);
        Theme.Init(SynchronizationContext.Current);
        Text = TestBuild.Title("", TestBuild.Name);
        try { Icon = new Icon(Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")!); } catch { }
        MinimumSize = new Size(Px(360), Px(400));
        BackColor = Theme.P.Surround;
        _ratio = new(_s.Split);
        _glide = new(_ratio.Now);
        _glideTimer.Tick += (_, _) => { _glide.At(_glideClock.Elapsed.TotalMilliseconds); if (!_glide.Moving) _glideTimer.Stop(); PerformLayout(); };

        var want = new Rectangle(_s.X, _s.Y, _s.W, _s.H);
        if (_s.X != int.MinValue && Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(want)))
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = want;
        }
        else { StartPosition = FormStartPosition.CenterScreen; Size = new Size(_s.W, _s.H); }
        if (_s.Maximized) WindowState = FormWindowState.Maximized;

        Controls.Add(_l); Controls.Add(_r); Controls.Add(_split); Controls.Add(_bar);
        _barWanted = _s.ShowKeyBar || args.Contains("--keybar");
        Thumbnails.Shared.Enabled = _s.ShowPreviews; _bar.SetPreviews(_s.ShowPreviews);
        _maxPane = _s.SinglePane; ApplyMinSize();
        foreach (var sp in new[] { _l, _r }) if (_argNoSub || _argContent) sp.SetSearchOptions(!_argNoSub, _argContent);
        _active = _s.ActivePane == 1 ? _r : _l;
        _files = new FileCommands(this, () => _active, () => _maxPane ? null : Other, RefreshBoth, _work)
        {
            Patterns = () => (NamePatterns.Top(_s.FolderPatterns), NamePatterns.Top(_s.FilePatterns)),
            PatternUsed = (pat, folder) => { var now = DateTime.Now; _s.Change(s => NamePatterns.Record(folder ? s.FolderPatterns : s.FilePatterns, pat, now)); },
            PatternForgotten = (pat, folder) => _s.Change(s => NamePatterns.Forget(folder ? s.FolderPatterns : s.FilePatterns, pat)),
        };
        _hintTimer.Tick += (_, _) => HintTick();
        _hint.Chosen += row =>
        {
            _hintBlocked = true; _hint.Visible = false; _active.Focus();
            if (row.Do is { } act) BeginInvoke(act);
        };
        _hintTimer.Start();
        _closeTimer.Tick += (_, _) =>
        {
            if (Working || !CanFocus) return;
            StopWaiting();
            if (_work.Problem is { } problem) { _work.Forget(); DarkDialog.Info(this, "Twin", "Twin stayed open, because not everything went well:\n\n" + problem); return; }
            Close();
        };
        foreach (var p in new[] { _l, _r })
        {
            p.IsEnlarged = pane => _ratio.Enlarged(pane == _l);
            p.EnlargeToggled += pane => { _ratio.Toggle(pane == _l); Reshare(); };
            p.ViewClosed += () => { _ratio.ViewClosed(); Reshare(); };
            p.Across = () => _maxPane ? null : p == _l ? _r : _l;
            p.Activated += pane => { _active = pane; UpdateTitle(); _bar.Check(); };
            p.Invalidated += (_, _) => _bar.Check();      // another place, results: the bar follows
            p.MouseDown += (_, _) => MouseUsed(); p.MouseWheel += (_, _) => MouseUsed();
            p.Navigated += pane => { if (pane == _active) UpdateTitle(); if (!_ready && ++_firstLoads >= 2) ShowWhenReady(); };
            p.PlacesRequested += (pane, pt) => ShowPlaces(pane, pt);
            p.ItemsDropped += _files.Drop;
            p.ContextRequested += ShowContext;
            p.OnlineLinkEntered += OpenOnlineLink;
            p.Patterns = () => (NamePatterns.Top(_s.FolderPatterns), NamePatterns.Top(_s.FilePatterns));
            p.PatternForgotten += (pat, folder) => _s.Change(s => NamePatterns.Forget(folder ? s.FolderPatterns : s.FilePatterns, pat));
            p.PatternUsed += (pat, folder) => { var now = DateTime.Now; _s.Change(s => NamePatterns.Record(folder ? s.FolderPatterns : s.FilePatterns, pat, now)); };
            p.RecentSearches = () => _s.RecentSearches.ToList();
            p.SearchRemembered += text => _s.Change(s => SearchSuggestions.Record(s.RecentSearches, text));
            p.SearchForgotten += text => _s.Change(s => SearchSuggestions.Forget(s.RecentSearches, text));
            p.HistoryRequested += ShowNavHistory;
            p.ShowHidden = _s.ShowHidden;
            var cols = _s.Columns.Split(',');
            p.ColExt = cols.Contains("ext"); p.ColSize = cols.Contains("size"); p.ColBytes = cols.Contains("bytes"); p.ColDate = cols.Contains("date"); p.ColTime = cols.Contains("time"); p.ColAttr = cols.Contains("attr"); p.ColStatus = !cols.Contains("nostatus"); p.ColGit = !cols.Contains("nogit");
            p.ColumnsRequested += ShowColumns;
            p.FavoriteToggled += ToggleFavorite; p.IsFavorite = _saved.IsFavorite; p.IsHomePath = _saved.IsHome; p.ViewSwitched += x => _saved.SetTiles(x.Path, x.Tiles); p.Intercept = HintKey;
        }
        _l.SortKey = _s.LeftSort; _l.SortDesc = _s.LeftDesc;
        _r.SortKey = _s.RightSort; _r.SortDesc = _s.RightDesc;
        _split.Dragged += x =>
        {
            _ratio.Drag((double)(x - Px(8) - Px(5)) / Math.Max(1, ClientSize.Width - Px(16) - Px(10)));
            _glide.Jump(_ratio.Now);      // it follows the mouse
            PerformLayout();
        };
        _split.DoubleClicked += () => { _ratio.DoubleClick(_l.ShowsOther ? true : _r.ShowsOther ? false : null, () => _active.ToggleFull() ? _active == _r : null); Reshare(); };
        _bar.Clicked += Do;
        _bar.Off = c => Commands.For(c, At(_active, none: true)).Can == Can.Never;

        string home = Places.Home;
        if (!_s.OnlinePathsV2)
        {
            _s.Change(s =>
            {
                if (s.OnlinePathsV2) return;
                s.Favorites = s.Favorites.Select(OnlineServices.MigrateOld).ToList();
                s.FavoriteNames = s.FavoriteNames.ToDictionary(kv => OnlineServices.MigrateOld(kv.Key), kv => kv.Value);
                s.Left = OnlineServices.MigrateOld(s.Left); s.Right = OnlineServices.MigrateOld(s.Right);
                s.OnlinePathsV2 = true;
            });
        }
        // A folder that is gone opens as the nearest one above it, one whose drive is missing as the home folder (the panel says so). A saved online folder opens at once as an empty list with the loading indicator (only while signed in: no sign-in window at start-up).
        void Open(PaneView p, string arg, string saved)
        {
            string otherwise = Native.Known(Native.Documents) ?? home;
            if (arg.Length > 0 && Places.Resolve(arg, Environment.CurrentDirectory) is { } r) saved = r.Dir;
            else if (saved.Length == 0 || OnlinePath.Is(saved) && !OnlineServices.Of(saved).Ready(saved)) saved = otherwise;
            p.Start(saved, OnlinePath.Is(saved) || OnlinePath.Is(_saved.Home) ? otherwise : _saved.Home);
        }
        Open(_l, args.Length > 0 ? args[0] : "", _s.Left);
        Open(_r, args.Length > 1 ? args[1] : "", _s.Right);
    }


    private Updater? _updater;
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e); _active.Focus();
        if (_s.Problem is { } problem) BeginInvoke(() => DarkDialog.Info(this, "Settings", problem));
        if (Environment.GetCommandLineArgs().Contains("--shot")) return;
        Task.Run(Native.LoadForShare);
        _updater = new Updater(_s.AutoUpdate);
        _updater.Result += m => _active.ShowMessage(m);
    }

    // Per-monitor DPI: the system moves/resizes the window; fonts and metrics are rebuilt by the controls, layout here.
    private void ApplyMinSize() => MinimumSize = new Size(Px(360), Px(400));
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ApplyMinSize(); DialogCenter.Install(this); }
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        _hint.Visible = false;
        ApplyMinSize();
        PerformLayout();
        Invalidate(true);
    }

    // Preset folders (Home, Downloads, Documents, AppData…) already have shortcuts and cannot be favourites.
    private static bool IsPreset(string path)
    {
        return Places.Quick().Concat(Places.Extra()).Any(x => PaneLocation.Same(x.Path, path));
    }

    private void GoFavorite(int n) { if (_saved.FavoriteAt(n) is { } p) OpenFavorite(_active, p); else _active.ShowMessage("No favorite on this key"); }
    private void OpenFavorite(PaneView pane, string path) => pane.Navigate(path, tiles: _saved.InTiles(path));

    // Other windows may have saved places meanwhile.
    protected override void OnActivated(EventArgs e) { base.OnActivated(e); _s.Refresh(); }

    // F4: share the selected items (or the one under the cursor) through the shell's Share command.
    private void ShareSelected()
    {
        var items = _active.Targets();
        if (!Native.ShareItems(Handle, items.Select(_active.PathOf).ToList())) _active.ShowMessage("Share is not available: " + Native.LastShareError);
    }

    // Home button in the address bar: marks this folder as the one home (Ctrl+;); on the home folder itself it goes back to the user folder.
    private void ToggleHome(PaneView pane)
    {
        var p = pane.Path; if (p.Length == 0) return;
        if (_saved.IsHome(p))
        {
            if (!_saved.OwnHome) { pane.ShowMessage("This is your home folder (Ctrl+;)"); return; }
            _saved.SetHome(null); pane.ShowMessage("Home reset to the user folder");
        }
        else { _saved.SetHome(p); pane.ShowMessage("Home folder set (Ctrl+;)"); }
        _l.Invalidate(); _r.Invalidate();
        if (_hint.Visible) ShowHint();
    }

    private void ToggleFavorite(PaneView pane)
    {
        var p = pane.Path; if (p.Length == 0) return;
        if (IsPreset(p)) { pane.ShowMessage("This is a preset folder; it already has its own shortcut"); return; }
        if (_saved.IsFavorite(p)) { _saved.Remove(p); pane.ShowMessage("Removed from favorites"); }
        else
        {
            string? name = null;
            if (OnlinePath.Is(p))
            {
                // an online folder has no name worth showing in menus: ask for a friendly one
                name = DarkDialog.Prompt(this, "Favorite", "Name for this favorite:", OnlineServices.Of(p).DisplayName(p));
                if (name == null) return;
            }
            int n = _saved.Add(p, name?.Trim(), pane.Tiles);
            pane.ShowMessage(n <= 9 ? $"Favorite added: {FavKey(n)}" : "Favorite added (places menu)");
        }
        _l.Invalidate(); _r.Invalidate();
        if (_hint.Visible) ShowHint();      // the card lists the favourites: keep it current
    }

    private static string FavKey(int n) => $"Ctrl+Shift+{n}";


    protected override void OnTheme()
    {
        base.OnTheme();
        BackColor = Theme.P.Surround;
        _split.Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_ratio == null) return;      // (the base constructor lays out before there is anything)
        _bar.Visible = _barWanted && _bar.FitsFully(ClientSize.Width - Px(16));
        int w = ClientSize.Width, h = ClientSize.Height, m = Px(8), bh = _bar.Visible ? Px(34) : Px(6), gap = Px(10), top = Px(2);
        int ph = Math.Max(10, h - bh - top - Px(2));
        _bar.SetBounds(m, h - bh, Math.Max(10, w - 2 * m), _bar.Visible ? bh : 0);
        if (_maxPane)
        {
            _active.Visible = true; Other.Visible = false; _split.Visible = false; _active.Away = false; Other.Away = true;
            _active.SetBounds(m, top, w - 2 * m, ph);
            return;
        }
        _l.Visible = _r.Visible = _split.Visible = true; _l.Away = _r.Away = false;
        int lw = (int)((w - 2 * m - gap) * _glide.Shown);
        bool moved = Place(_l, m, top, lw, ph);
        moved |= Place(_split, m + lw, top, gap, ph);
        moved |= Place(_r, m + lw + gap, top, w - 2 * m - lw - gap, ph);
        // Drawn at once, both panels and what is in them: a paint that waits its turn comes only when the mouse rests, and the panels would trail behind the divider.
        if (moved && Visible) RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, 0x100 | 0x80 /* RDW_UPDATENOW | RDW_ALLCHILDREN */);
    }

    // Moves without taking the old picture along: Windows would show it at the new place until the repaint, a flicker at the outer edge of a panel that grows to the left.
    private static bool Place(Control c, int x, int y, int w, int h)
    {
        const uint NoZOrder = 0x4, NoActivate = 0x10, NoCopyBits = 0x100;
        if (c.Bounds == new Rectangle(x, y, w, h)) return false;
        if (!c.IsHandleCreated) c.SetBounds(x, y, w, h);
        else SetWindowPos(c.Handle, IntPtr.Zero, x, y, w, h, NoZOrder | NoActivate | NoCopyBits);
        return true;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    // The division changed by itself (double click, enlarge button, view closed): the panels glide to it.
    private void Reshare()
    {
        _glide.Head(_ratio.Now, _glideClock.Elapsed.TotalMilliseconds);
        if (_glide.Moving) _glideTimer.Start();
        PerformLayout();
    }

    private void UpdateTitle()
    {
        Text = TestBuild.Title(PaneLocation.TitleOf(_active.Path), TestBuild.Name);
    }

    // ---- closing while file work is running -----------------------------------------------------------------------
    // The work runs in this process and would be cut off: an archive that is being changed would be lost. So closing waits for it.
    private readonly System.Windows.Forms.Timer _closeTimer = new() { Interval = 300 };      // runs while Twin waits for the end of the work to close
    private bool _shutdown;      // it waits because Windows wants to shut down
    private void StopWaiting() { _closeTimer.Stop(); if (_shutdown) ShutdownBlockReasonDestroy(Handle); _shutdown = false; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool ShutdownBlockReasonCreate(IntPtr h, string reason);
    [DllImport("user32.dll")] private static extern bool ShutdownBlockReasonDestroy(IntPtr h);

    private bool Working => _work.Any || Native.ShellAtWork();      // (a drop or the Explorer menu: the shell copies on its own)

    private bool MayClose(CloseReason why)
    {
        if (!Working) return true;
        string what = _work.Any ? _work.What : "copying";
        StopWaiting();
        if (why == CloseReason.WindowsShutDown) { _shutdown = true; _work.Forget(); ShutdownBlockReasonCreate(Handle, "Twin is still " + what); _closeTimer.Start(); return false; }      // Windows waits (or asks), then Twin closes on its own
        _work.Forget();
        if (!DarkDialog.Confirm(this, "Twin", $"Twin is still {what}. Closing now would cut it off.", "Close when finished", no: "Keep open")) return false;
        _closeTimer.Start();      // (also when it has just finished: it may have failed while the question was open)
        _active.ShowMessage($"Closing when finished ({what})");
        return false;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!MayClose(e.CloseReason)) { e.Cancel = true; return; }
        base.OnFormClosing(e);
        _ = _l.EndEdit(); _ = _r.EndEdit();
        var unsaved = TextEditor.Wait(TimeSpan.FromSeconds(20));      // (an upload of the last changes)
        if (unsaved.Length > 0 && e.CloseReason != CloseReason.WindowsShutDown) DarkDialog.Confirm(this, "Twin", unsaved, "OK", no: "Close");
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds; bool max = WindowState == FormWindowState.Maximized;
        _s.Change(s =>
        {
            s.Left = _l.Path; s.Right = _r.Path;
            s.LeftSort = _l.SortKey; s.LeftDesc = _l.SortDesc; s.RightSort = _r.SortKey; s.RightDesc = _r.SortDesc;
            s.ActivePane = _active == _r ? 1 : 0; s.Split = _ratio.Own; s.Maximized = max;
            s.X = b.X; s.Y = b.Y; s.W = b.Width; s.H = b.Height;
        });
    }

    protected override void WndProc(ref Message m)
    {
        if (ShellMenu.Active && m.Msg is 0x117 or 0x2B or 0x2C or 0x120 && ShellMenu.Handle(ref m)) return;
        if (m.Msg == 0x16 /*WM_ENDSESSION*/ && m.WParam == IntPtr.Zero && _shutdown) StopWaiting();      // the shutdown was called off: Twin stays
        if (!_filled && IsWindowVisible(Handle)) FillFirstFrame();
        if (m.Msg == 0x14 /*WM_ERASEBKGND*/ && m.WParam != IntPtr.Zero)
        {
            // dark background for whatever is not painted yet (the double-buffered form would skip the erase)
            using (var g = Graphics.FromHdc(m.WParam)) g.Clear(Theme.P.Surround);
            m.Result = (IntPtr)1; return;
        }
        base.WndProc(ref m);
        if (m.Msg == 0x47 /*WM_WINDOWPOSCHANGED*/ && (Marshal.ReadInt32(m.LParam, IntPtr.Size * 2 + 16) & 0x40 /*SWP_SHOWWINDOW*/) != 0) PaintNow();
    }

    // ---- keys ---------------------------------------------------------------------------------------------------
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyEx(uint code, uint mapType, IntPtr hkl);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, [Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder buf, int len, uint flags, IntPtr hkl);

    // The character a key types (no modifiers) on the current layout; two lookups because dead keys / odd layouts fool one of them.
    private static char KeyChar(Keys k)
    {
        uint vk = (uint)(k & Keys.KeyCode);
        var hkl = GetKeyboardLayout(0);
        char c = (char)(MapVirtualKeyEx(vk, 2, hkl) & 0x7FFF);
        if (c != 0 && !char.IsControl(c)) return c;
        var sb = new System.Text.StringBuilder(4);
        uint scan = MapVirtualKeyEx(vk, 0, hkl);
        return ToUnicodeEx(vk, scan, new byte[256], sb, sb.Capacity, 4, hkl) == 1 ? sb[0] : '\0';
    }

    // Does this key with Shift (Czech, French: digits) or with AltGr (German: brackets) type something?
    private static bool Types(Keys k, bool altGr)
    {
        var hkl = GetKeyboardLayout(0); var state = new byte[256]; foreach (var m in altGr ? new[] { Keys.ControlKey, Keys.Menu } : new[] { Keys.ShiftKey }) state[(int)m] = 0x80;
        var sb = new System.Text.StringBuilder(4);
        int n = ToUnicodeEx((uint)k, MapVirtualKeyEx((uint)k, 0, hkl), state, sb, sb.Capacity, 4, hkl);
        return altGr ? n < 0 || n == 1 && !char.IsControl(sb[0]) : n == 1 && char.IsDigit(sb[0]);      // (< 0: an accent that waits for its letter)
    }

    private static bool Is(Keys k, char c) => KeyChar(k) == c ||
        (c == ';' && (k == Keys.Oem1 || k == Keys.Oem3)) ||          // ';' sits on a different key on Czech / US layouts
        (c == '.' && k == Keys.OemPeriod);

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (Typing) return base.ProcessCmdKey(ref msg, keyData);
        if (Run(keyData)) return true;
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private bool Run(Keys keyData)
    {
        var k = keyData & Keys.KeyCode;
        if (k == Keys.Escape && (keyData & (Keys.Control | Keys.Alt | Keys.Shift)) == 0 && OnlineServices.All.Any(s => s.CancelSignIn())) return true;      // waiting for the sign-in page: give up
        bool ctrl = (keyData & Keys.Control) != 0, shift = (keyData & Keys.Shift) != 0, alt = (keyData & Keys.Alt) != 0;
        // while the Ctrl card is up: Ctrl+arrows move its highlight, Ctrl+Enter runs the highlighted action
        if (_hint.Visible && ctrl && !shift && !alt)
        {
            if (k is Keys.Up or Keys.Down or Keys.Left or Keys.Right) { _hint.Pick(k); return true; }
            if (k == Keys.Enter && _hint.RunSelected()) return true;
        }
        if (ctrl && k != Keys.ControlKey) { _hintBlocked = true; _hint.Visible = false; }     // a real shortcut: the hint card has done its job

        if (k >= Keys.D0 && k <= Keys.D9)
            if (shift && !ctrl && !alt && Types(k, false) || ctrl && alt && !shift && GetAsyncKeyState((int)Keys.RMenu) < 0 && Types(k, true)) return false;      // it is typed text
        // digits and punctuation (by the character they type): hot paths, favourites, the other panel's folder, home, terminal (Commands.JumpOf)
        var (jump, n) = Commands.JumpOf(keyData, c => Is(k, c), _active.QuickActive);
        if (jump != Jump.None && !(_maxPane && Commands.NeedsOther(jump)))      // (with one panel those that involve the other panel do nothing)
            switch (jump)
            {
                case Jump.HotSet: if (_active.Path.Length > 0) { _saved.SetHot(n, _active.Path); _active.ShowMessage($"Hot path {n} = {_active.Path}"); } break;
                case Jump.Favorite: GoFavorite(n); break;
                case Jump.HotOther: if (_saved.Hot(n) is { } po) Other.Navigate(po); break;
                case Jump.HotGo: if (_saved.Hot(n) is { } p) _active.Navigate(p); break;
                case Jump.OtherFolder: if (Other.Path != _active.Path) _active.Navigate(Other.Path); break;
                case Jump.Home: _active.Navigate(_saved.Home); break;
                case Jump.Terminal: Do(Cmd.Terminal); break;
            }
        if (jump != Jump.None) return true;

        if (Commands.Find(keyData) is not { } c) return false;
        Do(c);
        return true;
    }

    // What a command would find in this panel. items = what a menu is for (else the marked items or the one under the cursor), none = only the place counts, clip = look at the clipboard.
    private Situation At(PaneView pane, IReadOnlyList<Entry>? items = null, bool none = false, bool clip = false)
    {
        static Situation Place(PaneView p, Situation? other = null) => new(p.Where, p.InResults, Array.Empty<Entry>(), null, other);
        var s = Place(pane, _maxPane ? null : Place(pane == _l ? _r : _l));
        return none ? s : s with { Items = items ?? pane.Targets(), Cursor = items != null ? items.FirstOrDefault() : pane.Current is { IsUp: false } c ? c : null, Clipboard = clip && Clip.HasItems };
    }

    // With the F3 view open the list and the view change sides (the panels themselves move, with all they hold); else the two folders do.
    private void SwapPanels()
    {
        if (!_l.ShowsOther && !_r.ShowsOther) { var (a, b) = (_l.Path, _r.Path); _l.Navigate(b); _r.Navigate(a); return; }
        (_l, _r) = (_r, _l);
        _ratio.Swapped(); _glide.Jump(_ratio.Now); PerformLayout();
        _l.Invalidate(); _r.Invalidate();
    }

    // Runs a command on the active panel (its keys and where it is available: Commands.cs).
    private void Do(Cmd c)
    {
        if (c == Cmd.Paste && _files.PastePath()) return;
        if (c == Cmd.OpenWith && _active.ToggleFull()) return;      // F3 over a picture shows it, also where there is no "Open with" (online drives)
        if (c == Cmd.SwitchPanel && _active.SwitchView()) return;      // Tab goes between the F3 view and the list, not to the other panel
        if (c == Cmd.Edit && _active.EditText()) return;      // over a text that is shown: edited there, online drives too
        if (Commands.For(c, At(_active, clip: c == Cmd.Paste)) is { Ok: false } no) { _active.ShowMessage(no.Why); return; }
        switch (c)
        {
            case Cmd.Help: ShowHelp(); break;
            case Cmd.Rename: _active.BeginRename(); break;
            case Cmd.OpenWith: OpenWithSelected(); break;
            case Cmd.Share: ShareSelected(); break;
            case Cmd.Copy: _files.CopyMove(false); break;
            case Cmd.Move: _files.CopyMove(true); break;
            case Cmd.New: MakeDir(); break;
            case Cmd.NewFile: NewFile(); break;
            case Cmd.Delete: _files.DeleteItems(false); break;
            case Cmd.DeleteForever: _files.DeleteItems(true); break;
            case Cmd.Edit: EditFile(); break;
            case Cmd.Reveal: RevealInExplorer(); break;
            case Cmd.Cut: _files.Copy(true); break;
            case Cmd.ClipCopy: _files.Copy(false); break;
            case Cmd.Paste: _files.Paste(); break;
            case Cmd.Compress: _files.Compress(); break;
            case Cmd.Extract: _files.Extract(false); break;
            case Cmd.SwitchPanel: if (!_maxPane) Other.Focus(); break;
            case Cmd.PlacesLeft: ShowPlaces(_maxPane ? _active : _l); break;
            case Cmd.PlacesRight: ShowPlaces(_maxPane ? _active : _r); break;
            case Cmd.Places: ShowPlaces(_active); break;
            case Cmd.ChangeDir: ChangeDir(); break;
            case Cmd.Search: _active.BeginSearch(); break;
            case Cmd.History: ShowHistory(); break;
            case Cmd.OpenInExplorer: OpenInExplorer(_active.Path); break;
            case Cmd.Refresh: _active.Reload(); break;
            case Cmd.OpenInOther: Other.Navigate(_active.Path); break;
            case Cmd.LocateRight: LocateInOther(true); break;
            case Cmd.LocateLeft: LocateInOther(false); break;
            case Cmd.SwapPanels: SwapPanels(); break;
            case Cmd.Compare: CompareDirs(); break;
            case Cmd.DirSizes: _active.CalcDirSizes(true); break;
            case Cmd.DirSizesMarked: _active.CalcDirSizes(false); break;
            case Cmd.Filter: Filter(); break;
            case Cmd.DriveInfo: DriveInfoDialog(); break;
            case Cmd.Hidden: bool hidden = !_s.ShowHidden; _s.Change(s => s.ShowHidden = hidden); _l.ShowHidden = _r.ShowHidden = hidden; _l.Reload(); _r.Reload(); break;
            case Cmd.TogglePanels: TogglePanes(); break;
            case Cmd.Maximize: WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; break;
            case Cmd.Minimize: WindowState = FormWindowState.Minimized; break;
            case Cmd.Previews: bool prev = Thumbnails.Shared.Enabled = !Thumbnails.Shared.Enabled; _s.Change(s => s.ShowPreviews = prev); _bar.SetPreviews(prev); _l.Invalidate(); _r.Invalidate(); break;
            case Cmd.KeyBar: bool bar = _barWanted = !_barWanted; _s.Change(s => s.ShowKeyBar = bar); PerformLayout(); break;
            case Cmd.Theme:
                Theme.SetMode(Theme.Mode == "auto" ? "dark" : Theme.Mode == "dark" ? "light" : "auto");
                var mode = Theme.Mode; _s.Change(s => s.Theme = mode);
                _active.ShowMessage(mode == "auto" ? "Theme: follows Windows" : $"Theme: always {mode}"); break;
            case Cmd.Properties: _active.ShowProps(); break;
            case Cmd.CopyPath: _active.CopyNames(true); break;
            case Cmd.CopyName: _active.CopyNames(false); break;
            case Cmd.Terminal: Native.Terminal(_active.Path); break;
            case Cmd.Update: _active.ShowMessage("Checking for updates..."); _ = (_updater ??= new Updater(_s.AutoUpdate)).CheckAsync(manual: true); break;
        }
    }


}
