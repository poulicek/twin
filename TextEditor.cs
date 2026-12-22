using System.Runtime.InteropServices;

namespace Twin;

// A text file shown and edited: Windows' rich edit box over a TextDocument, so that looking at a file and editing it are the same picture. Plain text is
// plain; Markdown is formatted (TextEditor.Look). It saves on its own, shortly after typing stops, when the focus leaves it and when it is finished with;
// Ctrl+S saves now, Ctrl+Shift+Z goes back to the text as it was opened (Ctrl+Z undoes that too), Esc asks the host to leave. What cannot be edited is shown
// read-only, with the reason. It knows nothing about panels. Tests: tests/TextEditorTests.cs.
internal sealed partial class TextEditor : Control
{
    public static string KeepIn = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Twin", "recovered");

    // Saves under way, by file: a file is not opened again before they end, and Twin waits for them when it closes.
    private static readonly Dictionary<string, (Task<string> Task, TextDocument Doc)> Saving = new(StringComparer.OrdinalIgnoreCase);

    private readonly Box _box = new();
    private readonly System.Windows.Forms.Timer _auto = new();
    private TextDocument? _doc;
    private string _path = "";
    private bool _markdown, _filling, _styling, _loading, _wantEnd;

    public event Action? StatusChanged;
    public event Action? Done;                          // Esc
    public string Status { get; private set; } = "";
    public bool Changed => _doc?.Changed == true;       // there is something to discard
    internal RichTextBox Input => _box;
    internal bool PlainText => (_box.TextMode & 1) != 0;

    public TextEditor()
    {
        _box.TextChanged += (_, _) => Typed();
        _box.SelectionChanged += (_, _) => { if (_markdown && !_styling && !_filling && _box.Focused && CursorLine() != _revealed) Restyle(); };
        _box.GotFocus += (_, _) => Restyle();
        _box.LostFocus += (_, _) => { Restyle(); _ = Save(); };
        _auto.Tick += (_, _) => _ = Save();
        Controls.Add(_box);
        Theme.Changed += Colors;
    }

    protected override void Dispose(bool disposing) { if (disposing) { Theme.Changed -= Colors; _auto.Dispose(); } base.Dispose(disposing); }

    private int CursorLine() { int n = 0, at = _box.SelectionStart; var t = _box.Text; for (int i = 0; i < at && i < t.Length; i++) if (t[i] == '\n') n++; return n; }

    // Shows the file from its top. The task ends when it is there.
    public async Task Open(string path)
    {
        _ = Finish();
        _path = path; _markdown = TextFile.IsMarkdown(path); _loading = true;
        Fill(""); _box.ReadOnly = true; Say("Opening…");
        var before = Pending(path);
        var (doc, why, shown) = await Task.Run(async () =>
        {
            await before;
            var (doc, why) = TextDocument.Open(TextStores.For(path));
            if (doc != null) return (doc, "", doc.OriginalText);
            var file = TextFile.Load(path);      // (not edited here: its beginning is shown)
            return (doc, file.Note.Length > 0 ? file.Note : why + (file.Cut ? " · the beginning only" : ""), file.Text.Replace("\r\n", "\n").Replace('\r', '\n'));
        });
        if (_path != path || IsDisposed) return;      // (another one was asked for meanwhile)
        _loading = false;
        Fill(shown);
        if (doc != null && _box.Text != doc.OriginalText) { doc = null; why = "It cannot be shown exactly: not edited"; }      // (what the box would change is not saved over)
        _doc = doc; _box.ReadOnly = doc == null;
        Restyle(true);
        if (_wantEnd) ToEnd();
        _wantEnd = false;
        var lines = shown.Length == 0 ? 0 : shown.TrimEnd('\n').Split('\n').Length;
        Say(doc == null ? why : lines == 0 ? "Empty file" : lines == 1 ? "1 line" : $"{lines} lines");
    }

