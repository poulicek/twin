namespace Twin;

// Twinpad: the text editor (TextEditor) in a window and process of its own, for a text popped out of Twin, a file opened by Windows or a new text. A file saves itself as in Twin; a new
// text has no name until the user saves it, and closing asks about it. Popped in, a file goes on in Twin's preview and the window closes. What it draws: PadForm.Paint, its start: PadForm.Start, the day the file was made: PadForm.Created, as a sticky note: PadForm.Note.
// Command line: PadStart, the way to the other windows: TwinWindows. Tests: tests/PadFormTests.cs.
internal sealed partial class PadForm : ThemedForm
{
    private readonly Settings _s;
    private readonly TextEditor _editor = new() { AlwaysEdits = true };
    private readonly string? _first;
    private bool _busy;           // popping in, or closing

    internal TextEditor Editor => _editor;

    public PadForm(string? file, Settings settings) : this(file, () => settings) { }

    private PadForm(string? file, Func<Settings> settings, Task<TextEditor.Contents>? ahead = null)
    {
        (_first, _ahead) = (file, ahead);
        _show = new(this, Ground, _editor.Seen);
        _s = settings();      // (last of what is waited for)
        MainWindow = true;
        Theme.Mode = _s.Theme;
        Theme.Init(SynchronizationContext.Current);
        OnlineTransport.Config = _s;
        TextEditor.CheckSpelling = _s.CheckSpelling;
        TextEditor.SpellingSwitched += () => _s.Change(s => s.CheckSpelling = TextEditor.CheckSpelling);
        if (!_s.KeepFile) PadRegister.OwnButton();      // (a test leaves Windows alone)
        using (var icon = typeof(PadForm).Assembly.GetManifestResourceStream("pad.ico")!) Icon = new Icon(icon);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.P.Back;
        KeepPlace();

        _editor.MadeOn = () => DayShown;
        _editor.StatusChanged += Refit;
        _editor.Converted += (_, _) => Named();
        _editor.SaveAsked += () => _ = Save();
        _editor.PopAsked += () => _ = PopIn();
        _editor.LinkOpened += OpenLink;
        _editor.EditAsked += () => AsNote(false);
        _editor.Lost += problem => DarkDialog.Info(this, "Twinpad", problem);
        _editor.NotSeenYet();
        Controls.Add(_editor);
        StyleTips();
        Named();
    }

