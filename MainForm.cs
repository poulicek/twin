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
    private readonly PaneView _l = new(), _r = new();
    private readonly KeyBar _bar = new();
    private bool _barWanted;                                   // Ctrl+B setting; the bar is still hidden when it would not fit
    private readonly SplitBar _split = new();
    private PaneView _active;
    private double _ratio;
    private bool _maxPane;
    private string? _testFind;
    private Point? _testClick;
    private string[]? _testDrop; private string[] _testDropFiles = Array.Empty<string>();
    private int _testBusy;
    private bool _testHint, _testDlg, _testFavKey;
    private string? _testNewDir;
    private string? _testType, _testSearch, _testAddr;
    private bool _argContent, _argNoSub, _argExact;
    private FindForm? _find;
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
    private static readonly Keys[] CrossKeys = { Keys.Alt | Keys.O, Keys.Control | Keys.U, Keys.Control | Keys.F10, Keys.Control | Keys.Shift | Keys.Left, Keys.Control | Keys.Shift | Keys.Right };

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
            _maxPane = !_maxPane; _s.SinglePane = _maxPane;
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
        MainWindow = true;
        OnlineDrive.Config = _s;
        OnlineAuth.Notify = m => { if (IsHandleCreated) BeginInvoke(() => _active?.ShowMessage(m)); };
        OnlineAuth.AskClientId = () => IsHandleCreated ? (string?)Invoke(() => DarkDialog.Prompt(this, "OneDrive Online",
            "Paste the Application (client) ID of your own app registration (see README, \"OneDrive Online\"):", "")) : null;
        // Diagnostics: --shot <png> [--light|--dark] [--size W,H] [--find mask] [--click x,y] renders the window to a PNG after the
        // panes loaded, then exits (screen capture is useless while the session is locked).
        string? shot = null; Size? shotSize = null;
        var rest = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--shot" && i + 1 < args.Length) shot = args[++i];
            else if (args[i] == "--find" && i + 1 < args.Length) _testFind = args[++i];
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
        _hintTimer.Tick += (_, _) => HintTick();
        _hint.Chosen += row =>
        {
            _hintBlocked = true; _hint.Visible = false; _active.Focus();
            if (row.Do is { } act) BeginInvoke(act);
        };
        _hintTimer.Start();
        foreach (var p in new[] { _l, _r })
        {
            p.Activated += pane => { _active = pane; UpdateTitle(); };
            p.Navigated += pane => { if (pane == _active) UpdateTitle(); if (!_ready && ++_firstLoads >= 2) ShowWhenReady(); };
            p.PlacesRequested += (pane, pt) => ShowPlaces(pane, pt);
            p.OnlineDropped += (pane, dir, items, move, local) => PasteOnline(items, move, local, pane, dir);
            p.ContextRequested += ShowContext;
            p.OnlineLinkEntered += OpenOnlineLink;
            p.HistoryRequested += ShowNavHistory;
            p.ShowHidden = _s.ShowHidden;
            var cols = _s.Columns.Split(',');
            p.ColExt = cols.Contains("ext"); p.ColSize = cols.Contains("size"); p.ColBytes = cols.Contains("bytes"); p.ColDate = cols.Contains("date"); p.ColTime = cols.Contains("time"); p.ColAttr = cols.Contains("attr"); p.ColStatus = !cols.Contains("nostatus");
            p.ColumnsRequested += ShowColumns;
            p.FavoriteToggled += ToggleFavorite; p.IsFavorite = IsFav; p.IsHomePath = IsHome; p.Intercept = HintKey;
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
        _bar.Clicked += k => Run(k);

        string home = Places.Home;
        if (!_s.OnlinePathsV2)
        {
            _s.Favorites = _s.Favorites.Select(OnlineDrive.MigrateOld).ToList();
            _s.FavoriteNames = _s.FavoriteNames.ToDictionary(kv => OnlineDrive.MigrateOld(kv.Key), kv => kv.Value);
            _s.Left = OnlineDrive.MigrateOld(_s.Left); _s.Right = OnlineDrive.MigrateOld(_s.Right);
            _s.OnlinePathsV2 = true;
        }
        string Online(string p) => OnlineDrive.Is(p) ? "" : p;
        // A saved online folder opens at once as an empty list with the loading indicator (only while signed in: no sign-in window at start-up).
        void Open(PaneView p, string arg, string saved)
        {
            if (string.IsNullOrEmpty(arg) && OnlineDrive.Is(saved) && OnlineAuth.SignedIn && OnlineDrive.KnownMount(saved)) p.StartOnline(saved, Native.Known(Native.Documents) ?? home);
            else p.Navigate(Start(arg, saved));
        }
        string Start(string arg, string saved) => !string.IsNullOrEmpty(arg) && Places.Resolve(arg, Environment.CurrentDirectory) is { } r ? r.Dir
            : (!string.IsNullOrEmpty(Online(saved)) ? saved : (Native.Known(Native.Documents) ?? home));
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
            if (_testFavKey) { _s.Favorites.Clear(); _s.Favorites.Add(@"C:\Windows\System32"); Run(Keys.Control | Keys.Shift | Keys.D1); t.Interval = 1200; _testFavKey = false; t.Start(); return; }
            if (_testBusy == 1) { _l.DebugBusy(); t.Interval = 3000; _testBusy = 2; t.Start(); return; }
            if (_testBusy == 2) { File.WriteAllText(shot + ".busy.txt", _l.BusyStats()); Snap(shot + ".busy.png"); _l.Navigate(@"C:\Windows\Fonts"); t.Interval = 800; _testBusy = 0; t.Start(); return; }      // leaving the loading folder must end the indicator
            if (_testDlg) DarkDialog.Snapshot(this, shot + ".dlg.png");
            if (_testDlg) { using var hd = new HelpDialog(); hd.Show(this); Application.DoEvents(); using var hbm = new Bitmap(hd.Width, hd.Height); hd.DrawToBitmap(hbm, new Rectangle(0, 0, hd.Width, hd.Height)); hbm.Save(shot + ".help.png"); hd.Close(); }
            if (_testHint) { ShowHint(); Application.DoEvents(); using var hb = new Bitmap(_hint.Width, _hint.Height); _hint.DrawToBitmap(hb, new Rectangle(0, 0, hb.Width, hb.Height)); hb.Save(shot + ".hint.png"); }
            Snap(shot);
            if (_testFind != null)
            {
                ShowFind();
                _find!.RunForTest(_testFind, shot + ".find.png");
                var t2 = new System.Windows.Forms.Timer { Interval = 4000 };
                t2.Tick += (_, _) => { t2.Stop(); Snap(shot + ".after.png"); Close(); };
                t2.Start();
            }
            else Close();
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
        if (Environment.GetCommandLineArgs().Contains("--shot")) return;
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
        var p = path.TrimEnd('\\');
        return Places.Quick().Concat(Places.Extra()).Any(x => string.Equals(x.Path.TrimEnd('\\'), p, StringComparison.OrdinalIgnoreCase));
    }

    private List<string> Favs() => _s.Favorites.Where(f => (OnlineDrive.Is(f) ? OnlineDrive.KnownMount(f) : Directory.Exists(f)) && !IsPreset(f)).ToList();

    private bool IsHome(string path) => string.Equals(path.TrimEnd('\\'), Places.HomeFolder(_s).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private bool IsFav(string path) => _s.Favorites.Contains(path, StringComparer.OrdinalIgnoreCase);

    // F4: share the selected items (or the one under the cursor) through the shell's Share command.
    private void ShareSelected()
    {
        if (ZipBlock()) return;
        var items = _active.Targets();
        if (items.Count == 0) return;
        if (!Native.ShareItems(Handle, items.Select(_active.PathOf).ToList())) _active.ShowMessage("Share is not available: " + Native.LastShareError);
    }

    // Home button in the address bar: marks this folder as the one home (Ctrl+;); on the home folder itself it goes back to the user folder.
    private void ToggleHome(PaneView pane)
    {
        var p = pane.Path; if (p.Length == 0) return;
        if (string.Equals(p.TrimEnd('\\'), Places.HomeFolder(_s).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            if (_s.HomePath == null) { pane.ShowMessage("This is your home folder (Ctrl+;)"); return; }
            _s.HomePath = null; pane.ShowMessage("Home reset to the user folder");
        }
        else { _s.HomePath = p; pane.ShowMessage("Home folder set (Ctrl+;)"); }
        _l.Invalidate(); _r.Invalidate();
    }

    private void ToggleFavorite(PaneView pane)
    {
        var p = pane.Path; if (p.Length == 0) return;
        if (IsPreset(p)) { pane.ShowMessage("This is a preset folder; it already has its own shortcut"); return; }
        var i = _s.Favorites.FindIndex(f => string.Equals(f, p, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) { _s.Favorites.RemoveAt(i); _s.FavoriteNames.Remove(p); pane.ShowMessage("Removed from favorites"); }
        else
        {
            if (OnlineDrive.Is(p))
            {
                // an online folder has no name worth showing in menus: ask for a friendly one
                var nm = DarkDialog.Prompt(this, "Favorite", "Name for this favorite:", OnlineDrive.DisplayName(p));
                if (nm == null) return;
                if (nm.Trim().Length > 0) _s.FavoriteNames[p] = nm.Trim();
            }
            _s.Favorites.Add(p); pane.ShowMessage(_s.Favorites.Count <= 9 ? $"Favorite added: {FavKey(_s.Favorites.Count)}" : "Favorite added (places menu)"); }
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
            var favs = Favs(); int fi = k - Keys.D1;
            _hintBlocked = true; _hint.Visible = false;
            if (fi < favs.Count) _active.Navigate(favs[fi]); else _active.ShowMessage("No favorite on this key");
            return true;
        }
        if (!_hint.Visible || mods != Keys.Control) return false;
        if (k is Keys.Up or Keys.Down or Keys.Left or Keys.Right) { _hint.Pick(k); return true; }
        return k == Keys.Enter && _hint.RunSelected();
    }
    // ---- Ctrl held: show where the next key leads ----------------------------------------------------------------
    private void HintTick()
    {
        if (_testHint) return;
        bool ctrl = (GetAsyncKeyState(0x11) & 0x8000) != 0;
        bool overHint = _hint.Visible && _hint.Bounds.Contains(MousePosition);
        bool others = (GetAsyncKeyState(0x10) & 0x8000) != 0 || (GetAsyncKeyState(0x12) & 0x8000) != 0 || (MouseButtons != MouseButtons.None && !overHint);
        if (!ctrl) _hintBlocked = false;
        if (ctrl && !others && !_hintBlocked && ActiveForm == this && !_active.Editing)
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
            var p = Places.Hot(_s, n);
            if (p == null) { left.Add(new(n.ToString(), "not set", null, true)); continue; }
            left.Add(new(n.ToString(), Places.NameOf(p), () => _active.Navigate(p)));
        }
        // favourites have their own keys (Ctrl+Shift+1..9, shown here as Shift+1..9), the digits stay with the preset folders
        var favs = Favs();
        var favRows = new List<HintOverlay.Row>();
        for (int i = 0; i < favs.Count && i < 9; i++) { var f = favs[i]; favRows.Add(new("\u21E7" + (i + 1), Places.NameOf(f), () => _active.Navigate(f))); }
        var go = new List<HintOverlay.Row>
        {
            new(".", "Other panel’s folder", () => { if (!_maxPane && Other.Path != _active.Path) _active.Navigate(Other.Path); }),
            new(";", "Home", () => _active.Navigate(Places.HomeFolder(_s))),
            new("\\", "Root of the drive", _active.GoRoot),
            new("G", "Path or search…", ChangeDir),
            new("F", "Search here", _active.BeginSearch),
            new("", "This folder"),                                // an empty key = group heading
            new("D", "Favorite on/off", () => ToggleFavorite(_active)),
            new("R", "Refresh", _active.Refresh2),
        };
        var files = new List<HintOverlay.Row>
        {
            new("Alt+F5", "Compress to ZIP", () => CompressItems()),
            new("Alt+F9", "Extract ZIP", () => ExtractItems(false)),
            new("", "Selection"),
            new("A", "Select all", () => _active.SelectAllItems(true)),
            new("W", "Restore selection", _active.RestoreSelection),
            new("", "Window"),
            new("U", "Swap panels", () => Run(Keys.Control | Keys.U)),
            new("H", "Hidden files", () => Run(Keys.Control | Keys.H)),
            new("B", "Key bar on/off", () => Run(Keys.Control | Keys.B)),
            new("P", "One / two panels", TogglePanes),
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
            _active.Visible = true; Other.Visible = false; _split.Visible = false;
            _active.SetBounds(m, top, w - 2 * m, ph);
            return;
        }
        _l.Visible = _r.Visible = _split.Visible = true;
        int lw = (int)((w - 2 * m - gap) * _ratio);
        _l.SetBounds(m, top, lw, ph);
        _split.SetBounds(m + lw, top, gap, ph);
        _r.SetBounds(m + lw + gap, top, w - 2 * m - lw - gap, ph);
    }

    private void UpdateTitle()
    {
        var p = _active.Path;
        var name = p.Length == 0 ? "This PC" : OnlineDrive.Is(p) ? (OnlineDrive.Leaf(p) is { Length: > 0 } on ? on : "OneDrive Online") : (Path.GetFileName(p.TrimEnd('\\')) is { Length: > 0 } n ? n : p);
        Text = name + " - Twin";
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        _s.Left = _l.Path; _s.Right = _r.Path;
        _s.LeftSort = _l.SortKey; _s.LeftDesc = _l.SortDesc; _s.RightSort = _r.SortKey; _s.RightDesc = _r.SortDesc;
        _s.ActivePane = _active == _r ? 1 : 0; _s.Split = _ratio; _s.Theme = Theme.Mode;
        _s.Maximized = WindowState == FormWindowState.Maximized;
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        _s.X = b.X; _s.Y = b.Y; _s.W = b.Width; _s.H = b.Height;
        _s.Save();
    }

    protected override void WndProc(ref Message m)
    {
        if (ShellMenu.Active && m.Msg is 0x117 or 0x2B or 0x2C or 0x120 && ShellMenu.Handle(ref m)) return;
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

    private static bool Is(Keys k, char c) => KeyChar(k) == c ||
        (c == ';' && (k == Keys.Oem1 || k == Keys.Oem3)) ||          // ';' sits on a different key on Czech / US layouts
        (c == '.' && k == Keys.OemPeriod);

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_active.Editing) return base.ProcessCmdKey(ref msg, keyData);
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

        // with one panel the commands that involve the other panel do nothing
        if (_maxPane && (k >= Keys.D0 && k <= Keys.D9 && alt && (ctrl || shift)
            || Array.IndexOf(CrossKeys, keyData) >= 0
            || ctrl && !shift && !alt && Is(k, '.'))) return true;
        // hot paths: Ctrl+n / Shift+n go, Ctrl+Alt+n in the other panel, Ctrl+Alt+Shift+n defines; Ctrl+Shift+n = favourite n
        if (k >= Keys.D0 && k <= Keys.D9 && (ctrl || shift))
        {
            int n = k - Keys.D0;
            if (ctrl && shift && alt) { if (_active.Path.Length > 0) { _s.HotPaths[n.ToString()] = _active.Path; _active.ShowMessage($"Hot path {n} = {_active.Path}"); } return true; }
            if (ctrl && shift) { var fv = Favs(); if (n >= 1 && n <= fv.Count) _active.Navigate(fv[n - 1]); else _active.ShowMessage("No favorite on this key"); return true; }
            if (shift && !ctrl && (alt || _active.QuickActive)) return false;
            if (ctrl && alt || shift && alt) { if (Places.Hot(_s, n) is { } po) Other.Navigate(po); return true; }
            if (Places.Hot(_s, n) is { } p) { _active.Navigate(p); return true; }
            return true;
        }
        // punctuation keys are matched by the character they type on the current keyboard layout (Czech: ; is not Oem1)
        if (ctrl && !shift && !alt)
        {
            if (Is(k, '.')) { if (Other.Path != _active.Path) _active.Navigate(Other.Path); return true; }
            if (Is(k, ';')) { _active.Navigate(Places.HomeFolder(_s)); return true; }
            if (Is(k, '/')) { Native.Terminal(_active.Path); return true; }
        }
        if (_active.InOnline && k == Keys.Divide) { _active.ShowMessage("Not available in OneDrive Online"); return true; }
        if (ctrl && !shift && !alt && k == Keys.Divide) { Native.Terminal(_active.Path); return true; }
        if (!ctrl && !shift && !alt && k == Keys.Divide && !_active.QuickActive) { Native.Terminal(_active.Path); return true; }

        if (_active.InOnline && Array.IndexOf(OnlineBlocked, keyData) >= 0) { _active.ShowMessage("Not available in OneDrive Online"); return true; }
        switch (keyData)
        {
            case Keys.Tab: case Keys.Shift | Keys.Tab: if (!_maxPane) Other.Focus(); return true;
            case Keys.F1: ShowHelp(); return true;
            case Keys.F3: OpenWithSelected(); return true;
            case Keys.F4: ShareSelected(); return true;
            case Keys.Control | Keys.E: RevealInExplorer(); return true;
            case Keys.Control | Keys.Shift | Keys.E: EditFile(); return true;
            case Keys.F5: CopyMove(false); return true;
            case Keys.F6: CopyMove(true); return true;
            case Keys.F7: MakeDir(); return true;
            case Keys.F8: case Keys.Delete: DeleteItems(false); return true;
            case Keys.Shift | Keys.Delete: case Keys.Shift | Keys.F8: DeleteItems(true); return true;
            case Keys.Alt | Keys.F1: ShowPlaces(_maxPane ? _active : _l, (_maxPane ? _active : _l).PointToScreen(new Point(0, Px(46)))); return true;
            case Keys.Alt | Keys.F2: ShowPlaces(_maxPane ? _active : _r, (_maxPane ? _active : _r).PointToScreen(new Point(0, Px(46)))); return true;
            case Keys.Alt | Keys.F7: ShowFind(); return true;
            case Keys.Alt | Keys.F5: CompressItems(); return true;
            case Keys.Alt | Keys.F9: ExtractItems(false); return true;
            case Keys.Control | Keys.F: _active.BeginSearch(); return true;
            case Keys.Alt | Keys.F10: _active.CalcDirSizes(true); return true;
            case Keys.Control | Keys.Shift | Keys.F10: _active.CalcDirSizes(false); return true;
            case Keys.Alt | Keys.F12: ShowHistory(); return true;
            case Keys.Shift | Keys.F3: if (_active.Path.Length > 0) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_active.Path}\"") { UseShellExecute = true }); return true;
            case Keys.Shift | Keys.F4: NewFile(); return true;
            case Keys.Shift | Keys.F7: case Keys.Control | Keys.G: ChangeDir(); return true;
            case Keys.Shift | Keys.F9: ShowPlaces(_active, _active.PointToScreen(new Point(0, Px(46)))); return true;
            case Keys.Control | Keys.F9: _active.Refresh2(); return true;
            case Keys.Control | Keys.F10: CompareDirs(); return true;
            case Keys.Control | Keys.P: case Keys.Control | Keys.Shift | Keys.P: TogglePanes(); return true;
            case Keys.Control | Keys.F12: Filter(); return true;
            case Keys.Control | Keys.Shift | Keys.F11: WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; return true;
            case Keys.Shift | Keys.Escape: WindowState = FormWindowState.Minimized; return true;
            case Keys.Control | Keys.U: { var a = _l.Path; var b = _r.Path; _l.Navigate(b); _r.Navigate(a); return true; }
            case Keys.Alt | Keys.O: Other.Navigate(_active.Path); return true;
            case Keys.Control | Keys.Shift | Keys.Right: case Keys.Control | Keys.Shift | Keys.Left: LocateInOther(keyData == (Keys.Control | Keys.Shift | Keys.Right) == (_active == _l)); return true;
            case Keys.Control | Keys.C: case Keys.Control | Keys.Insert: ClipCopy(false); return true;
            case Keys.Control | Keys.X: ClipCopy(true); return true;
            case Keys.Control | Keys.V: case Keys.Shift | Keys.Insert: ClipPaste(); return true;
            case Keys.Control | Keys.H:
                _s.ShowHidden = !_s.ShowHidden; _l.ShowHidden = _r.ShowHidden = _s.ShowHidden; _l.Refresh2(); _r.Refresh2(); return true;
            case Keys.Control | Keys.L: DriveInfoDialog(); return true;
            case Keys.Control | Keys.Shift | Keys.U: _active.ShowMessage("Checking for updates..."); _ = (_updater ??= new Updater(_s.AutoUpdate)).CheckAsync(manual: true); return true;
            case Keys.Control | Keys.B: _barWanted = !_barWanted; _s.ShowKeyBar = _barWanted; PerformLayout(); return true;
            case Keys.Control | Keys.Shift | Keys.T:
                Theme.SetMode(Theme.Mode == "auto" ? "dark" : Theme.Mode == "dark" ? "light" : "auto");
                _active.ShowMessage("Theme: " + Theme.Mode); return true;
        }
        return false;
    }

    // keys whose commands need a real local folder
    private static readonly Keys[] OnlineBlocked =
    {
        Keys.F3, Keys.F4, Keys.Control | Keys.E, Keys.Control | Keys.Shift | Keys.E, Keys.Alt | Keys.F7, Keys.Alt | Keys.F5, Keys.Alt | Keys.F9,
        Keys.Shift | Keys.F3, Keys.Shift | Keys.F4, Keys.Control | Keys.F10, Keys.Control | Keys.Shift | Keys.Right, Keys.Control | Keys.Shift | Keys.Left,
        Keys.Control | Keys.L,
    };

    // ---- file operations ----------------------------------------------------------------------------------------
    private void RefreshBoth() { _l.Refresh2(); _r.Refresh2(); }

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

    // F3: the "Open with" dialog for the file under the cursor; a folder opens in File Explorer.
    private void OpenWithSelected()
    {
        if (ZipBlock()) return;
        if (_active.Current is { IsDir: false, IsUp: false } c) Native.OpenWith(Handle, _active.PathOf(c));
        else if (_active.Current is { IsDir: true, IsUp: false, IsDrive: false } d) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_active.PathOf(d)}\"") { UseShellExecute = true });      // folders: open in File Explorer
    }

    private void EditFile(string? path = null)
    {
        if (path == null && ZipBlock()) return;
        if (path == null) { if (_active.Current is not { IsDir: false } c) return; path = _active.PathOf(c); }
        // the program Windows has registered for editing this file type (Paint for pictures, Word for documents, Notepad for text, ...); no such program = the normal Open
        try { Process.Start(new ProcessStartInfo(path) { Verb = "edit", UseShellExecute = true, WorkingDirectory = _active.Path }); }
        catch { try { Native.Open(path, _active.Path); } catch (Exception ex) { _active.ShowMessage(ex.Message); } }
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
            _active.Navigate(_active.Path, n.Trim(), false);
            EditFile(full);
        }
        catch (Exception ex) { _active.ShowMessage(ex.Message); }
    }

    // F5 with one panel: copy the item(s) next to the original ("name - Copy.ext"); a single copy goes straight into rename
    private async void DuplicateSelected()
    {
        var pane = _active; var items = pane.Targets();
        if (pane.InOnline) { pane.ShowMessage("Not available in OneDrive Online"); return; }
        if (items.Count == 0 || pane.InZip || pane.Path.Length == 0) return;
        var to = pane.Path; var h = Handle; var made = new List<string>();
        try
        {
            await Task.Run(() => { foreach (var it in items) { var f = Path.Combine(to, it.Name); var c = CopyName(to, f); if (Native.FileOp(h, Native.FO_COPY, new[] { f }, c, false, true)) made.Add(c); } });
        }
        catch (Exception ex) { pane.ShowMessage(ex.Message); }
        if (made.Count == 1) pane.RefreshThenRename(Path.GetFileName(made[0])); else RefreshBoth();
    }

    private async void CopyMove(bool move)
    {
        if (_maxPane) { if (!move) DuplicateSelected(); return; }
        var src = _active; var dst = Other;
        var items = src.Targets();
        if (items.Count == 0) return;
        if (src.InOnline || dst.InOnline)
        {
            if (src.InZip || dst.InZip) { src.ShowMessage("Archives and OneDrive Online cannot be combined"); return; }
            OnlineTransfer(move); return;
        }
        if (src.InZip || dst.InZip) { ZipTransfer(move); return; }
        if (src.Path.Length == 0 || dst.Path.Length == 0) { src.ShowMessage("Open a folder in both panels first"); return; }
        string verb = move ? "Move" : "Copy";
        var names = string.Join("\n", items.Take(6).Select(i => (i.IsDir ? "▸ " : "   ") + i.Name));
        if (items.Count > 6) names += $"\n… and {items.Count - 6} more";
        string head = $"{verb} {(items.Count == 1 ? "this item" : items.Count + " items")} to the other panel?";
        if (!DarkDialog.Confirm(this, verb, head + "\n\n" + names, verb)) return;
        try
        {
            var to = dst.Path;
            var froms = items.Select(src.PathOf).ToList();
            var h = Handle;
            await Task.Run(() => Native.FileOp(h, move ? Native.FO_MOVE : Native.FO_COPY, froms, to));
        }
        catch (Exception ex) { src.ShowMessage(ex.Message); }
        src.ClearSelection();
        RefreshBoth();
    }

    // ---- ZIP archives ------------------------------------------------------------------------------------------------
    private bool ZipBlock()
    {
        if (!_active.InZip && !_active.InOnline) return false;
        _active.ShowMessage(_active.InOnline ? "Not available in OneDrive Online" : "Not available inside an archive");
        return true;
    }

    // ---- OneDrive Online (onedrive:\) ------------------------------------------------------------------------------------
    // Typed sharing link: the folder opens at once, named by OneDrive (a second link to the same folder reuses it); it is remembered in the settings.
    private async void OpenOnlineLink(PaneView pane, string link)
    {
        using var busy = pane.Busy("Opening the link…");
        try
        {
            var m = await Task.Run(() => OnlineDrive.MountFromLink(link));
            var known = OnlineDrive.Mounts().FirstOrDefault(x => x.DriveId == m.DriveId && x.ItemId == m.ItemId);
            if (known == null) { m.Name = OnlineDrive.UniqueMountName(OnlineDrive.CleanName(m.Name)); OnlineDrive.AddMount(m); known = m; }
            pane.Navigate(OnlineDrive.Scheme + "\\" + OnlineDrive.SharedMark + known.Name);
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

    private void SignOutOnline()
    {
        if (!DarkDialog.Confirm(this, "Sign out", "Sign out of OneDrive Online?\n\nPanels showing OneDrive go back to a local folder. Your files are not touched; you can sign in again later.", "Sign out", false)) return;
        OnlineAuth.SignOut();
        foreach (var p in new[] { _l, _r }) if (p.InOnline) p.Navigate(Places.Home);
        _active.ShowMessage("Signed out of OneDrive Online");
    }

    // F5 / F6 between a local folder and OneDrive (or two online folders): uploads, downloads or server-side copies
    private async void OnlineTransfer(bool move)
    {
        var src = _active; var dst = Other; var items = src.Targets();
        if (items.Count == 0) return;
        if (src.Path.Length == 0 || dst.Path.Length == 0) { src.ShowMessage("Open a folder in both panels first"); return; }
        string verb = move ? "Move" : "Copy", ing = move ? "Moving" : "Copying", to = dst.Path; var h = Handle;
        using var busy1 = src.Busy(ing + "…"); using var busy2 = dst.Busy(ing + "…");
        try
        {
            var clash = await Task.Run(() => OnlineDrive.Existing(to, items.Select(i => i.Name)));
            var names = string.Join("\n", items.Take(6).Select(i => (i.IsDir ? "▸ " : "   ") + i.Name));
            if (items.Count > 6) names += $"\n… and {items.Count - 6} more";
            var head = $"{verb} {(items.Count == 1 ? "this item" : items.Count + " items")} to the other panel?";
            if (clash.Count > 0) head += $"\n{clash.Count} item(s) already exist there and will be overwritten.";
            if (!DarkDialog.Confirm(this, verb, head + "\n\n" + names, verb, clash.Count > 0)) return;
            var list = items.Select(i => new OnlineDrive.Item(src.PathOf(i), i.IsDir, i.Time)).ToList();
            var done = await Task.Run(() => OnlineDrive.Transfer(list, to, move, t => BeginInvoke(() => src.ShowMessage(t))));
            if (move && !src.InOnline && done.Count > 0) await Task.Run(() => Native.FileOp(h, Native.FO_DELETE, done, null, recycle: true, noConfirm: true));
            src.ShowMessage($"{done.Count} item(s) {(move ? "moved" : "copied")}");
        }
        catch (Exception ex) { src.ShowMessage(ex.Message); }
        src.ClearSelection();
        RefreshBoth();
    }

    private async void DeleteOnline(List<Entry> items)
    {
        var src = _active;
        var names = string.Join("\n", items.Take(6).Select(i => (i.IsDir ? "▸ " : "   ") + i.Name));
        if (items.Count > 6) names += $"\n… and {items.Count - 6} more";
        if (!DarkDialog.Confirm(this, "Delete", "Delete from OneDrive? The items go to the OneDrive recycle bin.\n\n" + names, "Delete", true)) return;
        using var busy = src.Busy("Deleting…");
        try { foreach (var it in items) { var p = src.PathOf(it); await Task.Run(() => OnlineDrive.Delete(p)); } }
        catch (Exception ex) { src.ShowMessage(ex.Message); }
        RefreshBoth();
    }

    private async void ZipTransfer(bool move)
    {
        var src = _active; var dst = Other; var items = src.Targets();
        if (items.Count == 0) return;
        if (src.InZip && dst.InZip) { src.ShowMessage("Copying between archives is not supported"); return; }
        try
        {
            if (src.ZipInfo is { } zi)
            {
                if (dst.Path.Length == 0) { src.ShowMessage("Open a folder in the other panel first"); return; }
                var clash = ZipOps.Existing(dst.Path, items.Select(i => i.Name));
                if (clash.Count > 0 && !DarkDialog.Confirm(this, "Extract", $"{clash.Count} item(s) already exist in the destination and will be overwritten:\n\n" + string.Join("\n", clash.Take(6)), "Overwrite", true)) return;
                var list = items.Select(i => (i.Name, i.IsDir)).ToList(); var to = dst.Path;
                await Task.Run(() => ZipOps.Extract(zi.Zip, zi.Inner, list, to));
                if (move) await Task.Run(() => ZipOps.Delete(zi.Zip, zi.Inner, list));
            }
            else if (dst.ZipInfo is { } zd)
            {
                var paths = items.Select(src.PathOf).ToList(); var h = Handle;
                await Task.Run(() => ZipOps.Add(zd.Zip, zd.Inner, paths));
                if (move) await Task.Run(() => Native.FileOp(h, Native.FO_DELETE, paths, null, recycle: true, noConfirm: true));
            }
        }
        catch (Exception ex) { src.ShowMessage(ex.Message); }
        src.ClearSelection();
        RefreshBoth();
    }

    private async void DeleteFromZip(List<Entry> items)
    {
        var src = _active; var zi = src.ZipInfo!.Value;
        var names = string.Join("\n", items.Take(6).Select(i => (i.IsDir ? "▸ " : "   ") + i.Name));
        if (items.Count > 6) names += $"\n… and {items.Count - 6} more";
        if (!DarkDialog.Confirm(this, "Delete", "Delete from the archive? This cannot be undone.\n\n" + names, "Delete", true)) return;
        var list = items.Select(i => (i.Name, i.IsDir)).ToList();
        try { await Task.Run(() => ZipOps.Delete(zi.Zip, zi.Inner, list)); }
        catch (Exception ex) { src.ShowMessage(ex.Message); }
        RefreshBoth();
    }

    // Alt+F5: pack the marked items into a new .zip next to them
    private async void CompressItems(List<Entry>? only = null)
    {
        var src = _active;
        if (src.InZip || src.Path.Length == 0) { src.ShowMessage("Open a normal folder first"); return; }
        var items = only ?? src.Targets();
        if (items.Count == 0) return;
        var paths = items.Select(src.PathOf).ToList();
        src.ShowMessage("Compressing…");
        try
        {
            var made = await Task.Run(() => ZipOps.Compress(paths));
            src.ClearSelection();
            RefreshBoth();
            src.Navigate(src.Path, Path.GetFileName(made), false);
            src.RenameWhenLoaded(Path.GetFileName(made));
        }
        catch (Exception ex) { src.ShowMessage(ex.Message); }
    }

    private static bool IsZip(Entry e) => !e.IsDir && !e.IsUp && !e.IsDrive && e.Ext.Equals("zip", StringComparison.OrdinalIgnoreCase);

    // Alt+F9: unpack the marked .zip files (or the open archive) into a folder named after the archive; `here` = into the current folder
    private async void ExtractItems(bool here, List<Entry>? only = null)
    {
        var src = _active; var zips = new List<string>(); string? dirHere = null;
        if (src.ZipInfo is { } zi) { zips.Add(zi.Zip); dirHere = Path.GetDirectoryName(zi.Zip); }
        else
        {
            foreach (var e in only ?? src.Targets()) if (IsZip(e)) zips.Add(src.PathOf(e));
            dirHere = src.Path;
        }
        if (zips.Count == 0) { src.ShowMessage("Select a .zip file first"); return; }
        src.ShowMessage("Extracting…");
        string? last = null;
        try
        {
            await Task.Run(() =>
            {
                foreach (var z in zips)
                {
                    var dest = here ? dirHere! : ZipOps.FolderFor(z);
                    ZipOps.ExtractAll(z, dest); last = dest;
                }
            });
        }
        catch (Exception ex) { src.ShowMessage(ex.Message); return; }
        src.ClearSelection();
        RefreshBoth();
        if (!here && last != null && !src.InZip) src.Navigate(src.Path, Path.GetFileName(last), false);
        src.ShowMessage("Extracted");
    }

    private async void DeleteItems(bool permanent, List<Entry>? only = null)
    {
        var src = _active;
        var items = only ?? src.Targets();
        if (items.Count == 0) return;
        if (src.InOnline) { DeleteOnline(items); return; }
        if (src.InZip) { DeleteFromZip(items); return; }
        var names = string.Join("\n", items.Take(6).Select(i => (i.IsDir ? "▸ " : "   ") + i.Name));
        if (items.Count > 6) names += $"\n… and {items.Count - 6} more";
        string head = permanent
            ? $"Permanently delete {(items.Count == 1 ? "this item" : items.Count + " items")}? This cannot be undone."
            : $"Move {(items.Count == 1 ? "this item" : items.Count + " items")} to the Recycle Bin?";
        if (!DarkDialog.Confirm(this, "Delete", head + "\n\n" + names, permanent ? "Delete" : "Recycle", true)) return;
        var froms = items.Select(src.PathOf).ToList();
        var h = Handle;
        try { await Task.Run(() => Native.FileOp(h, Native.FO_DELETE, froms, null, recycle: !permanent, noConfirm: true)); }
        catch (Exception ex) { src.ShowMessage(ex.Message); }
        RefreshBoth();
    }

    // F7: a name row opens at once (folder by default); Up / Down pick the type from the suggestions (ZIP from the marked items,
    // folder, the file types Explorer offers), typing an extension narrows them
    private void MakeDir()
    {
        var pane = _active;
        if (pane.Path.Length == 0) return;
        if (pane.InZip || pane.InOnline) { pane.BeginNewFolder(); return; }
        var marked = pane.Marked();
        var list = new List<NewChoice>();
        if (marked.Count > 0)
        {
            // marked items: the default is a ZIP of them (named after the item / the folder), the empty-ZIP file type is left out
            var paths = marked.Select(pane.PathOf).ToList();
            string stem = marked.Count == 1 ? Path.GetFileNameWithoutExtension(paths[0].TrimEnd('\\')) : Path.GetFileName(pane.Path.TrimEnd('\\'));
            if (string.IsNullOrEmpty(stem)) stem = "Archive";
            list.Add(new NewChoice
            {
                Label = marked.Count == 1 ? "ZIP archive from the selected item" : $"ZIP archive from {marked.Count} items", Ext = "zip", Icon = ShellIcons.ForExt("zip").Icon,
                IsDefault = true, DefaultStem = stem, Make = p => ZipOps.CreateAt(p, paths),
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
            _s.Columns = string.Join(",", new[] { _l.ColExt ? "ext" : "", _l.ColSize ? "size" : "", _l.ColBytes ? "bytes" : "", _l.ColDate ? "date" : "", _l.ColTime ? "time" : "", _l.ColAttr ? "attr" : "", _l.ColStatus ? "" : "nostatus" }.Where(x => x.Length > 0));
            _r.ColExt = _l.ColExt; _r.ColSize = _l.ColSize; _r.ColBytes = _l.ColBytes; _r.ColDate = _l.ColDate; _r.ColTime = _l.ColTime; _r.ColAttr = _l.ColAttr; _r.ColStatus = _l.ColStatus;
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
        var a = _l.Items.Where(e => !e.IsDir && !e.IsUp).ToDictionary(e => e.Name, StringComparer.OrdinalIgnoreCase);
        var b = _r.Items.Where(e => !e.IsDir && !e.IsUp).ToDictionary(e => e.Name, StringComparer.OrdinalIgnoreCase);
        bool Diff(Entry e, Dictionary<string, Entry> other) => !other.TryGetValue(e.Name, out var o) || e.Time > o.Time.AddSeconds(2) || e.Size != o.Size;
        _l.MarkWhere(e => Diff(e, b)); _r.MarkWhere(e => Diff(e, a));
        _active.ShowMessage("Marked files that are missing, newer or different in the other panel");
    }

    private void LocateInOther(bool towardRight)
    {
        var o = _active == _l ? _r : _l;
        if (_active.Current is not { IsUp: false } c) return;
        var full = _active.PathOf(c);
        if (c.IsDir) o.Navigate(full); else o.Locate(full, false);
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

    private void ClipCopy(bool cut, List<Entry>? only = null)
    {
        var items = only ?? _active.Targets();
        if (items.Count == 0) return;
        _onlineClip = null;
        if (_active.InOnline)
        {
            // OneDrive items cannot be on the Windows clipboard as files: Twin keeps the list itself until something else is copied
            _onlineClip = new OnlineClip(items.Select(i => new OnlineDrive.Item(_active.PathOf(i), i.IsDir, i.Time)).ToList(), cut);
            Clipboard.Clear();
            _active.ShowMessage($"{(cut ? "Cut" : "Copied")} {items.Count} item(s) from OneDrive");
            return;
        }
        var sc = new System.Collections.Specialized.StringCollection();
        if (_active.ZipInfo is { } zi)
        {
            // from an archive: unpack to a temp folder and put those files on the clipboard (always a copy)
            try
            {
                var tmp = Path.Combine(Path.GetTempPath(), "Twin", "clip", Guid.NewGuid().ToString("N"));
                ZipOps.Extract(zi.Zip, zi.Inner, items.Select(i => (i.Name, i.IsDir)).ToList(), tmp);
                foreach (var i in items) sc.Add(Path.Combine(tmp, i.Name));
            }
            catch (Exception ex) { _active.ShowMessage(ex.Message); return; }
            cut = false;
        }
        else foreach (var i in items) sc.Add(_active.PathOf(i));
        var d = new DataObject();
        d.SetFileDropList(sc);
        d.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
        Clipboard.SetDataObject(d, true);
        _active.ShowMessage($"{(cut ? "Cut" : "Copied")} {items.Count} item(s)");
    }

    // "name - Copy.ext", then "name - Copy (2).ext"… (like Explorer) for the first free name in the folder
    private static string CopyName(string dir, string src)
    {
        src = src.TrimEnd('\\');
        bool isDir = Directory.Exists(src);
        string stem = isDir ? Path.GetFileName(src) : Path.GetFileNameWithoutExtension(src), ext = isDir ? "" : Path.GetExtension(src);
        for (int n = 1; ; n++)
        {
            var cand = Path.Combine(dir, $"{stem} - Copy{(n > 1 ? $" ({n})" : "")}{ext}");
            if (!File.Exists(cand) && !Directory.Exists(cand)) return cand;
        }
    }

    private sealed record OnlineClip(List<OnlineDrive.Item> Items, bool Cut);
    private OnlineClip? _onlineClip;

    // Ctrl+V into / from OneDrive: `items` are online paths or local files (`localFiles` = the same local paths, recycled after a move).
    private async void PasteOnline(List<OnlineDrive.Item> items, bool move, List<string>? localFiles, PaneView? target = null, string? dest = null)
    {
        var pane = target ?? _active; string to = dest ?? pane.Path; var h = Handle;
        if (to.Length == 0 || pane.InZip) return;
        using var busy = pane.Busy((move ? "Moving" : "Copying") + "…");
        bool InPlace(OnlineDrive.Item i) => !move && OnlineDrive.Is(i.Path) && string.Equals(OnlineDrive.Parent(i.Path).TrimEnd('\\'), to.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        try
        {
            if (OnlineDrive.Is(to))
            {
                var clash = await Task.Run(() => OnlineDrive.Existing(to, items.Where(i => !InPlace(i)).Select(i => OnlineDrive.Leaf(i.Path))));
                if (clash.Count > 0 && !DarkDialog.Confirm(this, "Paste", $"{clash.Count} item(s) already exist there and will be overwritten.\n\n" + string.Join("\n", clash.Take(6).Select(c => "   " + c)), "Overwrite", true)) return;
            }
            // copying into the folder an online item is already in makes "name - Copy.ext" instead of doing nothing
            var same = items.Where(InPlace).ToList();
            if (same.Count > 0) { items = items.Where(i => !same.Contains(i)).ToList(); await Task.Run(() => { foreach (var s in same) OnlineDrive.Duplicate(s); }); }
            var done = items.Count == 0 ? new List<string>() : await Task.Run(() => OnlineDrive.Transfer(items, to, move, t => BeginInvoke(() => pane.ShowMessage(t))));
            if (same.Count > 0) done.AddRange(same.Select(s => s.Path));
            if (move && localFiles != null && done.Count > 0) await Task.Run(() => Native.FileOp(h, Native.FO_DELETE, done, null, recycle: true, noConfirm: true));
            pane.ShowMessage(done.Count == 0 ? "Nothing to paste here" : $"{done.Count} item(s) {(move ? "moved" : "copied")}");
            if (move && target == null) { _onlineClip = null; Clipboard.Clear(); }
        }
        catch (Exception ex) { pane.ShowMessage(ex.Message); }
        RefreshBoth();
    }

    private async void ClipPaste()
    {
        if (_active.Path.Length == 0) return;
        if (Clipboard.ContainsFileDropList()) _onlineClip = null;      // something newer came from outside
        if (_onlineClip != null) { PasteOnline(_onlineClip.Items, _onlineClip.Cut, null); return; }
        if (_active.InOnline && Clipboard.ContainsFileDropList())
        {
            var lf = Clipboard.GetFileDropList().Cast<string>().ToList();
            bool lcut = Clipboard.GetDataObject()?.GetData("Preferred DropEffect") is MemoryStream lm && lm.Length >= 4 && (BitConverter.ToInt32(lm.ToArray(), 0) & 2) != 0;
            PasteOnline(lf.Select(f => new OnlineDrive.Item(f, Directory.Exists(f), Directory.Exists(f) ? Directory.GetLastWriteTime(f) : File.GetLastWriteTime(f))).ToList(), lcut, lf);
            return;
        }
        if (!Clipboard.ContainsFileDropList())
        {
            // Salamander: Ctrl+V with a path on the clipboard goes there
            if (!_active.InZip && Clipboard.ContainsText() && !string.IsNullOrWhiteSpace(Clipboard.GetText()) && Places.Resolve(Clipboard.GetText().Split('\n')[0], _active.Path) is { } r) _active.Navigate(r.Dir, r.Focus);
            return;
        }
        var files = Clipboard.GetFileDropList().Cast<string>().ToList();
        bool cut = false;
        if (Clipboard.GetDataObject()?.GetData("Preferred DropEffect") is MemoryStream ms && ms.Length >= 4) cut = (BitConverter.ToInt32(ms.ToArray(), 0) & 2) != 0;
        var to = _active.Path; var h = Handle;
        if (_active.ZipInfo is { } zd)
        {
            try
            {
                await Task.Run(() => ZipOps.Add(zd.Zip, zd.Inner, files));
                if (cut) await Task.Run(() => Native.FileOp(h, Native.FO_DELETE, files, null, recycle: true, noConfirm: true));
            }
            catch (Exception ex) { _active.ShowMessage(ex.Message); }
            if (cut) Clipboard.Clear();
            RefreshBoth();
            return;
        }
        // copying into the folder the item is already in makes a copy ("name - Copy.ext") instead of asking to overwrite
        bool Same(string f) => string.Equals(Path.GetDirectoryName(f.TrimEnd('\\')), to.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        var dup = cut ? new List<string>() : files.Where(Same).ToList();
        var made = new List<string>();
        if (cut) files = files.Where(f => !Same(f)).ToList();      // moving to where it already is: nothing to do
        else files = files.Where(f => !dup.Contains(f)).ToList();
        try
        {
            await Task.Run(() =>
            {
                if (files.Count > 0) Native.FileOp(h, cut ? Native.FO_MOVE : Native.FO_COPY, files, to);
                foreach (var f in dup) { var c = CopyName(to, f); if (Native.FileOp(h, Native.FO_COPY, new[] { f }, c, false, true)) made.Add(c); }
            });
        }
        catch (Exception ex) { _active.ShowMessage(ex.Message); }
        if (cut) Clipboard.Clear();
        if (!cut && files.Count == 0 && made.Count == 1) { _active.RefreshThenRename(Path.GetFileName(made[0])); Other.Refresh2(); } else RefreshBoth();
    }

    private FindForm? ShowFind()
    {
        if (_find != null && !_find.IsDisposed) { _find.SetLookIn(_active.Path); _find.Activate(); return _find; }
        _find = new FindForm(_active.Path,
            (full, select) => _active.Locate(full, select),
            full => { _active.Locate(full, false); Activate(); _active.Focus(); },
            Icon);
        _find.FormClosed += (_, _) => _find = null;
        _find.Show(this);
        return _find;
    }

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

    private void ShowPlaces(PaneView pane, Point screen)
    {
        pane.Focus();
        using var m = new NativeMenu();
        var cur = pane.Path;
        if (cur.Length > 0)
        {
            m.Add(IsFav(cur) ? "Remove from favorites\tCtrl+D" : "Add to favorites\tCtrl+D", () => ToggleFavorite(pane), !IsPreset(cur), icon: MenuGlyph(IsFav(cur) ? "\uE735" : "\uE734"));
            m.Add(IsHome(cur) ? "Reset Home folder" : "Set as Home folder", () => ToggleHome(pane), icon: MenuGlyph("\uE80F"));
            m.AddSeparator();
        }
        for (int n = 1; n <= 9; n++)
        {
            var p = Places.Hot(_s, n);
            if (p == null) continue;
            var name = _s.HotPaths.ContainsKey(n.ToString()) ? p : Places.NameOf(p);
            m.Add($"{name}\tCtrl+{n}", () => pane.Navigate(p), isChecked: string.Equals(p, cur, StringComparison.OrdinalIgnoreCase));
        }
        var favs = Favs();
        if (favs.Count > 0)
        {
            m.AddSeparator();
            for (int i = 0; i < favs.Count; i++)
            {
                var ff = favs[i];
                m.Add($"\u2605 {Places.NameOf(ff)}" + (i < 9 ? $"\t{FavKey(i + 1)}" : ""), () => pane.Navigate(ff), isChecked: string.Equals(ff, cur, StringComparison.OrdinalIgnoreCase));
            }
        }
        m.AddSeparator();
        m.Add("OneDrive Online", () => pane.Navigate(OnlineDrive.Root), isChecked: OnlineDrive.Is(cur) && OnlineDrive.Split(cur).Mount == null, icon: MenuGlyph("\uE753"));      // own drive only; a shared link is a place of its own
        if (OnlineAuth.SignedIn) m.Add("Sign out of OneDrive Online", SignOutOnline);
        var extra = Places.Extra();
        if (extra.Count > 0)
        {
            m.AddSeparator();
            foreach (var x in extra) { var pp = x.Path; m.Add(x.Name, () => pane.Navigate(pp), isChecked: string.Equals(pp, cur, StringComparison.OrdinalIgnoreCase)); }
        }
        m.AddSeparator();
        foreach (var d in DriveInfo.GetDrives())
        {
            string label = d.Name.TrimEnd('\\');
            try { if (d.IsReady) label += $"   {d.VolumeLabel}  ({Native.FormatSize(d.AvailableFreeSpace)} free)"; } catch { }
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
        foreach (var (p, idx) in list)
        {
            int n = idx;
            m.Add(pane.HistoryLabel(p), () => pane.GoHistory(back, n));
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
        List<Entry> targets = new();
        if (onItem) { targets = pane.Targets(); if (!targets.Contains(cur!)) targets = new List<Entry> { cur! }; }
        bool single = targets.Count == 1;
        bool clip = Clipboard.ContainsFileDropList() || _onlineClip != null;
        using var m = new NativeMenu();
        if (pane.InOnline)
        {
            if (targets.Count > 0)
            {
                m.Add("Open\tEnter", () => pane.Open(targets[0]), single);
                m.Add("Open in browser", () => OpenInBrowser(targets[0].IsUp ? pane.Path : pane.PathOf(targets[0])), single);
                m.Add("Cut\tCtrl+X", () => ClipCopy(true, targets));
                m.Add("Copy\tCtrl+C", () => ClipCopy(false, targets));
                m.Add("Rename\tF2", pane.BeginRename, single);
                m.Add("Delete\tDel", () => DeleteItems(false, targets));
                if (!_maxPane)
                {
                    m.AddSeparator();
                    m.Add("Copy to the other panel\tF5", () => CopyMove(false));
                    m.Add("Move to the other panel\tF6", () => CopyMove(true));
                }
                m.AddSeparator();
            }
            m.Add("Paste\tCtrl+V", ClipPaste, clip && pane.Path.Length > 0);
            m.Add("Open this folder in browser", () => OpenInBrowser(pane.Path));
            m.Add("New folder\tF7", MakeDir);
            m.Add("Refresh\tCtrl+R", pane.Refresh2);
            if (OnlineAuth.SignedIn) { m.AddSeparator(); m.Add("Sign out of OneDrive Online", SignOutOnline); }
            m.Show(Handle, screen);
            return;
        }
        if (pane.InZip)
        {
            if (targets.Count > 0)
            {
                m.Add("Open\tEnter", () => pane.Open(targets[0]), single);
                m.Add("Copy\tCtrl+C", () => ClipCopy(false, targets));
                if (!_maxPane) m.Add("Extract to the other panel\tF5", () => CopyMove(false));
                m.Add("Delete from archive\tDel", () => DeleteItems(false, targets));
                m.AddSeparator();
            }
            m.Add("Paste\tCtrl+V", ClipPaste, clip);
            m.Add("Extract all to a folder\tAlt+F9", () => ExtractItems(false));
            m.Add("Refresh\tCtrl+R", pane.Refresh2);
            m.Show(Handle, screen);
            return;
        }
        if (targets.Count > 0)
        {
            var first = targets[0]; var full = pane.PathOf(first);
            if (single && first.IsDir) m.Add("Open in File Explorer\tF3", () => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{full}\"") { UseShellExecute = true }));
            else m.Add("Open\tEnter", () => pane.Open(first), single);
            if (single && !first.IsDir) { m.Add("Open with…\tF3", () => Native.OpenWith(Handle, full)); }
            if (single && first.IsDir) m.Add("Open in Terminal", () => Native.Terminal(full));
            if (single && !first.IsDir) m.Add("Show in File Explorer\tCtrl+E", RevealInExplorer);
            m.AddSeparator();
            m.Add("Cut\tCtrl+X", () => ClipCopy(true, targets));
            m.Add("Copy\tCtrl+C", () => ClipCopy(false, targets));
            m.Add("Paste\tCtrl+V", ClipPaste, clip && pane.Path.Length > 0);
            m.Add("Copy as path\tAlt+Ins", () => { Clipboard.SetText(string.Join("\r\n", targets.Select(pane.PathOf))); pane.ShowMessage("Path copied"); });
            m.Add("Share\tF4", () => { if (!Native.ShareItems(Handle, targets.Select(pane.PathOf).ToList())) pane.ShowMessage("Share is not available: " + Native.LastShareError); });
            m.AddSeparator();
            if (!targets.All(IsZip)) m.Add("Compress to ZIP\tAlt+F5", () => CompressItems(targets));
            else
            {
                m.Add("Extract here", () => ExtractItems(true, targets));
                m.Add("Extract to folder\tAlt+F9", () => ExtractItems(false, targets));
            }
            if (pane.InCloud)
            {
                m.AddSeparator();
                var paths = targets.Select(pane.PathOf).ToList();
                m.Add("Always keep on this device", () => { Native.CloudPin(paths, true); pane.ShowMessage("Downloading…"); });
                m.Add("Free up space", () => { Native.CloudPin(paths, false); pane.ShowMessage("Freeing up space…"); });
            }
            m.AddSeparator();
            m.Add("Rename\tF2", () => pane.BeginRename(targets.Count > 1));      // several marked items: one mask for all
            m.Add("Delete\tDel", () => DeleteItems(false, targets));
            m.AddSeparator();
            m.Add("Properties\tAlt+Enter", () => Native.Properties(Handle, full), single);
        }
        else
        {
            m.Add("New\tF7", MakeDir, pane.Path.Length > 0);
            m.Add("Paste\tCtrl+V", ClipPaste, clip && pane.Path.Length > 0);
            m.Add("Refresh\tCtrl+R", pane.Refresh2);
            m.Add("Open in Terminal", () => Native.Terminal(pane.Path), pane.Path.Length > 0);
            m.AddSeparator();
            m.Add("Properties", () => Native.Properties(Handle, pane.Path), pane.Path.Length > 0);
        }
        m.AddSeparator();
        m.Add("Show more options\tShift+F10", () => ShowShell(pane, screen, ContextKind.Full));
        m.Show(Handle, screen);
    }

    private void ShowShell(PaneView pane, Point screen, ContextKind kind)
    {
        if (ZipBlock()) return;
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
        Cursor = Cursors.AppStarting;
        try { if (ShellMenu.Show(Handle, paths, screen, (ModifierKeys & Keys.Shift) != 0)) RefreshBoth(); }
        finally { Cursor = Cursors.Default; }
    }
}
