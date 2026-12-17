using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Twin;

internal sealed class SplitBar : Control
{
    public event Action<int>? Dragged;       // x in parent coordinates
    public SplitBar() { Cursor = Cursors.SizeWE; SetStyle(ControlStyles.Selectable, false); TabStop = false; }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (e.Button == MouseButtons.Left) Dragged?.Invoke(Left + e.X); }
    public event Action? Reset;
    protected override void OnDoubleClick(EventArgs e) { base.OnDoubleClick(e); Reset?.Invoke(); }
    protected override void OnPaint(PaintEventArgs e) => e.Graphics.Clear(Theme.P.Surround);
}

internal sealed class MainForm : ThemedForm
{
    private readonly Settings _s = Settings.Load();
    private readonly SavedPlaces _saved;
    private readonly PaneView _l = new(), _r = new();
    private readonly KeyBar _bar = new();
    private bool _barWanted;                                   // Ctrl+B setting; the bar is still hidden when it would not fit
    private readonly SplitBar _split = new();
    private PaneView _active;
    private readonly FileCommands _files;
    private readonly RunningWork _work = new();
    private double _ratio;
    private bool _maxPane;
    private Point? _testClick;
    private string[]? _testDrop; private string[] _testDropFiles = Array.Empty<string>();
    private int _testBusy;
    private bool _testHint, _testDlg, _testFavKey;
    private string? _testNewDir;
    private string? _testType, _testSearch, _testAddr;
    private bool _argContent, _argNoSub, _argExact;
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
        OnlineDrive.Config = _s;
        OnlineAuth.Notify = m => { if (IsHandleCreated) BeginInvoke(() => _active?.ShowMessage(m)); };
        OnlineAuth.AskClientId = () => IsHandleCreated ? (string?)Invoke(() => DarkDialog.Prompt(this, "OneDrive",
            "Paste the Application (client) ID of your own app registration (see README, \"OneDrive\"):", "")) : null;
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
            else if (args[i] == "--sexact") _argExact = true;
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
        Theme.Init(SynchronizationContext.Current);
        Text = "Twin";
        try { Icon = new Icon(Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")!); } catch { }
        MinimumSize = new Size(Px(360), Px(400));
        BackColor = Theme.P.Surround;
        _ratio = Math.Clamp(_s.Split, 0.15, 0.85);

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
        _maxPane = _s.SinglePane; ApplyMinSize();
        foreach (var sp in new[] { _l, _r }) if (_argNoSub || _argContent || _argExact) sp.SetSearchOptions(!_argNoSub, _argContent, _argExact);
        _active = _s.ActivePane == 1 ? _r : _l;
        _files = new FileCommands(this, () => _active, () => _maxPane ? null : Other, RefreshBoth, _work);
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
            p.Activated += pane => { _active = pane; UpdateTitle(); };
            p.MouseDown += (_, _) => MouseUsed(); p.MouseWheel += (_, _) => MouseUsed();
            p.Navigated += pane => { if (pane == _active) UpdateTitle(); if (!_ready && ++_firstLoads >= 2) ShowWhenReady(); };
            p.PlacesRequested += (pane, pt) => ShowPlaces(pane, pt);
            p.ItemsDropped += _files.Drop;
            p.ContextRequested += ShowContext;
            p.OnlineLinkEntered += OpenOnlineLink;
            p.HistoryRequested += ShowNavHistory;
            p.ShowHidden = _s.ShowHidden;
            var cols = _s.Columns.Split(',');
            p.ColExt = cols.Contains("ext"); p.ColSize = cols.Contains("size"); p.ColBytes = cols.Contains("bytes"); p.ColDate = cols.Contains("date"); p.ColTime = cols.Contains("time"); p.ColAttr = cols.Contains("attr"); p.ColStatus = !cols.Contains("nostatus"); p.ColGit = !cols.Contains("nogit");
            p.ColumnsRequested += ShowColumns;
            p.FavoriteToggled += ToggleFavorite; p.IsFavorite = _saved.IsFavorite; p.IsHomePath = _saved.IsHome; p.Intercept = HintKey;
        }
        _l.SortKey = _s.LeftSort; _l.SortDesc = _s.LeftDesc;
        _r.SortKey = _s.RightSort; _r.SortDesc = _s.RightDesc;
        _split.Dragged += x =>
        {
            _ratio = Math.Clamp((double)(x - Px(8) - Px(5)) / Math.Max(1, ClientSize.Width - Px(16) - Px(10)), 0.15, 0.85);
            if (Math.Abs(_ratio - 0.5) < 0.012) _ratio = 0.5;      // sticky centre
            PerformLayout();
        };
        _split.Reset += () => { _ratio = 0.5; PerformLayout(); };
        _bar.Clicked += Do;

        string home = Places.Home;
        if (!_s.OnlinePathsV2)
        {
            _s.Change(s =>
            {
                if (s.OnlinePathsV2) return;
                s.Favorites = s.Favorites.Select(OnlineDrive.MigrateOld).ToList();
                s.FavoriteNames = s.FavoriteNames.ToDictionary(kv => OnlineDrive.MigrateOld(kv.Key), kv => kv.Value);
                s.Left = OnlineDrive.MigrateOld(s.Left); s.Right = OnlineDrive.MigrateOld(s.Right);
                s.OnlinePathsV2 = true;
            });
        }
        // A folder that is gone opens as the nearest one above it, one whose drive is missing as the home folder (the panel says so). A saved online folder opens at once as an empty list with the loading indicator (only while signed in: no sign-in window at start-up).
        void Open(PaneView p, string arg, string saved)
        {
            string otherwise = Native.Known(Native.Documents) ?? home;
            if (arg.Length > 0 && Places.Resolve(arg, Environment.CurrentDirectory) is { } r) saved = r.Dir;
            else if (saved.Length == 0 || OnlinePath.Is(saved) && !OnlineDrive.Ready(saved)) saved = otherwise;
            p.Start(saved, OnlinePath.Is(saved) || OnlinePath.Is(_saved.Home) ? otherwise : _saved.Home);
        }
        Open(_l, args.Length > 0 ? args[0] : "", _s.Left);
        Open(_r, args.Length > 1 ? args[1] : "", _s.Right);
    }