    // Where the last one was closed, a step further when another one stands there.
    private void KeepPlace()
    {
        var want = new Rectangle(_s.PadX, _s.PadY, _s.PadW, _s.PadH);
        if (_s.PadX != int.MinValue && Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(want)))
        {
            StartPosition = FormStartPosition.Manual;
            for (int i = 0; i < 10 && TwinWindows.PadAt(want.Location); i++) want.Offset(Px(28), Px(28));
            Bounds = want;
        }
        else { StartPosition = FormStartPosition.CenterScreen; Size = new(Px(_s.PadW), Px(_s.PadH)); }
        if (_s.PadMaximized) WindowState = FormWindowState.Maximized;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!_s.KeepFile) PadRegister.OnWindow(Handle);      // (a test leaves Windows alone)
        MinimumSize = PadLeast;
        DialogCenter.Install(this);
        TwinWindows.Mark(Handle, TwinWindows.Pad);
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        if (_note) Invalidate();
        if (!_open) return;      // (all has just been read)
        _s.Refresh();
        if (_editor.CanEdit && !OnlinePath.Is(_editor.FilePath)) _ = _editor.Recheck();      // (it may have been changed elsewhere)
    }

    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (_note) Invalidate(); }

    // To be edited at once.
    internal async Task Open(string path, Task<TextEditor.Contents>? ahead = null)
    {
        var opening = _editor.Open(path, ahead);
        if (_open && !_note) _editor.BeginEdit();      // (else it takes the keys when the window shows)
        Named();
        await opening;
        Refit();
    }

    // The window is called by its file.
    private void Named()
    {
        var path = _editor.FilePath;
        ReadMade(path);
        Text = TestBuild.Title(Called, TestBuild.Name, "Twinpad");
        Refit();
    }

    private string Called => _editor.FilePath is { Length: > 0 } path ? OnlinePath.Is(path) ? OnlinePath.Leaf(path) : Path.GetFileName(path) : "New text";
    private bool Blank => _editor.Untitled && !_editor.HasUnsaved;

    // ---- what the buttons, the menu and the keys do ----
    private void New() => Try(() => TwinWindows.OpenPad(null));

    private void AskOpen()
    {
        var types = string.Join(";", TextFile.Endings.Select(e => "*" + e));
        using var d = new OpenFileDialog { Title = "Open", Filter = $"Text and Markdown files|{types}|All files|*.*" };
        if (Folder is { } dir) d.InitialDirectory = dir;
        if (d.ShowDialog(this) != DialogResult.OK) return;
        OpenFile(d.FileName);
    }

    // An empty new text makes room for it.
    internal void OpenFile(string path) => Try(() => TwinWindows.OpenPad(path, Blank ? at => _ = Open(at) : null));

    private string? Folder => _editor.FilePath is { Length: > 0 } path && !OnlinePath.Is(path) ? Path.GetDirectoryName(path) : null;

    // Where to? null = not at all. (Replaceable: tests.)
    internal Func<string, string?>? AskWhere;

    private string? Where(string name)
    {
        if (AskWhere != null) return AskWhere(name);
        bool markdown = !TextFile.IsPlain(name);
        using var d = new SaveFileDialog
        {
            Title = "Save as", Filter = "Text file (*.txt)|*.txt|Markdown file (*.md)|*.md|All files|*.*", FilterIndex = markdown ? 2 : 1,
            DefaultExt = markdown ? "md" : "txt", AddExtension = true, OverwritePrompt = true, FileName = name,
        };
        if (Folder is { } dir) d.InitialDirectory = dir;
        return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null;
    }

    // Ctrl+S: a new text gets its name now. False = it is not saved.
    internal async Task<bool> Save()
    {
        if (_editor.Untitled) return await SaveAs();
        await _editor.Save();
        return !_editor.HasUnsaved;
    }

    internal async Task<bool> SaveAs()
    {
        if (!_editor.CanEdit || Where(_editor.Untitled ? PadStart.Suggest(_editor.AllText) : Called) is not { } path) return false;
        var day = _editor.Untitled ? _day : null;
        bool saved = await _editor.SaveAs(path);
        if (saved && day is { } made) await SetMade(path, made);
        if (IsDisposed) return saved;
        Named();
        if (!saved) DarkDialog.Info(this, "Twinpad", _editor.Status);
        return saved;
    }

    // Into Twin's preview. A new text has to be saved first.
    internal async Task PopIn()
    {
        if (_busy || _editor.FilePath.Length == 0) { if (_editor.Untitled) Tell("Save the text first, then it can go into Twin"); return; }
        _busy = true;
        try
        {
            await _editor.Save();
            if (_editor.HasUnsaved) { DarkDialog.Info(this, "Twinpad", _editor.Status); return; }
            var path = _editor.FilePath;
            TwinWindows.ShowInTwin(path);
            Close();
        }
        catch (Exception ex) { DarkDialog.Info(this, "Twinpad", ex.Message); }
        finally { _busy = false; }
    }

    private void Try(Action what) { try { what(); } catch (Exception ex) { DarkDialog.Info(this, "Twinpad", ex.Message); } }

    private void MakeEditor()
    {
        if (DarkDialog.Confirm(this, "Make Twinpad the default", "Twinpad is added to Start and to the programs Windows offers for .txt and .md files.\n\nWindows then opens its settings, where you choose it as the default for each of them.", "Continue")) Try(PadRegister.MakeEditor);
    }

    private void OpenLink(LinkKind kind, string target) => Try(() =>
    {
        if (PaneView.OpenAddress(this, kind, target)) return;
        if (OnlinePath.Is(target)) { Tell("A file of an online drive: open the link in Twin"); return; }
        if (!File.Exists(target) && !Directory.Exists(target)) { Tell("Not found: " + target); return; }
        if (PaneView.MayRun(this, target)) Native.Open(target, Path.GetDirectoryName(target));
    });

    // The header's only button. button, below: where the calendar opens.
    private void ShowMenu(int button, Point below)
    {
        using var m = new NativeMenu();
        m.Add("New\tCtrl+N", New);
        m.Add("Open…\tCtrl+O", AskOpen);
        m.Add("Save\tCtrl+S", () => _ = Save(), _editor.CanEdit);
        m.Add("Save as…\tCtrl+Shift+S", () => _ = SaveAs(), _editor.CanEdit);
        m.Add("Save as PDF…", () => _ = _editor.SavePdf(), _editor.CanSavePdf);
        m.AddSeparator();
        m.Add("Find\tCtrl+F", _editor.ToggleFind, isChecked: _editor.Finds);
        if (_editor.TagNames.Count > 0) _editor.FillTagMenu(m.AddSubmenu("Filter by tags"));
        if (DayShown is { } made) m.Add($"Created {made:d}…", () => PickDay(button, below), DaySets);
        m.AddSeparator();
        m.Add($"Show in Twin\t{Commands.Text(TextEditor.PopKey)}", () => _ = PopIn(), _editor.FilePath.Length > 0);
        m.Add("Show as sticky note\tCtrl+T", () => AsNote(true));
        m.AddSeparator();
        m.Add("Make Twinpad the default for .txt and .md…", MakeEditor, PadRegister.Offered);
        m.Show(Handle, below);
    }

    // (the editor takes its own keys first)
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.N: New(); return true;
            case Keys.Control | Keys.O: AskOpen(); return true;
            case Keys.Control | Keys.S: _ = Save(); return true;
            case Keys.Control | Keys.Shift | Keys.S: _ = SaveAs(); return true;
            case Keys.Control | Keys.W: Close(); return true;
            case NoteKey: AsNote(!_note); return true;
            case Keys.Up or Keys.Down when !_editor.Edits && !_editor.Finds: _editor.Wheel(keyData == Keys.Up ? 120 : -120); return true;      // (only read: there is no list to walk)
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // Another window asks for a file: this one has it.
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == TwinWindows.Asked && TwinWindows.Read(ref m) is { } path) { m.Result = !_busy && path.Equals(_editor.FilePath, StringComparison.OrdinalIgnoreCase) ? 1 : 0; return; }
        if (_show?.Before(ref m) == true) return;
        if (NoteFrame(ref m)) return;
        if (_show != null && !_note && Levels.Sideways(this, ref m)) { Invalidate(); return; }
        base.WndProc(ref m);
        _show?.After(ref m);
        if (m.Msg == 0x47 /* WM_WINDOWPOSCHANGED */ && _open && !_turning && OnTop != _onTop) BeginInvoke(FollowPin);
    }

    // ---- closing ----
    // true = save, false = do not, null = stay. (Replaceable: tests.)
    internal Func<bool?>? AskSave;
    private bool _leave;      // the user does not want the new text

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.WindowsShutDown) _editor.KeepUntitled();
        else if (_editor.Untitled && _editor.HasUnsaved && !_leave)
        {
            e.Cancel = true;
            var answer = AskSave != null ? AskSave() : DarkDialog.Ask(this, "Twinpad", "Save this new text?", "Save", "Don't save", false);
            if (answer == false) { _leave = true; BeginInvoke(Close); }
            else if (answer == true) SaveAndClose();
            return;
        }
        base.OnFormClosing(e);
        if (e.Cancel) return;
        _busy = true;
        _ = _editor.Finish();
        var unsaved = TextSaves.Shared.Wait(TimeSpan.FromSeconds(20), TextEditor.KeepIn);      // (an upload of the last changes)
        if (unsaved.Length > 0 && e.CloseReason != CloseReason.WindowsShutDown) DarkDialog.Info(this, "Twinpad", unsaved);
        if (_note) KeepNoteSize();
        var b = _note ? PadBounds() : WindowState == FormWindowState.Normal ? Bounds : RestoreBounds; bool max = _note ? _before.Maximized : WindowState == FormWindowState.Maximized;
        _s.Change(s => (s.PadX, s.PadY, s.PadW, s.PadH, s.PadMaximized) = (b.X, b.Y, b.Width, b.Height, max));
    }

    private async void SaveAndClose() { if (await SaveAs() && !IsDisposed) Close(); }
}