    // The file may have changed on the disk: unchanged text of another version is read again.
    public async Task Recheck()
    {
        var doc = _doc; var path = _path;
        if (_loading || path.Length == 0 || doc is { Unsaved: true }) return;
        if (doc == null || await Task.Run(doc.Stale)) if (_path == path && doc is not { Unsaved: true }) await Open(path);
    }

    private void Fill(string text)
    {
        _filling = true;
        _box.Prepare(_markdown, Four());
        _box.Text = text; _box.Select(0, 0); _box.ClearUndo();
        _looks = new(); _revealed = -1;
        _filling = false;
    }

    // Takes the keys, the cursor behind the last character (Tab); a click puts it where it was clicked by itself.
    public void Activate()
    {
        _box.Focus();
        if (_loading) _wantEnd = true; else ToEnd();
    }

    public void ToEnd()
    {
        _box.Select(_box.TextLength, 0);
        Scroll(7 /* SB_BOTTOM */);
    }

    public void Page(int by) => Scroll(by < 0 ? 2 /* SB_PAGEUP */ : 3);
    public void ScrollToEnd(bool end) => Scroll(end ? 7 : 6 /* SB_TOP */);
    private void Scroll(int how) => SendMessage(_box.Handle, 0x115 /* WM_VSCROLL */, how, null);

    // Four characters of the fixed-width font: a tab.
    private double Four() => TextRenderer.MeasureText(new string('0', 40), Mono(), Size.Empty, TextFormatFlags.NoPadding).Width / 10.0;

    private void Typed()
    {
        if (_filling || _styling || _doc == null) return;
        if (_box.Text == _doc.Text) return;      // (a new font or colour is no typing)
        _doc.Edit(_box.Text);
        Restyle();
        _auto.Stop(); _auto.Interval = OnlinePath.Is(_path) ? 2000 : 700; _auto.Start();      // (every save online is an upload)
        Say("Not saved yet");
    }

    // Saves now, in the background. Completes when the status says how it went.
    public async Task Save()
    {
        _auto.Stop();
        if (_doc is not { } doc || !doc.Unsaved) return;
        Say("Saving…");
        var saved = default(Saved);
        var task = Pending(_path).ContinueWith(_ => { saved = doc.Save(); return ""; }, TaskScheduler.Default);
        Saving[_path] = (task, doc);
        await task;
        if (doc != _doc) return;
        Say(saved.Result is SaveResult.Saved or SaveResult.Unchanged ? doc.Unsaved ? "Not saved yet" : "Saved" : "Not saved: " + saved.Problem);
    }

    // The text as it was when opened; one step that Ctrl+Z takes back.
    public void Discard()
    {
        if (_doc == null) return;
        _box.SelectAll();
        _box.Replace(_doc.OriginalText);
        ToEnd();
        _ = Save();
    }

    // Done with the file: the last save goes on in the background; its result is "" or what has to be told.
    public Task<string> Finish()
    {
        _auto.Stop();
        var doc = _doc; var path = _path;
        _doc = null; _path = ""; _loading = _wantEnd = false;
        if (doc == null) return Task.FromResult("");
        var name = Name(path);
        var task = Pending(path).ContinueWith(_ => doc.Finish(name, KeepIn), TaskScheduler.Default);
        Saving[path] = (task, doc);
        return task;
    }

    private static string Name(string path) => OnlinePath.Is(path) ? OnlinePath.Leaf(path) : Path.GetFileName(path);
    private static Task<string> Pending(string path) => Saving.TryGetValue(path, out var t) ? t.Task : Task.FromResult("");

    // Waits for the saves under way (Twin is closing); of those that do not end in time a copy of the text is kept. Returns what has to be told.
    public static string Wait(TimeSpan limit)
    {
        Task.WaitAll(Saving.Values.Select(s => (Task)s.Task).ToArray(), limit);
        return string.Join("\n", Saving.Select(s => s.Value.Task.IsCompletedSuccessfully ? s.Value.Task.Result
            : $"{Name(s.Key)} not saved in time. Your text is in {s.Value.Doc.KeepCopy(Name(s.Key), KeepIn)}").Where(t => t.Length > 0));
    }