    private void RunShot(string shot)
    {
        var t = new System.Windows.Forms.Timer { Interval = 1500 };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (_testAddr != null) { _l.DebugAddr(_testAddr); _testAddr = null; t.Interval = 3000; t.Start(); return; }
            if (_testSearch != null) { _l.DebugSearch(_testSearch); _testSearch = null; t.Interval = 3000; t.Start(); return; }
            if (_testSearchBack == 1) { _l.Navigate(@"C:\Windows\Fonts"); _testSearchBack = 2; t.Interval = 1500; t.Start(); return; }      // search, leave the results, then Back
            if (_testSearchBack == 2) { _l.GoBack(); _testSearchBack = 0; t.Interval = 3000; t.Start(); return; }
            if (_testType != null) { _l.DebugType(_testType); _testType = null; t.Interval = 300; t.Start(); return; }
            if (_testNewDir != null) { try { _l.DebugNewFolder(_testNewDir); } catch (Exception ex) { File.WriteAllText(shot + ".exception.txt", ex.ToString()); } _testNewDir = null; t.Interval = 1500; t.Start(); return; }
            if (_testClick is { } cp)
            {
                try { _l.DebugClick(cp.X, cp.Y); }
                catch (Exception ex) { File.WriteAllText(shot + ".exception.txt", ex.ToString()); }
            }
            if (_testDrop is { Length: 5 } tz) { _l.Navigate(tz[4]); _testDrop = tz[..4]; t.Start(); return; }
            if (_testDrop is { } td) { _testDrop = null; File.WriteAllText(shot + ".drop.txt", _l.DebugDrop(int.Parse(td[0]), int.Parse(td[1]), uint.Parse(td[2]), td[3] == "1", _testDropFiles)); t.Interval = td[3] == "1" ? 2500 : 100; t.Start(); return; }
            if (_testFavKey) { _s.Change(s => s.Favorites = new() { @"C:\Windows\System32" }); Run(Keys.Control | Keys.Shift | Keys.D1); t.Interval = 1200; _testFavKey = false; t.Start(); return; }
            if (_testBusy == 1) { _l.DebugBusy(); t.Interval = 3000; _testBusy = 2; t.Start(); return; }
            if (_testBusy == 2) { File.WriteAllText(shot + ".busy.txt", _l.BusyStats()); Snap(shot + ".busy.png"); _l.Navigate(@"C:\Windows\Fonts"); t.Interval = 800; _testBusy = 0; t.Start(); return; }      // leaving the loading folder must end the indicator
            if (_testDlg) DarkDialog.Snapshot(this, shot + ".dlg.png");
            if (_testDlg) { using var hd = new HelpDialog(); hd.Show(this); Application.DoEvents(); using var hbm = new Bitmap(hd.Width, hd.Height); hd.DrawToBitmap(hbm, new Rectangle(0, 0, hd.Width, hd.Height)); hbm.Save(shot + ".help.png"); hd.Close(); }
            if (_testHint) { ShowHint(); Application.DoEvents(); using var hb = new Bitmap(_hint.Width, _hint.Height); _hint.DrawToBitmap(hb, new Rectangle(0, 0, hb.Width, hb.Height)); hb.Save(shot + ".hint.png"); }
            Snap(shot);
            Close();
        };
        t.Start();
    }

    private void Snap(string file)
    {
        File.WriteAllText(file + ".txt", $"dpi={DeviceDpi} client={ClientSize} size={Size} l={_l.Bounds} bar={_bar.Bounds} {_bar.Visible} min={MinimumSize} hint={_hint.Bounds} {_hint.Visible}");
        using var bmp = new Bitmap(Width, Height);
        DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
        bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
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

    private void GoFavorite(int n) { if (_saved.FavoriteAt(n) is { } p) _active.Navigate(p); else _active.ShowMessage("No favorite on this key"); }

    // Other windows may have saved places meanwhile.
    protected override void OnActivated(EventArgs e) { base.OnActivated(e); _s.Refresh(); }

    // F4: share the selected items (or the one under the cursor) through the shell's Share command.
    private void ShareSelected()
    {
        var items = _active.Targets();
        if (items.Count == 0) return;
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
                name = DarkDialog.Prompt(this, "Favorite", "Name for this favorite:", OnlineDrive.DisplayName(p));
                if (name == null) return;
            }
            int n = _saved.Add(p, name?.Trim());
            pane.ShowMessage(n <= 9 ? $"Favorite added: {FavKey(n)}" : "Favorite added (places menu)");
        }
        _l.Invalidate(); _r.Invalidate();
        if (_hint.Visible) ShowHint();      // the card lists the favourites: keep it current
    }

    private static string FavKey(int n) => $"Ctrl+Shift+{n}";

    // Keys the Ctrl card needs before the panel handles them (Ctrl+arrows would scroll the list otherwise).
    private bool HintKey(Keys keyData)
    {
        var k = keyData & Keys.KeyCode;
        var mods = keyData & (Keys.Control | Keys.Shift | Keys.Alt);
        // favourites: Ctrl+Shift+1..9 (also while the card is up)
        if (k >= Keys.D1 && k <= Keys.D9 && mods == (Keys.Control | Keys.Shift))
        {
            _hintBlocked = true; _hint.Visible = false;
            GoFavorite(k - Keys.D0);
            return true;
        }
        if (!_hint.Visible || mods != Keys.Control) return false;
        if (k is Keys.Up or Keys.Down or Keys.Left or Keys.Right) { _hint.Pick(k); return true; }
        return k == Keys.Enter && _hint.RunSelected();
    }
    // ---- Ctrl held: show where the next key leads ----------------------------------------------------------------
    // Ctrl + mouse (marking, opening the menu) is a use of Ctrl like any other: no card until it is pressed again.
    private void MouseUsed() { if ((ModifierKeys & Keys.Control) == 0) return; _hintBlocked = true; _hint.Visible = false; }

    private bool Typing => _l.Editing || _r.Editing;      // a text box has the keys, in whichever panel

    private void HintTick()
    {
        if (_testHint) return;
        bool ctrl = (GetAsyncKeyState(0x11) & 0x8000) != 0;
        bool overHint = _hint.Visible && _hint.Bounds.Contains(MousePosition);
        bool others = (GetAsyncKeyState(0x10) & 0x8000) != 0 || (GetAsyncKeyState(0x12) & 0x8000) != 0 || (MouseButtons != MouseButtons.None && !overHint);
        if (!ctrl) _hintBlocked = false; else if (MouseButtons != MouseButtons.None && !overHint) _hintBlocked = true;
        if (ctrl && !others && !_hintBlocked && ActiveForm == this && !Typing)
        {
            long now = Environment.TickCount64;
            if (_ctrlSince == 0) _ctrlSince = now;
            else if (!_hint.Visible && now - _ctrlSince > 450) ShowHint();
        }
        else
        {
            _ctrlSince = 0;
            if (_hint.Visible)
            {
                // releasing Ctrl confirms a highlight made with the keyboard; no highlight or the Cancel row = nothing happens
                if (!ctrl && _hint.Kbd) _hint.RunSelected();
                _hint.Visible = false;
            }
        }
    }

    private void ShowHint()
    {
        var left = new List<HintOverlay.Row> { new("\u2013", "Do nothing") };      // first and selected by default: release Ctrl to cancel
        for (int n = 1; n <= 9; n++)
        {
            var p = _saved.Hot(n);
            if (p == null) { left.Add(new(n.ToString(), "not set", null, true)); continue; }
            left.Add(new(n.ToString(), Places.NameOf(p), () => _active.Navigate(p)));
        }
        // favourites have their own keys (Ctrl+Shift+1..9, shown here as Shift+1..9), the digits stay with the preset folders
        var favRows = _saved.Favorites().Take(9).Select(f => new HintOverlay.Row("\u21E7" + f.Number, f.Name, () => _active.Navigate(f.Path), !f.There)).ToList();      // dim = cannot be reached now
        static string L(Cmd c) => Commands.Letter(c);
        var go = new List<HintOverlay.Row>
        {
            new(".", "Other panel’s folder", () => { if (!_maxPane && Other.Path != _active.Path) _active.Navigate(Other.Path); }),
            new(";", "Home", () => _active.Navigate(_saved.Home)),
            new("\\", "Root of the drive", _active.GoRoot),
            new(L(Cmd.ChangeDir), "Path or search…", ChangeDir),
            new(L(Cmd.Search), "Search here", _active.BeginSearch),
            new("", "This folder"),                                // an empty key = group heading
            new("D", "Favorite on/off", () => ToggleFavorite(_active)),
            new(L(Cmd.Refresh), "Refresh", _active.Reload),
        };
        var files = new List<HintOverlay.Row>
        {
            new(Commands.Key(Cmd.Compress), "Compress to ZIP", () => Do(Cmd.Compress)),
            new(Commands.Key(Cmd.Extract), "Extract ZIP", () => Do(Cmd.Extract)),
            new("", "Selection"),
            new("A", "Select all", () => _active.SelectAllItems(true)),
            new("W", "Restore selection", _active.RestoreSelection),
            new("", "Window"),
            new(L(Cmd.SwapPanels), "Swap panels", () => Do(Cmd.SwapPanels)),
            new(L(Cmd.Hidden), "Hidden files", () => Do(Cmd.Hidden)),
            new(L(Cmd.KeyBar), "Key bar on/off", () => Do(Cmd.KeyBar)),
            new(L(Cmd.TogglePanels), "One / two panels", TogglePanes),
        };
        _hint.SetContent(new("Go to folder", left), new("Favorites", favRows), new("Navigate", go), new("Archives", files));
        if (!_hint.PlaceIn(RectangleToScreen(ClientRectangle))) { _hint.Visible = false; return; }      // window too small for the card
        _hint.ShowOver(this);
    }

    protected override void OnTheme()
    {
        base.OnTheme();
        BackColor = Theme.P.Surround;
        _split.Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_bar == null) return;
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
        int lw = (int)((w - 2 * m - gap) * _ratio);
        _l.SetBounds(m, top, lw, ph);
        _split.SetBounds(m + lw, top, gap, ph);
        _r.SetBounds(m + lw + gap, top, w - 2 * m - lw - gap, ph);
    }

    private void UpdateTitle()
    {
        Text = PaneLocation.TitleOf(_active.Path) + " - Twin";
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
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds; bool max = WindowState == FormWindowState.Maximized;
        _s.Change(s =>
        {
            s.Left = _l.Path; s.Right = _r.Path;
            s.LeftSort = _l.SortKey; s.LeftDesc = _l.SortDesc; s.RightSort = _r.SortKey; s.RightDesc = _r.SortDesc;
            s.ActivePane = _active == _r ? 1 : 0; s.Split = _ratio; s.Maximized = max;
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
        if (k == Keys.Escape && (keyData & (Keys.Control | Keys.Alt | Keys.Shift)) == 0 && OnlineAuth.CancelSignIn()) return true;      // waiting for the sign-in page: give up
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
        // with one panel the commands that involve the other panel do nothing
        if (_maxPane && (k >= Keys.D0 && k <= Keys.D9 && alt && (ctrl || shift)
            || ctrl && !shift && !alt && Is(k, '.'))) return true;
        // hot paths: Ctrl+n / Shift+n go, Ctrl+Alt+n in the other panel, Ctrl+Alt+Shift+n defines; Ctrl+Shift+n = favourite n
        if (k >= Keys.D0 && k <= Keys.D9 && (ctrl || shift))
        {
            int n = k - Keys.D0;
            if (ctrl && shift && alt) { if (_active.Path.Length > 0) { _saved.SetHot(n, _active.Path); _active.ShowMessage($"Hot path {n} = {_active.Path}"); } return true; }
            if (ctrl && shift) { GoFavorite(n); return true; }
            if (shift && !ctrl && (alt || _active.QuickActive)) return false;
            if (ctrl && alt || shift && alt) { if (_saved.Hot(n) is { } po) Other.Navigate(po); return true; }
            if (_saved.Hot(n) is { } p) { _active.Navigate(p); return true; }
            return true;
        }
        // punctuation keys are matched by the character they type on the current keyboard layout (Czech: ; is not Oem1)
        if (ctrl && !shift && !alt)
        {
            if (Is(k, '.')) { if (Other.Path != _active.Path) _active.Navigate(Other.Path); return true; }
            if (Is(k, ';')) { _active.Navigate(_saved.Home); return true; }
            if (Is(k, '/')) { OpenTerminal(); return true; }
        }
        if (k == Keys.Divide && !shift && !alt && (ctrl || !_active.QuickActive)) { OpenTerminal(); return true; }

        if (Commands.Find(keyData) is not { } c) return false;
        Do(c);
        return true;
    }

    // Runs a command on the active panel (its keys and where it is available: Commands.cs).
    private void Do(Cmd c)
    {
        if (_maxPane && Commands.NeedsTwoPanels(c)) return;      // with one panel the commands that involve the other panel do nothing
        if (Commands.Refusal(c, _active.Where) is { } why) { _active.ShowMessage(why); return; }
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
            case Cmd.OpenInExplorer: if (_active.Path.Length > 0) OpenInExplorer(_active.Path); break;
            case Cmd.Refresh: _active.Reload(); break;
            case Cmd.OpenInOther: Other.Navigate(_active.Path); break;
            case Cmd.LocateRight: LocateInOther(true); break;
            case Cmd.LocateLeft: LocateInOther(false); break;
            case Cmd.SwapPanels: { var (a, b) = (_l.Path, _r.Path); _l.Navigate(b); _r.Navigate(a); break; }
            case Cmd.Compare: CompareDirs(); break;
            case Cmd.DirSizes: _active.CalcDirSizes(true); break;
            case Cmd.DirSizesMarked: _active.CalcDirSizes(false); break;
            case Cmd.Filter: Filter(); break;
            case Cmd.DriveInfo: DriveInfoDialog(); break;
            case Cmd.Hidden: bool hidden = !_s.ShowHidden; _s.Change(s => s.ShowHidden = hidden); _l.ShowHidden = _r.ShowHidden = hidden; _l.Reload(); _r.Reload(); break;
            case Cmd.TogglePanels: TogglePanes(); break;
            case Cmd.Maximize: WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; break;
            case Cmd.Minimize: WindowState = FormWindowState.Minimized; break;
            case Cmd.KeyBar: bool bar = _barWanted = !_barWanted; _s.Change(s => s.ShowKeyBar = bar); PerformLayout(); break;
            case Cmd.Theme:
                Theme.SetMode(Theme.Mode == "auto" ? "dark" : Theme.Mode == "dark" ? "light" : "auto");
                var mode = Theme.Mode; _s.Change(s => s.Theme = mode);
                _active.ShowMessage("Theme: " + mode); break;
            case Cmd.Update: _active.ShowMessage("Checking for updates..."); _ = (_updater ??= new Updater(_s.AutoUpdate)).CheckAsync(manual: true); break;
        }
    }

    // ---- file operations ----------------------------------------------------------------------------------------
    private void RefreshBoth(IReadOnlyCollection<string>? removed = null) { _l.Refresh2(removed); _r.Refresh2(removed); }

    // Ctrl+E: open File Explorer with the item under the cursor selected (search results too); on ".." the current folder itself.
    private void RevealInExplorer()
    {
        try
        {
            string? target = _active.Current is { IsUp: false, IsDrive: false } c ? _active.PathOf(c) : _active.Path;
            if (string.IsNullOrEmpty(target)) { Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true }); return; }
            if (_active.ZipInfo is { } zi) target = zi.Zip;      // inside an archive: select the archive itself
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{target}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { _active.ShowMessage(ex.Message); }
    }

    private void OpenTerminal() { if (_active.Where.Refusal != null) _active.ShowMessage(_active.Where.Refusal!); else Native.Terminal(_active.Path); }

    private static void OpenInExplorer(string folder) => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });

    // F3: the "Open with" dialog for the file under the cursor; a folder opens in File Explorer.
    private void OpenWithSelected()
    {
        if (_active.Current is { IsDir: false, IsUp: false } c) Native.OpenWith(Handle, _active.PathOf(c));
        else if (_active.Current is { IsDir: true, IsUp: false, IsDrive: false } d) OpenInExplorer(_active.PathOf(d));      // folders: open in File Explorer
    }

    private void EditFile(string? path = null)
    {
        if (path == null) { if (_active.Current is not { IsDir: false } c) return; path = _active.PathOf(c); }
        // the program Windows has registered for editing this file type (Paint for pictures, Word for documents, Notepad for text, ...); no such program = the normal Open, for programs and scripts (that would run them) the choice of a program
        try { Process.Start(new ProcessStartInfo(path) { Verb = "edit", UseShellExecute = true, WorkingDirectory = _active.Path }); }
        catch { try { if (Native.Runs(path)) Native.OpenWith(Handle, path); else Native.Open(path, _active.Path); } catch (Exception ex) { _active.ShowMessage(ex.Message); } }
    }

    private void NewFile()
    {
        if (_active.Path.Length == 0) return;
        var n = DarkDialog.Prompt(this, "New file", "File name:", "New file.txt", 8);
        if (string.IsNullOrWhiteSpace(n)) return;
        try
        {
            var full = Path.Combine(_active.Path, n.Trim());
            if (!File.Exists(full)) File.Create(full).Dispose();
            _active.Arrived(full);
            EditFile(full);
        }
        catch (Exception ex) { _active.ShowMessage(ex.Message); }
    }

    // ---- OneDrive (onedrive:\) ------------------------------------------------------------------------------------
    // Typed sharing link: the folder opens at once, named by OneDrive (a second link to the same folder reuses it); it is remembered in the settings.
    private async void OpenOnlineLink(PaneView pane, string link)
    {
        using var busy = pane.Busy("Opening the link…");
        try
        {
            var who = pane.InOnline ? OnlineDrive.AccountOf(pane.Path) : null;
            var m = await Task.Run(() => OnlineDrive.MountFromLink(link, who));
            var known = _s.OnlineMounts.FirstOrDefault(x => x.DriveId == m.DriveId && x.ItemId == m.ItemId);
            if (known == null) { m.Name = OnlineDrive.UniqueMountName(OnlineDrive.CleanName(m.Name)); OnlineDrive.AddMount(m); known = m; }
            pane.Navigate(OnlinePath.RootOf(known.Name));
        }
        catch (Exception ex) { pane.ShowMessage(ex.Message); }
    }

    // The item's page on the OneDrive website, in the default browser.
    private async void OpenInBrowser(string path)
    {
        using var busy = _active.Busy("Opening in the browser…");
        try { var url = await Task.Run(() => OnlineDrive.WebUrl(path)); OnlineAuth.OpenBrowser(url); }
        catch (Exception ex) { _active.ShowMessage(ex.Message); }
    }

    // The online part of the places menu: a row for every account (a service without one: the row signs in), then what can be done with the accounts.
    private void AddOnline(NativeMenu m, PaneView pane)
    {
        var all = OnlineService.All.Select(s => (Service: s, Accounts: s.Accounts())).ToList();
        bool At(string root) => OnlinePath.Is(pane.Path) && PaneLocation.Same(pane.Where.Root!, root);      // not for a folder from a sharing link: that is a place of its own
        foreach (var (service, accounts) in all)
        {
            if (accounts.Count == 0) m.Add(service.Name, () => pane.Navigate(service.Root), isChecked: At(service.Root), icon: MenuGlyph("\uE753"));
            foreach (var a in accounts) m.Add(a.Label, () => pane.Navigate(a.Root), isChecked: At(a.Root), icon: MenuGlyph("\uE753"));
        }
        if (all.All(x => x.Accounts.Count == 0)) return;
        var sub = m.AddSubmenu("Online accounts");
        foreach (var (service, _) in all) sub.Add($"Add {service.Name} account…", () => AddAccount(pane, service), !OnlineAuth.Waiting);
        sub.AddSeparator();
        foreach (var a in all.SelectMany(x => x.Accounts)) sub.Add($"Sign out of {a.Label}…", () => SignOut(a));
    }

    private async void AddAccount(PaneView pane, OnlineService service)
    {
        using var busy = pane.Busy("Waiting for the sign-in…");
        try
        {
            var (root, added) = await Task.Run(service.Add);
            var label = OnlineService.AccountOf(root)?.Label ?? service.Name;
            pane.Navigate(root);
            pane.ShowMessage(added ? $"Added {label}" : $"Twin is already signed in to {label}");
        }
        catch (Exception ex) { pane.ShowMessage(ex.Message); }
    }

    private void SignOut(OnlineAccount a)
    {
        if (!DarkDialog.Confirm(this, "Sign out", $"Sign out of this account?\n\n   {a.Label}\n\nPanels showing it go back to a local folder. Your files are not touched; you can sign in again later.", "Sign out", false)) return;
        var shown = new[] { _l, _r }.Where(p => OnlineService.AccountOf(p.Path)?.Root == a.Root).ToList();
        a.SignOut();
        foreach (var p in shown) p.Navigate(Places.Home);
        _active.ShowMessage($"Signed out of {a.Label}");
    }

    // F7: a name row opens at once (folder by default); Up / Down pick the type from the suggestions (ZIP from the marked items,
    // folder, the file types Explorer offers), typing an extension narrows them
    private void MakeDir()
    {
        var pane = _active;
        if (pane.Path.Length == 0) return;
        if (pane.InZip) { pane.BeginNewFolder(); return; }
        var marked = pane.InOnline ? new List<Entry>() : pane.Marked();      // (no ZIP of the marked items on OneDrive)
        var list = new List<NewChoice>();
        if (marked.Count > 0)
        {
            // marked items: the default is a ZIP of them (named after the item / the folder), the empty-ZIP file type is left out
            var paths = marked.Select(pane.PathOf).ToList();
            string stem = marked.Count == 1 ? marked[0].Stem : Path.GetFileName(pane.Path.TrimEnd('\\'));
            if (string.IsNullOrEmpty(stem)) stem = "Archive";
            list.Add(new NewChoice
            {
                Label = marked.Count == 1 ? "ZIP archive from the selected item" : $"ZIP archive from {marked.Count} items", Ext = "zip", Icon = ShellIcons.ForExt("zip").Icon,
                IsDefault = true, DefaultStem = stem, Pack = p => _files.PackAs(pane, p, paths),
            });
        }
        list.Add(new NewChoice { Label = "Folder", Icon = ShellIcons.FolderIcon(), IsFolder = true });
        foreach (var t in ShellNew.Items())
            if (!(marked.Count > 0 && t.Ext.Equals("zip", StringComparison.OrdinalIgnoreCase)))
                list.Add(new NewChoice { Label = string.Concat(t.Desc.Split(Path.GetInvalidFileNameChars())), Ext = t.Ext, Icon = t.Icon, Make = t.Create });
        pane.BeginNewItem(list);
    }

    // Right-click on a column header: choose which columns are shown (applies to both panels).
    private void ShowColumns(PaneView pane, Point screen)
    {
        using var m = new NativeMenu();
        void Item(string text, Func<bool> get, Action<bool> set) => m.Add(text, () =>
        {
            set(!get());
            var cols = string.Join(",", new[] { _l.ColExt ? "ext" : "", _l.ColSize ? "size" : "", _l.ColBytes ? "bytes" : "", _l.ColDate ? "date" : "", _l.ColTime ? "time" : "", _l.ColAttr ? "attr" : "", _l.ColStatus ? "" : "nostatus", _l.ColGit ? "" : "nogit" }.Where(x => x.Length > 0));
            _s.Change(s => s.Columns = cols);
            _r.ColExt = _l.ColExt; _r.ColSize = _l.ColSize; _r.ColBytes = _l.ColBytes; _r.ColDate = _l.ColDate; _r.ColTime = _l.ColTime; _r.ColAttr = _l.ColAttr; _r.ColStatus = _l.ColStatus; _r.ColGit = _l.ColGit;
            _l.ApplyColumns(); _r.ApplyColumns();
        }, true, get());
        m.Add("Name", () => { }, false, true);
        Item("Extension", () => _l.ColExt, v => _l.ColExt = v);
        Item("Size", () => _l.ColSize, v => _l.ColSize = v);
        Item("Size in bytes", () => _l.ColBytes, v => _l.ColBytes = v);
        Item("Date", () => _l.ColDate, v => _l.ColDate = v);
        Item("Time", () => _l.ColTime, v => _l.ColTime = v);
        Item("Attributes", () => _l.ColAttr, v => _l.ColAttr = v);
        Item("OneDrive status", () => _l.ColStatus, v => _l.ColStatus = v);
        if (Git.Available) Item("Git status", () => _l.ColGit, v => _l.ColGit = v);
        m.Show(Handle, screen);
    }

    private void ChangeDir()
    {
        _active.Focus();
        _active.BeginPathEdit();        // edit the address bar in place (accepts ~, shell:downloads, %ENV%, relative paths)
    }

    private void Filter()
    {
        var t = DarkDialog.Prompt(this, "Filter", "Show only files matching (empty = all, e.g. *.cs;*.md):", _active.FilterText);
        if (t != null) _active.SetFilter(t);
    }

    private void CompareDirs()
    {
        if (_l.Path.Length == 0 || _r.Path.Length == 0) return;
        var a = _l.Items.Where(e => !e.IsDir && !e.IsUp).DistinctBy(PaneList.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(PaneList.Key, StringComparer.OrdinalIgnoreCase);
        var b = _r.Items.Where(e => !e.IsDir && !e.IsUp).DistinctBy(PaneList.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(PaneList.Key, StringComparer.OrdinalIgnoreCase);
        bool Diff(Entry e, Dictionary<string, Entry> other) => !other.TryGetValue(PaneList.Key(e), out var o) || e.Time > o.Time.AddSeconds(2) || e.Size != o.Size;
        _l.MarkWhere(e => Diff(e, b)); _r.MarkWhere(e => Diff(e, a));
        _active.ShowMessage("Marked files that are missing, newer or different in the other panel");
    }

    private void LocateInOther(bool towardRight)
    {
        var o = _active == _l ? _r : _l;
        if (_active.Current is not { IsUp: false } c) return;
        var full = _active.PathOf(c);
        if (c.IsDir) o.Navigate(full); else o.Locate(full);
        // the arrow toward the other panel also activates it
        if (towardRight == (_active == _l)) o.Focus();
    }

    private void DriveInfoDialog()
    {
        var root = Path.GetPathRoot(_active.Path);
        if (string.IsNullOrEmpty(root)) return;
        try
        {
            var d = new DriveInfo(root);
            DarkDialog.Info(this, "Drive information", $"{d.Name}  {d.VolumeLabel}\n\nFile system:  {d.DriveFormat}\nType:  {d.DriveType}\nTotal:  {Native.FormatSize(d.TotalSize)}\nFree:  {Native.FormatSize(d.AvailableFreeSpace)}");
        }
        catch (Exception ex) { _active.ShowMessage(ex.Message); }
    }

    private void ShowHelp() { using var d = new HelpDialog(); d.ShowDialog(this); }

    // ---- places (system folders, hot paths, drives) --------------------------------------------------------------
    // A small Segoe Fluent glyph as a menu icon (only a few significant entries get one).
    private Bitmap MenuGlyph(string glyph)
    {
        int s = (int)Math.Round(16 * DeviceDpi / 96.0);
        var bm = new Bitmap(s, s, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bm);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var f = Ui.IconFont(s * 0.85f); using var b = new SolidBrush(Theme.P.Text);
        using var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(glyph, f, b, new RectangleF(0, 0, s, s), sf);
        return bm;
    }

    private void ShowPlaces(PaneView pane) => ShowPlaces(pane, pane.PointToScreen(new Point(0, Px(46))));      // by key: below the address bar

    private void ShowPlaces(PaneView pane, Point screen)
    {
        pane.Focus();
        using var m = new NativeMenu();
        var cur = pane.Path;
        if (cur.Length > 0)
        {
            m.Add(_saved.IsFavorite(cur) ? "Remove from favorites\tCtrl+D" : "Add to favorites\tCtrl+D", () => ToggleFavorite(pane), !IsPreset(cur), icon: MenuGlyph(_saved.IsFavorite(cur) ? "\uE735" : "\uE734"));
            m.Add(_saved.IsHome(cur) ? "Reset Home folder" : "Set as Home folder", () => ToggleHome(pane), icon: MenuGlyph("\uE80F"));
            m.AddSeparator();
        }
        for (int n = 1; n <= 9; n++)
        {
            var p = _saved.Hot(n);
            if (p == null) continue;
            var name = _saved.OwnHot(n) && !OnlinePath.Is(p) ? p : Places.NameOf(p);
            m.Add($"{name}\tCtrl+{n}", () => pane.Navigate(p), isChecked: string.Equals(p, cur, StringComparison.OrdinalIgnoreCase));
        }
        var favs = _saved.Favorites();
        if (favs.Count > 0)
        {
            m.AddSeparator();
            foreach (var f in favs) m.Add($"\u2605 {f.Name}" + (f.Number <= 9 ? $"\t{FavKey(f.Number)}" : ""), () => pane.Navigate(f.Path), f.There, PaneLocation.Same(f.Path, cur));
        }
        m.AddSeparator();
        AddOnline(m, pane);
        var extra = Places.Extra();
        if (extra.Count > 0)
        {
            m.AddSeparator();
            foreach (var x in extra) { var pp = x.Path; m.Add(x.Name, () => pane.Navigate(pp), isChecked: string.Equals(pp, cur, StringComparison.OrdinalIgnoreCase)); }
        }
        m.AddSeparator();
        var drives = DriveInfo.GetDrives();
        var about = Promptly.Ask(drives, d => d.IsReady ? $"   {d.VolumeLabel}  ({Native.FormatSize(d.AvailableFreeSpace)} free)" : "", late: "", failed: "");
        foreach (var (d, more) in drives.Zip(about))
        {
            string label = d.Name.TrimEnd('\\') + more;
            var root = d.Name;
            m.Add(label, () => pane.Navigate(root), isChecked: cur.StartsWith(root, StringComparison.OrdinalIgnoreCase), icon: MenuGlyph("\uEDA2"));
        }
        m.Show(Handle, screen);
    }

    // Right-click on the Back / Forward button: the list of folders that button can jump to.
    private void ShowNavHistory(PaneView pane, Point screen, bool back)
    {
        var list = pane.HistoryList(back).Take(20).ToList();
        if (list.Count == 0) return;
        pane.Focus();
        using var m = new NativeMenu();
        foreach (var (label, idx) in list)
        {
            int n = idx;
            m.Add(label, () => pane.GoHistory(back, n));
        }
        m.Show(Handle, screen);
    }

    private void ShowHistory()
    {
        var list = _active.History().Take(25).ToList();
        if (list.Count == 0) return;
        using var m = new NativeMenu();
        foreach (var p in list) { var pp = p; m.Add(pp, () => _active.Navigate(pp)); }
        m.Show(Handle, _active.PointToScreen(new Point(Px(40), Px(48))));
    }

    // ---- context menus: the simple one is instant, the full Explorer menu (every shell extension) is slow ----------------
    private void ShowContext(PaneView pane, Point screen, ContextKind kind)
    {
        if (kind == ContextKind.Quick || pane.InOnline) ShowQuick(pane, screen); else ShowShell(pane, screen, kind);
    }

    private void ShowQuick(PaneView pane, Point screen)
    {
        var cur = pane.Current;
        bool onItem = pane.ContextOnItem && cur != null && !cur.IsUp;
        bool onUp = pane.ContextOnItem && cur != null && cur.IsUp;      // "..": the folder that is shown, as an item
        List<Entry> targets = new();
        if (onItem) { targets = pane.Targets(); if (!targets.Contains(cur!)) targets = new List<Entry> { cur! }; }
        bool single = targets.Count == 1;
        bool clip = Clip.HasItems;
        using var m = new NativeMenu();
        // a folder that was still opening may have arrived meanwhile: the items of the menu are not those on the screen then
        var (path, results) = (pane.Path, pane.InResults);
        m.StillValid = () => { if (pane.Path == path && pane.InResults == results) return true; pane.ShowMessage("The panel shows something else now"); return false; };
        if (onItem && cur!.IsDrive)      // a drive is not a file: nothing here may delete, move or pack it
        {
            var drive = pane.PathOf(cur);
            m.Add("Open\tEnter", () => pane.Open(cur));
            m.Add("Open in File Explorer", () => OpenInExplorer(drive));
            m.Add("Open in Terminal", () => Native.Terminal(drive));
            m.AddSeparator();
            m.Add("Properties\tAlt+Enter", () => Native.Properties(Handle, drive));
            m.AddSeparator();
            m.Add("Show more options\tShift+F10", () => ShowShell(pane, screen, ContextKind.Full));
            m.Show(Handle, screen);
            return;
        }
        if (pane.InOnline)
        {
            if (targets.Count > 0)
            {
                m.Add("Open\tEnter", () => pane.Open(targets[0]), single);
                m.Add("Open in browser", () => OpenInBrowser(targets[0].IsUp ? pane.Path : pane.PathOf(targets[0])), single);
                m.Add(Commands.Menu("Cut", Cmd.Cut), () => _files.Copy(true, targets));
                m.Add(Commands.Menu("Copy", Cmd.ClipCopy), () => _files.Copy(false, targets));
                m.Add(Commands.Menu("Rename", Cmd.Rename), () => pane.BeginRename(targets.Count > 1));
                m.Add(Commands.Menu("Delete", Cmd.Delete), () => _files.DeleteItems(false, targets));
                if (!_maxPane)
                {
                    m.AddSeparator();
                    m.Add(Commands.Menu("Copy to the other panel", Cmd.Copy), () => _files.CopyMove(false, targets));
                    m.Add(Commands.Menu("Move to the other panel", Cmd.Move), () => _files.CopyMove(true, targets));
                }
                m.AddSeparator();
            }
            m.Add(Commands.Menu("Paste", Cmd.Paste), _files.Paste, clip && pane.Path.Length > 0);
            m.Add("Open this folder in browser", () => OpenInBrowser(pane.Path));
            m.Add(Commands.Menu("New folder", Cmd.New), MakeDir);
            m.Add(Commands.Menu("Refresh", Cmd.Refresh), pane.Reload);
            if (OnlineService.AccountOf(pane.Path) is { } account) { m.AddSeparator(); m.Add($"Sign out of {account.Label}…", () => SignOut(account)); }
            m.Show(Handle, screen);
            return;
        }
        if (pane.InZip)
        {
            if (targets.Count > 0)
            {
                m.Add("Open\tEnter", () => pane.Open(targets[0]), single);
                m.Add(Commands.Menu("Copy", Cmd.ClipCopy), () => _files.Copy(false, targets));
                if (!_maxPane) m.Add(Commands.Menu("Extract to the other panel", Cmd.Copy), () => _files.CopyMove(false, targets));
                m.Add(Commands.Menu("Delete from archive", Cmd.Delete), () => _files.DeleteItems(false, targets));
                m.AddSeparator();
            }
            m.Add(Commands.Menu("Paste", Cmd.Paste), _files.Paste, clip);
            m.Add(Commands.Menu("Extract all to a folder", Cmd.Extract), () => _files.Extract(false));
            m.Add(Commands.Menu("Refresh", Cmd.Refresh), pane.Reload);
            m.Show(Handle, screen);
            return;
        }
        if (targets.Count > 0)
        {
            var first = targets[0]; var full = pane.PathOf(first);
            if (single && first.IsDir) m.Add(Commands.Menu("Open in File Explorer", Cmd.OpenWith), () => OpenInExplorer(full));
            else m.Add("Open\tEnter", () => pane.Open(first), single);
            if (single && !first.IsDir) { m.Add(Commands.Menu("Open with…", Cmd.OpenWith), () => Native.OpenWith(Handle, full)); }
            if (single && first.IsDir) m.Add("Open in Terminal", () => Native.Terminal(full));
            if (single && !first.IsDir) m.Add(Commands.Menu("Show in File Explorer", Cmd.Reveal), RevealInExplorer);
            m.AddSeparator();
            m.Add(Commands.Menu("Cut", Cmd.Cut), () => _files.Copy(true, targets));
            m.Add(Commands.Menu("Copy", Cmd.ClipCopy), () => _files.Copy(false, targets));
            m.Add(Commands.Menu("Paste", Cmd.Paste), _files.Paste, clip && pane.Path.Length > 0);
            m.Add("Copy as path\tAlt+Ins", () => { Clipboard.SetText(string.Join("\r\n", targets.Select(pane.PathOf))); pane.ShowMessage("Path copied"); });
            m.Add(Commands.Menu("Share", Cmd.Share), () => { if (!Native.ShareItems(Handle, targets.Select(pane.PathOf).ToList())) pane.ShowMessage("Share is not available: " + Native.LastShareError); });
            m.AddSeparator();
            if (!targets.All(FileCommands.IsZip)) m.Add(Commands.Menu("Compress to ZIP", Cmd.Compress), () => _files.Compress(targets));
            else
            {
                m.Add("Extract here", () => _files.Extract(true, targets));
                m.Add(Commands.Menu("Extract to folder", Cmd.Extract), () => _files.Extract(false, targets));
            }
            if (pane.GitInfo is { } repo && GitApplies(repo, targets)) { m.AddSeparator(); AddGit(m, pane, repo, targets, false); }
            if (pane.InCloud)
            {
                m.AddSeparator();
                var paths = targets.Select(pane.PathOf).ToList();
                m.Add("Always keep on this device", () => { Native.CloudPin(paths, true); pane.ShowMessage("Downloading…"); });
                m.Add("Free up space", () => { Native.CloudPin(paths, false); pane.ShowMessage("Freeing up space…"); });
            }
            m.AddSeparator();
            m.Add(Commands.Menu("Rename", Cmd.Rename), () => pane.BeginRename(targets.Count > 1));      // several marked items: one mask for all
            m.Add(Commands.Menu("Delete", Cmd.Delete), () => _files.DeleteItems(false, targets));
            m.AddSeparator();
            m.Add("Properties\tAlt+Enter", () => Native.Properties(Handle, full), single);
        }
        else
        {
            m.Add(Commands.Menu("New", Cmd.New), MakeDir, pane.Path.Length > 0);
            m.Add(Commands.Menu("Paste", Cmd.Paste), _files.Paste, clip && pane.Path.Length > 0);
            m.Add(Commands.Menu("Refresh", Cmd.Refresh), pane.Reload);
            m.Add("Open in Terminal", () => Native.Terminal(pane.Path), pane.Path.Length > 0);
            if (pane.GitInfo is { } repo2 && GitApplies(repo2, targets)) { m.AddSeparator(); AddGit(m, pane, repo2, targets, onUp); }
            m.AddSeparator();
            m.Add("Properties", () => Native.Properties(Handle, pane.Path), pane.Path.Length > 0);
        }
        m.AddSeparator();
        m.Add("Show more options\tShift+F10", () => ShowShell(pane, screen, ContextKind.Full));
        m.Show(Handle, screen);
    }

    // ---- git: what the context menu offers in a repository -------------------------------------------------------
    // A folder in the list that is a repository of its own (when that is the one item the menu is for) gets the commands for that repository.
    private static GitState? RepoItem(GitState repo, IReadOnlyList<Entry> targets) => targets.Count == 1 && targets[0].IsDir ? repo.NestedOf(targets[0].Name) : null;
    private static bool GitApplies(GitState repo, IReadOnlyList<Entry> targets) => repo.InRepo || RepoItem(repo, targets) != null;

    private void AddGit(NativeMenu m, PaneView pane, GitState repo, IReadOnlyList<Entry> targets, bool onUp)
    {
        if (onUp && repo.AtRoot)      // ".." in the top folder of a repository is that repository: what its folder has in the list above
        {
            m.Add($"Git pull ({repo.Branch})", () => GitPull(pane, pane.Path));
            AddPush(m, repo, repo.Changes > 0, "", () => GitCommitPush(pane, pane.Path, repo, new List<string> { "." }, "this repository"));
            return;
        }
        if (RepoItem(repo, targets) is { } inner)
        {
            var dir = pane.PathOf(targets[0]);
            m.Add($"Git pull ({inner.Branch})", () => GitPull(pane, dir));      // it always pulls the whole branch, so it is offered on the repository folder itself only
            AddPush(m, inner, inner.Changes > 0, "", () => GitCommitPush(pane, dir, null, new List<string> { "." }, targets[0].Name));
            return;
        }
        // what is committed: the marked items (new ones too), or everything in this folder (also what was deleted there)
        var send = targets.Where(t => pane.GitMarkOf(t) is GitMark.Changed or GitMark.New or GitMark.Conflict).ToList();
        bool here = targets.Count == 0;
        string what = here ? " this folder" : send.Count == 1 ? " “" + send[0].Name + "”" : " selected";
        // inside a repository only what is marked (or this folder) is committed; pushing everything is offered on the repository folder itself, like pull
        m.Add($"Git commit & push{what}…", () => GitCommitPush(pane, pane.Path, repo, here ? new List<string> { "." } : send.Select(pane.PathOf).ToList(), here ? "this folder" : send.Count == 1 ? send[0].Name : $"{send.Count} selected items"), here ? repo.AnyMarked : send.Count > 0);
        var changed = targets.Where(t => pane.GitMarkOf(t) == GitMark.Changed).ToList();      // (new files are not git's to restore)
        if (targets.Count > 0) m.Add("Git restore…", () => GitRestore(pane, changed, false), changed.Count > 0);
        else m.Add("Git restore changes here…", () => GitRestore(pane, new(), true), repo.AnyChanged);
    }

    // On a repository folder in a list: everything. "commit" is in the name only when something is waiting to be committed.
    private static void AddPush(NativeMenu m, GitState repo, bool uncommitted, string scope, Action run) =>
        m.Add(uncommitted ? $"Git commit & push{scope}…" : repo.Ahead > 0 ? $"Git push ({repo.Ahead} to send)…" : "Git push…", run, uncommitted || repo.Ahead > 0 || repo.Upstream.Length == 0);

    private async void GitRestore(PaneView pane, List<Entry> items, bool all)
    {
        var dir = pane.Path; var paths = all ? new List<string> { "." } : items.Select(pane.PathOf).ToList();
        var what = all ? "all changes in this folder" : items.Count == 1 ? items[0].Name : $"{items.Count} items";
        if (!DarkDialog.Confirm(this, "Git restore", $"Restore {what} to the last commit?\n\nChanges are discarded for good, also those already staged for a commit; a file that was only added to git is deleted. New files that git does not track yet are not touched.", "Restore", true)) return;
        using var work = _work.Start("restoring"); using var busy = pane.Busy("Git restore…");
        var (ok, text) = await Task.Run(() => Git.Restore(dir, paths));
        pane.Reload();
        if (ok) pane.ShowMessage("Git: restored " + what);
        else DarkDialog.Info(this, "Git restore", "Nothing was restored.\n\n" + text, 560);
    }

    private async void GitPull(PaneView pane, string dir)
    {
        using var work = _work.Start("pulling"); using var busy = pane.Busy("Git pull…");
        var (ok, text) = await Task.Run(() => Git.Pull(dir));
        pane.Reload();
        if (ok) pane.ShowMessage(text.Contains("Already up to date") ? "Git: already up to date" : "Git: pulled");
        else DarkDialog.Info(this, "Git pull", "The pull did not work.\n\n" + text, 560);
    }

    private async void GitCommitPush(PaneView pane, string dir, GitState? known, List<string> paths, string scope)
    {
        var repo = known ?? await Task.Run(() => Git.Read(dir));
        if (repo is not { InRepo: true }) return;
        int n = paths.Count == 0 ? 0 : await Task.Run(() => Git.CountChanges(dir, paths));
        string? message = null;
        if (n > 0)
        {
            message = DarkDialog.Prompt(this, "Git commit & push", $"Commit {n} {(n == 1 ? "change" : "changes")} in {scope} ({repo.Branch}) and push; nothing else goes into the commit" + (repo.Ahead > 0 ? $", but the {repo.Ahead} earlier unpushed {(repo.Ahead == 1 ? "commit goes" : "commits go")} up with it" : "") + ". Commit message:", "", 0)?.Trim();
            if (string.IsNullOrEmpty(message)) return;
        }
        else if (repo.Ahead > 0 || repo.Upstream.Length == 0)
        {
            if (!DarkDialog.Confirm(this, "Git push", $"Nothing to commit in {scope}. Push " + (repo.Upstream.Length == 0 ? $"the branch {repo.Branch} to origin" : $"the {repo.Ahead} unpushed {(repo.Ahead == 1 ? "commit" : "commits")} of {repo.Branch}") + "?", "Push")) return;
        }
        else { pane.ShowMessage("Git: nothing to commit in " + scope); return; }
        using var work = _work.Start("pushing"); using var busy = pane.Busy("Git commit & push…");
        var (ok, text) = await Task.Run(() => Git.CommitAndPush(dir, message, repo.Upstream.Length > 0, message == null ? null : paths));
        pane.Reload();
        if (ok) pane.ShowMessage(message != null ? "Git: committed and pushed" : "Git: pushed");
        else DarkDialog.Info(this, "Git commit & push", text, 560);
    }

    private void ShowShell(PaneView pane, Point screen, ContextKind kind)
    {
        if (pane.Where.Refusal is { } why) { pane.ShowMessage(why); return; }      // the shell knows neither archives nor OneDrive
        var cur = pane.Current;
        List<string> paths;
        if (kind == ContextKind.Directory || cur == null || cur.IsUp || !pane.ContextOnItem)
        {
            if (pane.Path.Length == 0) return;
            paths = new List<string> { pane.Path };
        }
        else
        {
            var t = pane.Targets();
            if (!t.Contains(cur)) t = new List<Entry> { cur };
            paths = t.Select(pane.PathOf).ToList();
        }
        if (paths.Select(p => Path.GetDirectoryName(p.TrimEnd('\\'))).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1) { pane.ShowMessage("The Explorer menu works only for items of one folder"); return; }
        Cursor = Cursors.AppStarting;
        try { using var free = FolderWatch.LetGo(paths); if (ShellMenu.Show(Handle, paths, screen, (ModifierKeys & Keys.Shift) != 0)) RefreshBoth(); }
        finally { Cursor = Cursors.Default; }
    }
}
