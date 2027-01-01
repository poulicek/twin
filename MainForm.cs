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
    private readonly PanelCount _panels;
    private bool _maxPane => _panels.Single;      // one panel is shown
    private bool _argContent, _argNoSub;
    private readonly HintOverlay _hint = new();
    private readonly System.Windows.Forms.Timer _hintTimer = new() { Interval = 60 };
    private long _ctrlSince;
    private bool _hintBlocked;

    // Start-up without a white flash (FirstShow): the first show is held back until both panels have their first listing, half a second at most.
    private readonly FirstShow _first;
    private bool _ready = true, _held;
    private int _firstLoads;
    protected override void SetVisibleCore(bool value)
    {
        if (value && !_ready) { if (!IsHandleCreated) CreateHandle(); _held = true; value = false; _showLimit.Start(); }
        base.SetVisibleCore(value);
    }
    private readonly System.Windows.Forms.Timer _showLimit = new() { Interval = 500 };      // from the moment it could be shown: a slow drive does not keep the window away
    private void ShowWhenReady()
    {
        if (_ready) return;
        _ready = true; _showLimit.Stop();
        foreach (var p in new[] { _l, _r }) p.ShownEarly();      // (one that has its list says nothing)
        if (_held) { _held = false; Visible = true; Activate(); }
    }
    // What is not painted yet.
    private void Ground(Graphics g)
    {
        g.Clear(Theme.P.Surround);
        using var b = new SolidBrush(Theme.P.Back);
        foreach (var p in new[] { _l, _r }) if (p.Visible) g.FillRectangle(b, p.Bounds);
    }

    private PaneView Other => _active == _l ? _r : _l;

    // One panel or two (max 2 for now; when which: PanelCount). Ctrl+P: the active panel stays when one is removed, the window
    // shrinks / grows by one panel so the visible one keeps its size; the added panel opens the active panel's folder.
    private bool _inToggle;
    private int TwoMin => Px(800) + (Width - ClientSize.Width);          // window width below which two panels do not fit

    private void ShowOther()
    {
        if (Other.Path != _active.Path) Other.Navigate(_active.Path); else Other.Refresh2();
    }

    private void TogglePanes()
    {
        _active.EndPair();
        int delta = (_maxPane ? _active.Width : Other.Width) + Px(10);
        bool wasMax = WindowState == FormWindowState.Maximized;
        _inToggle = true;
        try
        {
            bool single = _panels.Toggle(); _s.Change(s => s.SinglePane = single);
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
        finally { _inToggle = false; _panels.Seen(ClientSize.Width); }
    }

    protected override void OnLoad(EventArgs e) { base.OnLoad(e); _panels.Seen(ClientSize.Width); AutoPanes(); }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e); AutoPanes();
    }

    private void AutoPanes()
    {
        if (_inToggle || !IsHandleCreated || _bar == null || _active == null || WindowState == FormWindowState.Minimized) return;
        bool was = _maxPane;
        if (!_maxPane && ClientSize.Width < Px(800)) _active.EndPair();
        if (_panels.Resized(ClientSize.Width, Px(800), Px(860)) is { } single) _s.Change(s => s.SinglePane = single);
        if (_maxPane != was) PerformLayout();
    }

    public MainForm(string[] args, string? text = null, string? favorite = null, bool import = false)
    {
        (_text, _favorite, _importFirst) = (text, favorite, import);
        _first = new(this, Ground);
        _saved = new(_s);
        _panels = new(_s.SinglePane);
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
        var shot = StartDiagnostics(args, out args);
        ShellNew.Prefetch();
        _ready = shot != null;
        _showLimit.Tick += (_, _) => ShowWhenReady();

        Theme.Mode = _s.Theme;
        TextEditor.CheckSpelling = _s.CheckSpelling;
        TextEditor.SpellingSwitched += () => _s.Change(s => s.CheckSpelling = TextEditor.CheckSpelling);
        Theme.Init(SynchronizationContext.Current);
        Text = TestBuild.Title("", TestBuild.Name);
        try { Icon = new Icon(Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")!); } catch { }
        MinimumSize = new Size(Px(360), Px(400));
        BackColor = Theme.P.Surround;
        _active = _s.ActivePane == 1 ? _r : _l;      // (before the window gets its size: from _ratio on it lays out, and with one panel that needs it)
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
        ApplyMinSize();
        foreach (var sp in new[] { _l, _r }) if (_argNoSub || _argContent) sp.SetSearchOptions(!_argNoSub, _argContent);
        _files = new FileCommands(this, () => _active, p => _maxPane ? null : p == _l ? _r : _l, RefreshBoth, _work)
        {
            Patterns = NamesUsed, PatternUsed = NameUsed, PatternForgotten = NameForgotten, Kept = _s,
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
            p.EnlargeToggled += pane => { _ratio.Toggle(pane == _l); Enlarged(); };
            p.ViewClosed += () => { _ratio.ViewClosed(); Reshare(); };
            p.Across = () => _maxPane ? null : p == _l ? _r : _l;
            p.PopRequested += OpenPad;
            p.Activated += pane => { _active = pane; UpdateTitle(); _bar.Check(); };
            p.Invalidated += (_, _) => _bar.Check();      // another place, results: the bar follows
            p.MouseDown += (_, _) => MouseUsed(); p.MouseWheel += (_, _) => MouseUsed();
            p.Navigated += pane => { if (pane == _active) UpdateTitle(); if (!_ready && ++_firstLoads >= 2) ShowWhenReady(); };
            p.PlacesRequested += (pane, pt) => ShowPlaces(pane, pt);
            p.ItemsDropped += _files.Drop;
            p.ContextRequested += ShowContext;
            p.OnlineLinkEntered += OpenOnlineLink;
            p.Patterns = NamesUsed; p.PatternUsed += NameUsed; p.PatternForgotten += NameForgotten;
            p.RecentSearches = () => _s.RecentSearches.ToList();
            p.SearchRemembered += text => _s.Change(s => SearchSuggestions.Record(s.RecentSearches, text));
            p.SearchForgotten += text => _s.Change(s => SearchSuggestions.Forget(s.RecentSearches, text));
            p.HistoryRequested += ShowNavHistory;
            p.ShowHidden = _s.ShowHidden;
            p.Columns = ColumnSet.Parse(_s.Columns);
            p.ColumnsRequested += ShowColumns;
            p.Favorites = _saved.Favorites; p.FavoriteView = _saved.ViewOf; p.FavoriteRenamed = (path, name) => { _saved.Rename(path, name); FavoritesRenamed(); };
            p.IsFavorite = _saved.IsFavorite; p.IsHomePath = _saved.IsHome; p.ViewSwitched += x => _saved.SetView(x.Path, x.View); p.Intercept = HintKey;
        }
        _files.AddFavorites = AddFavorites;
        _files.RemoveFavorites = paths => { foreach (var p in paths) _saved.Remove(p); FavoritesRenamed(); };
        _l.SortKey = _s.LeftSort; _l.SortDesc = _s.LeftDesc;
        _r.SortKey = _s.RightSort; _r.SortDesc = _s.RightDesc;
        _split.Dragged += x =>
        {
            _ratio.Drag((double)(x - Px(8) - Px(5)) / Math.Max(1, ClientSize.Width - Px(16) - Px(10)));
            _glide.Jump(_ratio.Now);      // it follows the mouse
            PerformLayout();
        };
        _split.DoubleClicked += () =>
        {
            PaneView? Viewer() => _l.Wide ? _l : _r.Wide ? _r : null;
            _ratio.DoubleClick(Viewer() is { } v ? v == _l : null, () =>
            {
                if (Viewer() == null) _active.OpenByDivider();
                return Viewer() is { } now ? now == _l : null;
            }, () => Viewer()!.CloseShown());
            Enlarged();
        };
        // A command has shared the width anew: the panel with a view is told whether it is enlarged by it (the other one ignores that).
        void Enlarged() { _l.Reshared(_ratio.Commanded(true)); _r.Reshared(_ratio.Commanded(false)); Reshare(); }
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


    private readonly string? _text;      // the text whose preview is shown at the start (popped in from Twinpad)
    private Updater? _updater;
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e); _active.Focus(); _panels.Shown();
        if (_s.Problem is { } problem) BeginInvoke(() => DarkDialog.Info(this, "Settings", problem));
        if (Environment.GetCommandLineArgs().Contains("--shot")) return;
        Task.Run(Native.LoadForShare);
        if (_text != null) PopIn(_text);
        if (_favorite != null) OpenFavorite(_active, _favorite);
        if (_importFirst) BeginInvoke(() => Import());
        Task.Run(AutoPlay.Offer);
        StartJumpList();
        _updater = new Updater(_s.AutoUpdate);
        _updater.Result += m => _active.ShowMessage(m);
        BeginInvoke(AskRecovered);
    }

    // Old copies of texts that could not be saved (RecoveredTexts). The day is kept first: another window does not ask as well.
    private void AskRecovered()
    {
        try
        {
            _s.Refresh();
            var old = RecoveredTexts.Old(TextEditor.KeepIn, DateTime.Now, _s.RecoveredAsked);
            if (old.Count == 0) return;
            _s.Change(s => s.RecoveredAsked = DateTime.Now);
            var answer = DarkDialog.Ask(this, "Recovered texts", RecoveredTexts.Question(old), "Delete", "Show folder", danger: true);
            if (answer == true && RecoveredTexts.Delete(old) is var left and > 0) _active.ShowMessage($"{left} of the copies could not be deleted");
            else if (answer == false) OpenInExplorer(TextEditor.KeepIn);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }      // (the next start asks)
    }

    // Per-monitor DPI: the system moves/resizes the window; fonts and metrics are rebuilt by the controls, layout here.
    private void ApplyMinSize() => MinimumSize = new Size(Px(360), Px(400));
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ApplyMinSize(); DialogCenter.Install(this); TwinWindows.Mark(Handle, TwinWindows.Main); DeviceNotice.Ask(Handle); }
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        _hint.Visible = false;
        ApplyMinSize();
        PerformLayout();
        Invalidate(true);
    }

    // Preset folders (Home, Downloads, Documents…) already have shortcuts and cannot be favourites.
    // The remembered names, for whatever names files and folders.
    private (List<string> Folders, List<string> Files) NamesUsed() => (NamePatterns.Top(_s.FolderPatterns), NamePatterns.Top(_s.FilePatterns));
    private void NameUsed(string pattern, bool folder) { var now = DateTime.Now; _s.Change(s => NamePatterns.Record(folder ? s.FolderPatterns : s.FilePatterns, pattern, now)); }
    private void NameForgotten(string pattern, bool folder) => _s.Change(s => NamePatterns.Forget(folder ? s.FolderPatterns : s.FilePatterns, pattern));

    private static bool IsPreset(string path)
    {
        return Places.Quick().Any(x => PaneLocation.Same(x.Path, path));
    }

    private void GoFavorite(int n) { if (_saved.FavoriteAt(n) is { } p) OpenFavorite(_active, p); else _active.ShowMessage("No favorite on this key"); }
    private void OpenFavorite(PaneView pane, string path)
    {
        if (_saved.IsFile(path)) pane.OpenTarget(path); else pane.Navigate(path, view: _saved.ViewOf(path));
    }

    // Other windows may have saved places meanwhile.
    protected override void OnActivated(EventArgs e) { base.OnActivated(e); _s.Refresh(); FavoritesChanged(); }

    // A list knows its items by name, and a name may now be another favorite's ("docs (2)" becomes "docs"): the marks go.
    private void FavoritesRenamed()
    {
        foreach (var p in new[] { _l, _r }) if (p.InFavorites) p.ClearSelection();
        FavoritesChanged();
    }

    // Whatever shows the favorites is brought up to date.
    private void FavoritesChanged()
    {
        foreach (var p in new[] { _l, _r }) if (p.InFavorites) p.Refresh2();
        _l.Invalidate(); _r.Invalidate();
        if (_hint.Visible) ShowHint();      // the card lists them too
        ShowJumpList();
    }

    // Folders and files copied, pasted or dropped into the favorites.
    private void AddFavorites(PaneView from, IReadOnlyList<(string Path, bool IsDir)> items)
    {
        var (added, _, why) = _saved.AddAll(items, IsPreset, TempCopies.Default);
        FavoritesChanged();
        from.ShowMessage(why ?? (added == 0 ? "Already in favorites" : added == 1 ? "Favorite added" : $"{added} favorites added"));
    }

    // F4: share the selected items (or the one under the cursor) through the shell's Share command.
    private void ShareSelected() => Share(_active, _active.Targets());
    private void Share(PaneView pane, IEnumerable<Entry> items)
    {
        if (!Native.ShareItems(Handle, items.Select(pane.PathOf).ToList())) pane.ShowMessage("Share is not available: " + Native.LastShareError);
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
        var items = pane.FavoriteAim(); bool folderShown = items.Count == 0;
        if (folderShown) { if (pane.Path.Length == 0) return; items.Add((pane.Path, true)); }
        var offer = _saved.Offer(items, IsPreset, TempCopies.Default);
        if (offer.Remove)
        {
            foreach (var i in items) _saved.Remove(i.Path);
            pane.ShowMessage(items.Count == 1 ? "Removed from favorites" : $"{items.Count} favorites removed");
            FavoritesChanged(); return;
        }
        var add = offer.New;
        if (add.Count == 0) { pane.ShowMessage(offer.Why ?? "Already in favorites"); return; }
        string? name = null;
        if (folderShown && OnlinePath.Is(pane.Path))
        {
            // an online folder has no name worth showing in menus: ask for a friendly one
            name = DarkDialog.Prompt(this, "Favorite", "Name for this favorite:", OnlineServices.Of(pane.Path).DisplayName(pane.Path));
            if (name == null) return;
        }
        int n = _saved.AddAll(add, IsPreset, TempCopies.Default, name?.Trim(), folderShown ? pane.View : PanelView.List).Number;
        pane.ShowMessage(add.Count > 1 ? $"{add.Count} favorites added" : n <= 9 ? $"Favorite added: {Commands.JumpKey(Jump.Favorite, n)}" : "Favorite added");
        FavoritesChanged();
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
        if (WindowState != FormWindowState.Minimized && _ratio.Room(w - 2 * m - gap, Px(LeastPanel)) && !_glide.Moving) _glide.Jump(_ratio.Now);
        int lw = (int)((w - 2 * m - gap) * _glide.Shown);
        bool moved = Place(_l, m, top, lw, ph);
        moved |= Place(_split, m + lw, top, gap, ph);
        moved |= Place(_r, m + lw + gap, top, w - 2 * m - lw - gap, ph);
        // Drawn at once, both panels and what is in them: a paint that waits its turn comes only when the mouse rests, and the panels would trail behind the divider.
        if (moved && Visible) FirstShow.RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, 0x100 | 0x80 /* RDW_UPDATENOW | RDW_ALLCHILDREN */);
        TellWidths();
    }

    private const int LeastPanel = 220;      // (at 96 DPI) the narrow list beside an enlarged view still shows its names

    // The panels have new widths that stay (not those of a glide on its way, nor of a minimized window): a list beside a view may have become narrow or wide.
    private (int Left, int Right) _widths;
    private void TellWidths()
    {
        if (_glide.Moving || WindowState == FormWindowState.Minimized || _widths == (_l.Width, _r.Width)) return;
        _widths = (_l.Width, _r.Width);
        _l.Resized(_ratio.Commanded(true)); _r.Resized(_ratio.Commanded(false));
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
        var unsaved = TextSaves.Shared.Wait(TimeSpan.FromSeconds(20), TextEditor.KeepIn);      // (an upload of the last changes)
        if (unsaved.Length > 0 && e.CloseReason != CloseReason.WindowsShutDown) DarkDialog.Info(this, "Twin", unsaved);
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds; bool max = WindowState == FormWindowState.Maximized;
        _s.Change(s =>
        {
            (s.Left, s.LeftSort, s.LeftDesc) = _l.Saved; (s.Right, s.RightSort, s.RightDesc) = _r.Saved;
            s.ActivePane = _active == _r ? 1 : 0; s.Split = _ratio.Own; s.Maximized = max;
            s.X = b.X; s.Y = b.Y; s.W = b.Width; s.H = b.Height;
        });
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == TwinWindows.Asked && TwinWindows.Read(ref m) is { } text) { if (Enabled) { m.Result = 1; BeginInvoke(() => PopIn(text)); } return; }
        if (m.Msg == TwinWindows.Asked && TwinWindows.Read(ref m, Handed.Favorite) is { } place) { if (Enabled) { m.Result = 1; BeginInvoke(() => GoTo(place)); } return; }
        if (m.Msg == TwinWindows.Asked && TwinWindows.Read(ref m, Handed.Import) != null) { if (Enabled) { m.Result = 1; BeginInvoke(() => Import()); } return; }
        if (MediaCard.Read(m) is { } drives) DrivesChanged(drives.Came, drives.Roots);
        if (DeviceNotice.Read(m) is { } device) BeginInvoke(() => DeviceChanged(device.Came, device.Id));      // (Windows waits for the answer to this message: no COM in it)
        if (ShellMenu.Active && m.Msg is 0x117 or 0x2B or 0x2C or 0x120 && ShellMenu.Handle(ref m)) return;
        if (m.Msg == 0x16 /*WM_ENDSESSION*/ && m.WParam == IntPtr.Zero && _shutdown) StopWaiting();      // the shutdown was called off: Twin stays
        if (_first?.Before(ref m) == true) return;
        base.WndProc(ref m);
        _first?.After(ref m);
    }

    // What a command would find in this panel. items = what a menu is for (else the marked items or the one under the cursor), none = only the place counts, clip = look at the clipboard.
    private Situation At(PaneView pane, IReadOnlyList<Entry>? items = null, bool none = false, bool clip = false)
    {
        static Situation Place(PaneView p, Situation? other = null) => new(p.Where, p.InResults, Array.Empty<Entry>(), null, other, Duplicates: p.InDuplicates);
        var to = pane == _l ? _r : _l;
        var s = Place(pane, _maxPane ? null : Place(to) with { Results = to.TakesNothing }) with { Simplified = _l.Simplified || _r.Simplified };
        return none ? s : s with { Items = items ?? pane.Targets(), Cursor = items != null ? items.FirstOrDefault() : pane.Current is { IsItem: true } c ? c : null, Clipboard = clip && Clip.HasItems, Up = items == null && pane.Current is { IsUp: true } && pane.Targets().Count == 0 };
    }

    // With the F3 view open the list and the view change sides (the panels themselves move, with all they hold); else the two folders do.
    private void SwapPanels()
    {
        if (!_l.Wide && !_r.Wide) { var (a, b) = (_l.Path, _r.Path); _l.Navigate(b); _r.Navigate(a); return; }
        (_l, _r) = (_r, _l);
        _ratio.Swapped(); _glide.Jump(_ratio.Now); PerformLayout();
        _l.Invalidate(); _r.Invalidate();
    }

    // Runs a command on the active panel (its keys and where it is available: Commands.cs).
    private void Do(Cmd c)
    {
        var here = At(_active, clip: c == Cmd.Paste);
        if (c == Cmd.Edit) here = here with { TextShown = _active.ShowsText };
        if (c == Cmd.Paste) here = here with { PathCopied = _files.PathCopied() != null };
        if (Commands.For(c, here) is { Ok: false } no) { _active.ShowMessage(no.Why); return; }
        switch (c)
        {
            case Cmd.Help: ShowHelp(); break;
            case Cmd.Favorites: _active.Navigate(FavoritesFolder.Root); break;
            case Cmd.ToggleFavorite: ToggleFavorite(_active); _active.Invalidate(); break;
            case Cmd.Rename: _active.BeginRename(); break;
            case Cmd.View: _active.ToggleFull(); break;
            case Cmd.NewPad: OpenPad(null); break;
            case Cmd.Share: ShareSelected(); break;
            case Cmd.Copy: _files.CopyMove(false); break;
            case Cmd.Move: _files.CopyMove(true); break;
            case Cmd.New: MakeDir(_active); break;
            case Cmd.NewFile: NewFile(); break;
            case Cmd.Delete: Delete(new(_active, _active.Targets()), false); break;
            case Cmd.DeleteForever: Delete(new(_active, _active.Targets()), true); break;
            case Cmd.Edit: if (!_active.EditText()) EditFile(); break;      // (a text that is shown is edited there)
            case Cmd.Reveal: RevealInExplorer(_active); break;
            case Cmd.Cut: _files.Copy(true); break;
            case Cmd.ClipCopy: _files.Copy(false); break;
            case Cmd.Paste: if (_files.PathCopied() is { } to) _active.Navigate(to.Dir, to.Focus); else _files.Paste(); break;
            case Cmd.Compress: _files.Compress(); break;
            case Cmd.Extract: _files.Extract(false); break;
            case Cmd.SwitchPanel: if (!_active.SwitchView() && !_maxPane) Other.Focus(); break;      // (Tab goes between the F3 view and the list first)
            case Cmd.PlacesLeft: (_maxPane ? _active : _l).AskPlaces(); break;
            case Cmd.PlacesRight: (_maxPane ? _active : _r).AskPlaces(); break;
            case Cmd.Places: _active.AskPlaces(); break;
            case Cmd.ChangeDir: ChangeDir(); break;
            case Cmd.Search: _active.UserSearch(); break;
            case Cmd.MarkCopies: _active.MarkExtraCopies(); break;
            case Cmd.Import: Import(); break;
            case Cmd.History: ShowHistory(); break;
            case Cmd.OpenInExplorer: OpenInExplorer(_active.Path); break;
            case Cmd.Refresh: _active.Reload(); break;
            case Cmd.OpenInOther: Other.Navigate(_active.Path); break;
            case Cmd.LocateRight: LocateInOther(true); break;
            case Cmd.LocateLeft: LocateInOther(false); break;
            case Cmd.SwapPanels: SwapPanels(); break;
            case Cmd.Compare: CompareDirs(); break;
            case Cmd.DirSizes: _active.CalcDirSizes(true); break;
            case Cmd.DirSizesAll: _active.CalcDirSizes(false); break;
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