    private void Say(string status) { Status = status; StatusChanged?.Invoke(); }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape: Done?.Invoke(); return true;
            case Keys.Control | Keys.S: _ = Save(); return true;
            case Keys.Control | Keys.Shift | Keys.Z: Discard(); return true;
            // text is pasted as text, never with a look of its own
            case Keys.Control | Keys.V: case Keys.Shift | Keys.Insert: if (!_box.ReadOnly && Clipboard.ContainsText()) _box.Replace(Clipboard.GetText().Replace("\r\n", "\n")); return true;
            // the box's own keys for a look of the text: the look is the file's
            case Keys.Control | Keys.B: case Keys.Control | Keys.I: case Keys.Control | Keys.U: case Keys.Control | Keys.E: case Keys.Control | Keys.L: case Keys.Control | Keys.R: case Keys.Control | Keys.J:
            case Keys.Control | Keys.D1: case Keys.Control | Keys.D2: case Keys.Control | Keys.D5: case Keys.Control | Keys.Shift | Keys.L: case Keys.Control | Keys.Shift | Keys.A: case Keys.Control | Keys.Shift | Keys.V: return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ---- look ----
    private int Px(float v) => (int)Math.Round(v * DeviceDpi / 96f);
    private Font Mono() => new("Consolas", 13f * DeviceDpi / 96f, GraphicsUnit.Pixel);

    private void Colors()
    {
        var p = Theme.P;
        BackColor = _box.BackColor = p.Back;
        if (_box.IsHandleCreated) _box.Theme();
        if (_markdown) Restyle(true); else _box.ForeColor = p.Text;
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Colors(); }
    protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); _box.Bounds = new Rectangle(Px(8), Px(4), Math.Max(0, Width - Px(8)), Math.Max(0, Height - Px(8))); }

    private sealed partial class Box : RichTextBox
    {
        public Box() { BorderStyle = BorderStyle.None; AcceptsTab = true; DetectUrls = false; HideSelection = false; ScrollBars = RichTextBoxScrollBars.Vertical; MaxLength = int.MaxValue; }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme(); }

        // Empties the box for a text: tab stops, then the mode, with many steps of undo. The stops can be set only while it is not plain, the mode only
        // while it is empty and has nothing to undo. Markdown needs a look per character, plain text must have none.
        public void Prepare(bool rich, double tab)
        {
            Text = ""; ClearUndo();
            SendMessage(Handle, 0x459 /* EM_SETTEXTMODE */, 2 | 8 /* rich, many steps of undo */, null);
            Font = rich ? new Font(Ui.Text, 13f * DeviceDpi / 96f, GraphicsUnit.Pixel) : new Font("Consolas", 13f * DeviceDpi / 96f, GraphicsUnit.Pixel);
            ForeColor = Twin.Theme.P.Text;
            SelectionBullet = false; SelectionIndent = 0;
            SelectionTabs = Enumerable.Range(1, 32).Select(i => (int)Math.Round(i * tab)).ToArray();
            ClearUndo();
            if (!rich) SendMessage(Handle, 0x459, 1 | 8 /* plain */, null);
        }
        public int TextMode => (int)SendMessageValue(Handle, 0x45A /* EM_GETTEXTMODE */, 0, 0);

        // The selection replaced, as one step that can be undone.
        public void Replace(string text) => SendMessage(Handle, 0xC2 /* EM_REPLACESEL */, 1, text);

        public void Theme() => SetWindowTheme(Handle, Twin.Theme.Dark ? "DarkMode_Explorer" : "Explorer", null);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr h, int msg, nint w, string? l);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessageValue(IntPtr h, int msg, nint w, nint l);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(IntPtr h, string? app, string? ids);
}
