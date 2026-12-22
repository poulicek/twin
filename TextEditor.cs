using System.Runtime.InteropServices;

namespace Twin;

// A text file edited: Windows' rich edit box in plain text mode (many steps of undo) over a TextDocument. It saves on its own, shortly after typing stops,
// when the focus leaves it and when it is finished with; Ctrl+S saves now, Ctrl+Shift+Z goes back to the text as it was opened (Ctrl+Z undoes that too),
// Esc asks the host to leave. Like TextView it knows nothing about panels. Tests: tests/TextEditorTests.cs.
internal sealed class TextEditor : Control
{
    public static string KeepIn = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Twin", "recovered");

    // Saves under way, by file: a file is not opened again before they end, and Twin waits for them when it closes.
    private static readonly Dictionary<string, (Task<string> Task, TextDocument Doc)> Saving = new(StringComparer.OrdinalIgnoreCase);

    private readonly Box _box = new();
    private readonly System.Windows.Forms.Timer _auto = new();
    private TextDocument? _doc;
    private string _path = "";
    private bool _filling;

    public event Action? StatusChanged;
    public event Action? Done;                          // Esc
    public string Status { get; private set; } = "";
    public bool Changed => _doc?.Changed == true;       // there is something to discard
    internal RichTextBox Input => _box;
    internal bool PlainText => (_box.TextMode & 1) != 0;

    public TextEditor()
    {
        _box.TextChanged += (_, _) => Typed();
        _box.LostFocus += (_, _) => Save();
        _auto.Tick += (_, _) => Save();
        Controls.Add(_box);
        Theme.Changed += Colors;
    }

    protected override void Dispose(bool disposing) { if (disposing) { Theme.Changed -= Colors; _auto.Dispose(); } base.Dispose(disposing); }

    // "" = the file is being edited, else why it is not.
    public async Task<string> Open(string path)
    {
        _ = Finish();
        _path = path; Colors();
        Fill(""); _box.ReadOnly = true; Say("Opening…");
        var before = Pending(path);
        var (doc, why) = await Task.Run(async () => { await before; return TextDocument.Open(TextStores.For(path)); });
        if (_path != path || IsDisposed) return "";      // (another one was asked for meanwhile)
        if (doc == null) return why;
        Fill(doc.OriginalText);
        if (_box.Text != doc.OriginalText) return "It cannot be shown exactly: not edited";      // (what the box would change is not saved over)
        _doc = doc; _box.ReadOnly = false;
        ToEnd();
        Say("Saves as you type");
        return "";
    }

    private void Fill(string text)
    {
        _filling = true;
        _box.Prepare(Four());
        _box.Text = text; _box.Select(0, 0); _box.ClearUndo();
        _filling = false;
    }

    // The cursor behind the last character, scrolled there.
    public void ToEnd()
    {
        _box.Select(_box.TextLength, 0);
        SendMessage(_box.Handle, 0x115 /* WM_VSCROLL */, 7 /* SB_BOTTOM */, null);
    }

    // Four characters of the box's font: a tab, as wide as in the view.
    private double Four() => TextRenderer.MeasureText(new string('0', 40), _box.Font, Size.Empty, TextFormatFlags.NoPadding).Width / 10.0;

    private void Typed()
    {
        if (_filling || _doc == null || _box.Text == _doc.Text) return;      // (a new font or colour is no typing)
        _doc.Edit(_box.Text);
        _auto.Stop(); _auto.Interval = OnlinePath.Is(_path) ? 2000 : 700; _auto.Start();      // (every save online is an upload)
        Say("Not saved yet");
    }

    // Saves now, in the background. Completes when the status says how it went.
    public async Task Save()
    {
        _auto.Stop();
        if (_doc is not { } doc || !doc.Unsaved) return;
        Say("Saving…");
        var name = Name(_path);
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
        SendMessage(_box.Handle, 0xC2 /* EM_REPLACESEL */, 1 /* can be undone */, _doc.OriginalText);
        ToEnd();
        _ = Save();
    }

    // Done with the file: the last save goes on in the background; its result is "" or what has to be told.
    public Task<string> Finish()
    {
        _auto.Stop();
        var doc = _doc; var path = _path;
        _doc = null; _path = "";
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
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ---- look ----
    private int Px(float v) => (int)Math.Round(v * DeviceDpi / 96f);
    private void Colors()
    {
        var p = Theme.P;
        BackColor = _box.BackColor = p.Back; _box.ForeColor = p.Text;
        _box.Font = new Font("Consolas", 13f * DeviceDpi / 96f, GraphicsUnit.Pixel);
        if (_box.IsHandleCreated) _box.Theme();
    }

    protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); _box.Bounds = new Rectangle(Px(8) - 1, Px(4), Math.Max(0, Width - Px(8) + 1), Math.Max(0, Height - Px(8))); }      // (the box sits where the view draws its first character)
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); _box.Focus(); }

    private sealed class Box : RichTextBox
    {
        public Box() { BorderStyle = BorderStyle.None; AcceptsTab = true; DetectUrls = false; HideSelection = false; ScrollBars = RichTextBoxScrollBars.Vertical; MaxLength = int.MaxValue; }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme(); }

        // Empties the box for a text: tab stops, then plain text with many steps of undo. The stops can be set only while it is not plain, the mode only
        // while it is empty and has nothing to undo.
        public void Prepare(double tab)
        {
            Text = ""; ClearUndo();
            SendMessage(Handle, 0x459 /* EM_SETTEXTMODE */, 2 | 8 /* rich, many steps of undo */, null);
            SelectionTabs = Enumerable.Range(1, 32).Select(i => (int)Math.Round(i * tab)).ToArray();
            ClearUndo();
            SendMessage(Handle, 0x459, 1 | 8 /* plain */, null);
        }
        public int TextMode => (int)SendMessageValue(Handle, 0x45A /* EM_GETTEXTMODE */, 0, 0);

        public void Theme() => SetWindowTheme(Handle, Twin.Theme.Dark ? "DarkMode_Explorer" : "Explorer", null);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr h, int msg, nint w, string? l);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessageValue(IntPtr h, int msg, nint w, nint l);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(IntPtr h, string? app, string? ids);
}
