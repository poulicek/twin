using System.Runtime.InteropServices;

namespace Twin;

// A text file shown and edited: Windows' rich edit box over a TextDocument, so that looking at a file and editing it are the same picture. Text
// files, Markdown files and books are all formatted as Markdown (TextFile.Offers, TextEditor.Look). It saves on its own, shortly after typing stops, when the focus leaves it and when it is finished with;
// Ctrl+S saves now, Ctrl+Shift+Z goes back to the text as it was opened (Ctrl+Z undoes that too). It is read until F2 or the host's button makes it editable, Esc ends that
// (TextEditor.Reading). Keys and menu: TextEditor.Commands (find and replace: TextEditor.Find and TextEditor.Hits, the bar over a selection: TextEditor.Toolbar, the emoji for items: TextEditor.EmojiMenu, the scroll bar: TextEditor.Scroll, the drawn lines: TextEditor.Lines, the marks of changed lines: TextEditor.Changes, the size of the text: TextEditor.Zoom, links: TextEditor.Links, dates: TextEditor.Dates, tasks: TextEditor.Tasks, folding seen to move: TextEditor.Glide, their thumbnails: TextEditor.Thumbs, what is pasted: TextEditor.Attach, a text without a name: TextEditor.Untitled). What cannot be edited is shown read-only, with the reason. It knows nothing about panels.
// Tests: tests/TextEditorTests.cs.
internal sealed partial class TextEditor : Control
{
    public static string KeepIn = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Twin", "recovered");

    private static readonly TextSaves Saves = TextSaves.Shared;

    private readonly Box _box = new();
    private readonly System.Windows.Forms.Timer _auto = new();
    private TextDocument? _doc;
    private Dictionary<string, List<string>> _tables = new();      // each table as shown -> as the file had it
    private string _seen = "";                              // the box's text as it was last taken over
    private string _path = "";
    private TextDraft? _draft;                              // the text shown has no file yet
    private bool _loading, _wantEnd, _wentLeft, _keyed, _undoing;
    private int _at;                          // where the cursor was
    private int _load;                        // counts the files asked for: a late one is dropped

    public event Action? StatusChanged;
    public event Action<string>? Lost;                  // what has to be told: of the file that was left (where its text was kept), of files not attached
    public string Status { get; private set; } = "";      // what is going on with the file ("" = nothing to say)
    // For the host's foot: the status and how long the text is.
    public string StatusLine => string.Join("  ·  ", new[] { Status, Length() }.Where(s => s.Length > 0));
    public bool Changed => _doc?.Changed == true;       // since it was opened
    public bool CanDiscard => !_onlyRead && !_new && _doc?.CanDiscard == true;
    internal RichTextBox Input => _box;
    internal void Wheel(int delta) => _box.Wheel(delta);

    public TextEditor()
    {
        (_views, _missing, _pluses, _ruled) = (new(_box), new(_box), new(_box), new(_box));
        _box.TextChanged += (_, _) => Typed();
        _box.SelectionChanged += (_, _) => CursorMoved();
        _box.MouseMove += (_, e) => { if (e.Button == MouseButtons.Left) DragParagraphsTo(e.Y + _box.Top); };
        _box.MouseUp += (_, _) => EndParagraphDrag();
        _box.Released += () => { EndParagraphDrag(); CursorMoved(); SuggestClicked(); Light(); DropItem(); MenuByClick(); OpenByClick(); DateByClick(); };
        _box.MovedHeld += DragItemTo;
        _box.MouseCaptureChanged += (_, _) => { if (_drag != null) BeginInvoke(() => { if (!_box.Capture) CancelItemDrag(); }); };      // (taken away, not let go)
        _box.MovingItem = () => _drag != null;
        _box.Pressed = Pressed;
        _box.Dragged = () => DraggingParagraphs;
        _box.CursorAt = CursorAt;
        _pictures.Loaded += ThumbsLoaded;
        _box.MenuAsked += ShowMenu;
        _box.Zooming += ZoomWheel;
        _box.EmojiSeen = EmojiSeen;
        _box.PillsSeen = TagPills;
        _box.MouseMove += (_, e) => Hover(e.Location);
        _box.MouseLeave += (_, _) => Hover();      // (onto the button over an item's mark it stays the same line)
        _box.Scrolled += () => { SuggestScrolled(); MoveThumb(); MoveChanges(); if (_hover >= 0) Hovers(_box.PointToClient(MousePosition)); PlaceRules(); if (_bar is { Visible: true }) UpdateBar(); else UpdateEmojiButton(); SpellSeen(); LightSeen(); };
        _look.Tick += (_, _) => Spell();
        SpellingChanged += Spell;
        DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw, true);
        _box.GotFocus += (_, _) => { Restyle(); _worked = Edits; Spell(); UpdateBar(); LookAgain(); StatusChanged?.Invoke(); };      // (the panel's frame shows who has the keys)
        _box.MouseDown += (_, _) => { _keyed = _wentLeft = false; _clicked = true; };
        // typing over a selection in a table: its words go, then the letter comes
        _box.KeyPress += (_, e) =>
        {
            if (!char.IsControl(e.KeyChar) && _box.SelectionLength > 0 && !_box.ReadOnly && SeenSelection() is var (from, length) && !Allowed(from, length, e.KeyChar.ToString())) e.Handled = true;
            else if (!char.IsControl(e.KeyChar) && !ClearCells()) TypeOver();
            if (e.KeyChar == ' ') BeginInvoke(NestList);      // (once the space is in)
        };
        _box.LostFocus += (_, _) => { if (_finds) BeginInvoke(() => Restyle()); else Restyle(); UpdateBar(); CloseSuggestions(); _ = Save(); StatusChanged?.Invoke(); };
        _auto.Tick += (_, _) => _ = Save();
        Controls.Add(_box);
        Theme.Changed += Colors;
    }

    protected override void Dispose(bool disposing) { if (disposing) { Theme.Changed -= Colors; SpellingChanged -= Spell; _pictures.Loaded -= ThumbsLoaded; _pictures.OnScreen(this, []); _linkedFiles?.Forget(); StopScroll(); CancelItemDrag(); StopGlide(); _auto.Dispose(); _look.Dispose(); } base.Dispose(disposing); }

    // The cursor is kept out of the unseen beginning of a list item, and its line shows its marks. Not while the mouse button is held: that would
    // break what is being selected.
    private void CursorMoved()
    {
        if (_styling || _filling || _making) return;
        SuggestMoved();
        if (Box.Held) { _bar?.Hide(); return; }
        if (_box.SelectionLength == 0)
        {
            int at = _box.SelectionStart, to = MarkdownKeys.Place(_box.Text, Lines(), at, _keyed ? _at : -1, _wentLeft);
            if (_undoing) ShowPlace(to); else to = OutOfHidden(to, _keyed && to > _at);
            if (to != at) { _box.Select(to, 0); return; }
            _at = at;
        }
        if (!_making && (_box.SelectionStart != _markClicked || _box.SelectionLength > 0)) _markClicked = -1;
        Restyle();
        SpellMoved();
        UpdateBar();
        CountHits();
    }

    private (string? Text, string Said) _length;

    private string Length()
    {
        if (_doc is not { } doc || _loading) return "";
        if (doc.Text.Length == 0) return _new ? "" : "Empty file";
        if (!ReferenceEquals(_length.Text, doc.Text)) _length = (doc.Text, TextLength.Say(doc.Text));
        return _length.Said;
    }

    // What a file holds: a document to edit, or the text to show and why it is not edited. Blocks.
    internal sealed record Contents(TextDocument? Doc, string Why, string Text);
    internal static Contents ContentsOf(string path)
    {
        if (EpubText.Is(path))
        {
            var read = EpubText.Load(path);
            return new(null, read.Note.Length > 0 ? read.Note : "Book, read-only" + (read.Cut ? " · the beginning only" : ""), read.Text);
        }
        var (doc, why) = ArchivePreview.Is(path) ? (null, "In an archive, read-only") : TextDocument.Open(TextStores.For(path));
        if (doc != null) return new(doc, "", doc.OriginalText);
        var file = TextFile.Load(path);      // (not edited here: its beginning is shown)
        return new(null, file.Note.Length > 0 ? file.Note : why + (file.Cut ? " · the beginning only" : ""), file.Text.Replace("\r\n", "\n").Replace('\r', '\n'));
    }

    // Shows the file from its top. The task ends when it is there. `ahead`: read already (start-up); when that is done,
    // the text is there when this returns.
    public async Task Open(string path, Task<Contents>? ahead = null)
    {
        bool other = path != _path || _draft != null;      // (a file can have the name a new text stands under)
        if (other)
        {
            CloseFind();
            if (_edits) { _edits = false; EditingEnded?.Invoke(); }
        }      // (read again, the same file keeps it)
        _edits |= AlwaysEdits && !_onlyRead;
        Tell(Finish());
        var view = other ? new() : _view;
        _view = new();
        int load = ++_load;
        _path = path; _loading = true;
        ForgetThumbs();
        UpdateTags();
        if (ahead is not { IsCompleted: true }) { Fill(""); _box.ReadOnly = true; Say("Opening…"); }
        var before = Saves.After(path);
        var (doc, why, shown) = await (ahead ?? Task.Run(async () => { await before; return ContentsOf(path); }));
        if (load != _load || IsDisposed) return;      // (another one was asked for meanwhile, or this one again)
        _loading = false;
        // nothing is drawn until the text is in and styled: the box would show it raw, all selected (to space the lines) and scrolled to its end
        AtOnce(() =>
        {
            _new = shown.Length == 0 || !other && _new;
            Fill(shown);
            if (doc != null && Source(_box.Text) != doc.OriginalText) { doc = null; why = "It cannot be shown exactly: not edited"; }      // (what the box would change is not saved over)
            _doc = doc; _edits &= doc != null; Lock();
            view.Reopened(Lines());
            _view = view;
            Restyle(true);
            // the cursor begins where it may stand: not in the unseen beginning of a list item or a table
            _box.Select(_at = OutOfHidden(MarkdownKeys.Place(_box.Text, Lines(), 0), true), 0);
        }, Anew.Rows);
        if (_wantEnd) ToEnd();      // (after the columns: they change the height)
        _wantEnd = false;
        UpdateTags();
        if (_finds) _find!.CanReplace = Writable;
        _worked = _box.Focused && Edits;
        Relook(Anew.Spelling | Anew.Hits);
        Say(doc == null ? why : "");
        ShowSought();
    }

    // The host puts a text in before its window shows. Then it cannot be measured yet, and the spelling waits: Windows' checker, starting up, would hold up the show.
    public bool Unseen { get; private set; }
    public void NotSeenYet() => Unseen = true;

    // Then these two: before the window is first painted, and when it is on the screen (the text takes the keys; it looks as if it had them already).
    public void Seen() => Relook(Anew.Rows | Anew.Rules);
    public void Shown()
    {
        Unseen = false;
        Activate(toEnd: false);
        _look.Start();
    }

    // A new, empty text to be typed into; its file is made by the first save.
    public void OpenDraft(TextDraft draft)
    {
        CloseFind();
        Tell(Finish());
        _load++; _path = draft.Key; _draft = draft; _loading = false;
        ForgetThumbs();
        _view = new(); _new = true;
        AtOnce(() => { Fill(""); _doc = TextDocument.Open(draft).Doc; _edits = true; Lock(); Restyle(true); }, 0);
        UpdateTags();
        ModeChanged();
        Say("Not created yet");
    }

    // The new text has a title or a day: it gets its file now, also while nothing is written in it.
    public async Task MakeFile()
    {
        if (_draft is not { Path: null } draft || _doc is not { } doc) return;
        string problem = "";
        try { await Saves.Run(_path, doc, () => draft.Create([])); }
        catch (Exception ex) { problem = ex.Message; }
        if (IsDisposed) return;
        if (doc == _doc) { Adopt(); Say(problem.Length > 0 ? "Not saved: " + problem : doc.Unsaved ? "Not saved yet" : "Saved"); }
        else if (problem.Length > 0) Lost?.Invoke(draft.Name + " not created: " + problem);      // (it was left meanwhile)
    }

    // A draft that has its file by now is that file from here on.
    public void Adopt() { if (_draft?.Path is { } made) { _path = made; _draft = null; } }

    // The file may have changed on the disk: unchanged text of another version is read again.
    public async Task Recheck()
    {
        var doc = _doc; var path = _path;
        if (_loading || path.Length == 0 || doc is { Unsaved: true }) return;
        if (doc == null || await Task.Run(doc.Stale)) if (_path == path && doc is not { Unsaved: true }) await Open(path);
    }

    // Another text.
    private void Fill(string text)
    {
        text = MarkdownTable.ToView(text, _tables = new());
        PutIn(text, 0, 0, then: () =>
        {
            ChangesFromHere();
            _marks = new(_seen); _typedAt = -1; _worked = _clicked = false; _active = -1;
        });
    }

    // The one way a whole text comes into the box, not styled yet: what was going on in it ends, and nothing noted about its look holds any more.
    // anew: the box itself is made again first.
    private void PutIn(string text, int at, int length, bool anew = false, Action? then = null)
    {
        CancelItemDrag();
        StopGlide();
        CloseSuggestions();
        During(Own.Filling, () =>
        {
            if (anew) _box.Anew();
            _box.Prepare(Four());
            _box.Text = text; _seen = _box.Text;
            _box.SpaceLines();
            _box.Select(at, length); _box.ClearUndo();
            KeepZoom();
            _bar?.Hide();
            _marker?.Hide();
            _looks = new(); _revealed = -1; _markFor = default; _listStands = null;
            if (_lit) (_relight, _litFrom, _litTo) = (true, 0, _seen.Length);      // (new text may take the colour of a hit that was there)
            then?.Invoke();
        });
    }

    // The display's scale has changed (another monitor, other settings). The box keeps what it first measured by, so it is made anew with the same text:
    // the cursor, the folds and the marks of changes stay; its undo history does not.
    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        if (IsHandleCreated) BeginInvoke(Rescale);      // (once all has its new size)
    }

    internal void Rescale()
    {
        if (_loading || IsDisposed || !_box.IsHandleCreated) return;
        CancelItemDrag();
        StopGlide();
        var text = _box.Text;
        int at = _box.SelectionStart, length = _box.SelectionLength;
        bool keys = _box.Focused;
        AtOnce(() =>
        {
            PutIn(text, at, length, anew: true);
            Lock();
            Restyle(true);
        }, Anew.Rows);
        OnSizeChanged(EventArgs.Empty);
        if (keys) _box.Focus();
    }

    // Takes the keys (Tab), with `toEnd` the cursor behind the last character (the Edit key; not over a selection, which stays); else cursor and text stay where they are. A click puts the
    // cursor where it was clicked by itself.
    public void Activate(bool toEnd = true)
    {
        _box.Focus();
        if (!toEnd || _box.SelectionLength > 0) return;
        if (_loading) _wantEnd = true; else ToEnd();
    }

    public void ToEnd()
    {
        _box.Select(OutOfHidden(_box.TextLength, false), 0);
        _box.ToEnd();
    }

    public void Page(int by) => _box.Page(by);
    public void ScrollToEnd(bool end) => _box.ToEnd(end);

    // Four figures wide: a tab.
    private double Four() => TextRenderer.MeasureText(new string('0', 40), Prose(), Size.Empty, TextFormatFlags.NoPadding).Width / 10.0;

    private void Typed()
    {
        if (_filling || _styling || _doc == null) return;
        if (_box.Text == _seen) return;      // (a new font or colour is no typing)
        StopGlide();
        var before = _seen;
        var was = _lines;
        _seen = _box.Text;
        GuardHidden(was, before, _seen);
        _doc.Edit(Source(_seen));
        _typedAt = _box.SelectionStart;
        Restyle();
        UpdateTags();
        SuggestTyped();
        CountHits();
        Spell();
        Invalidate(Strip);
        if (!_making && !_undoing && IsHandleCreated) BeginInvoke(LineUp);
        _auto.Stop(); _auto.Interval = OnlinePath.Is(_path) ? 2000 : 700; _auto.Start();      // (every save online is an upload)
        Say("Not saved yet");
    }

    // Saves now, in the background. Completes when the status says how it went.
    public async Task Save()
    {
        _auto.Stop();
        if (_doc is not { } doc || !doc.Unsaved) return;
        if (Untitled) { Say("Not saved yet"); return; }
        Say("Saving…");
        var saved = await Saves.Save(_path, doc);
        if (doc != _doc) return;
        Adopt();
        Say(saved.Result is SaveResult.Saved or SaveResult.Unchanged ? doc.Unsaved ? "Not saved yet" : "Saved" : "Not saved: " + saved.Problem);
    }

    // What the box shows as the file has it: tables are lined up with tabs there, with spaces here (untouched ones as they were).
    private string Source(string view) => MarkdownTable.ToSource(view, _tables);

    // The text as it was when opened, and back to reading; one step, which Ctrl+Z takes back once it is edited again.
    public void Discard()
    {
        if (_doc == null || !CanDiscard || Locked) return;
        ClearFilter();
        int at = _box.SelectionStart;
        AtOnce(() =>
        {
            _box.SelectAll();
            AsItWas(() => Insert(MarkdownTable.ToView(_doc.OriginalText)));
            _box.Select(Math.Min(at, _box.TextLength), 0);      // (the cursor and the view stay where they were)
        }, Anew.Rows, Keep.Scroll);
        _doc.Edit(_doc.OriginalText);      // (the very text, however its tables were written)
        EndEditing();      // (it saves)
        _ = Save();      // (also where no editing was there to end)
    }

    // The file `from` gets the name `to`; `move` does it. Shown here, the text, its undo and what it was when it was opened stay. A file of this PC is renamed before this returns,
    // unless a save of it is still under way after it was left. Throws what `move` throws.
    public async Task Rename(string from, string to, Action move)
    {
        if (_job?.What == Work.Converting) throw new IOException("The file is being converted");
        if (_job?.What == Work.Storing) throw new IOException("Files are being attached to it");
        var doc = _path == from ? _doc : null;
        void Go() { if (doc != null) doc.Move(TextStores.For(to), move); else move(); }
        if (OnlinePath.Is(from))
        {
            var job = Begin(Work.Moving, doc);
            try
            {
                // with its text shown, the last save and closing Twin wait for it
                await (doc != null ? Saves.Run(from, doc, Go) : Saves.After(from).ContinueWith(_ => Go(), TaskScheduler.Default));
            }
            finally { End(job); }
        }
        else
        {
            if (doc == null && !Saves.After(from).IsCompleted) await Saves.After(from);
            Go();
        }
        if (doc != null && doc == _doc) _path = to;
    }

    // Done with the file: the last save goes on in the background; its result is "" or what has to be told.
    public Task<string> Finish()
    {
        _auto.Stop();
        var doc = Untitled ? null : _doc; var path = _path;      // (a text without a name is the host's to ask about)
        Untitled = false;
        _doc = null; _draft = null; _path = ""; _load++; _loading = _wantEnd = false;
        if (doc == null) return Task.FromResult("");
        return Saves.Finish(path, doc, TextSaves.Name(path), KeepIn);
    }

    private async void Tell(Task<string> last)
    {
        var problem = await last;
        if (problem.Length > 0 && !IsDisposed) { Lost?.Invoke(problem); Saves.Told(last); }
    }

    internal void Say(string status) { Status = status; StatusChanged?.Invoke(); }

    // ---- look ----
    private int Px(float v) => (int)Math.Round(v * DeviceDpi / 96f);
    private Font Prose() => Ui.Font(13f * DeviceDpi / 96f);      // the font of the file list

    private void Colors()
    {
        var p = Theme.P;
        BackColor = _box.BackColor = p.Back;
        if (_box.IsHandleCreated) _box.Theme();
        Restyle(true);
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Colors(); }
    // The box's own scroll bar is cut off (Scroll draws a thumb in that place).
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int bar = SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi), width = Math.Max(0, Width - Px(8) - Px(12)), top = BarHeight, height = Math.Max(0, Height - top - Px(8));
        if (_find != null) { _find.Corner = _corner.Width; _find.SetBounds(0, 0, Width, _find.Height); }
        CutHead();
        // the clip is narrowed before the box is resized and widened after it, never the other way: its own scroll bar would be seen for a frame or so
        var seen = new Rectangle(0, 0, width, height);
        Clip(Rectangle.Intersect(_clip, seen));
        _box.Bounds = new Rectangle(Px(8), top + Px(4), width + bar, height);
        Clip(seen);
        if (_thumbs.Count > 0) Restyle();
        else if (IsHandleCreated && _box.IsHandleCreated && _box.Width != _wide) BeginInvoke(() => Restyle());      // (lines wrap elsewhere; after the layout: a look put on during it keeps the box from laying the text out anew)
        _wide = _box.Width;      // (thumbnails stand in rows as wide as the text, and lines wrap elsewhere)
        if (_bar is { Visible: true }) UpdateBar();      // (the words moved under it)
    }

    private int _wide;      // the box as the lines were last looked at
    private Rectangle _clip;      // the part of the box that is seen

    private void Clip(Rectangle part)
    {
        if (part == _clip && _box.Region != null) return;
        var old = _box.Region;
        _box.Region = new Region(_clip = part);
        old?.Dispose();
    }

    private sealed partial class Box : RichTextBox
    {
        public Box() { BorderStyle = BorderStyle.None; AcceptsTab = true; DetectUrls = false; HideSelection = false; ScrollBars = RichTextBoxScrollBars.ForcedVertical; MaxLength = int.MaxValue; }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme(); }

        public void Anew() => RecreateHandle();

        // Empties the box for a text: tab stops and many steps of undo, set while there is nothing in it. Always rich: the box ignores line spacing in
        // its plain mode (text still goes in and out as text only).
        public void Prepare(double tab)
        {
            Text = ""; ClearUndo();
            SendMessage(Handle, 0x459 /* EM_SETTEXTMODE */, 2 | 8 /* rich, many steps of undo */, null);
            EmojiWidths();
            Font = Ui.Font(13f * DeviceDpi / 96f);      // the font of the file list
            ForeColor = Twin.Theme.P.Text;
            SelectionBullet = false; SelectionIndent = 0;
            SelectionTabs = Enumerable.Range(1, 32).Select(i => (int)Math.Round(i * tab)).ToArray();
            ClearUndo();
        }

        public event Action? Released, Scrolled;      // Scrolled: also after every paint
        public event Action<Point>? MenuAsked;
        public event Action<Point>? MovedHeld;      // the mouse moved with the left button down, as the message says
        public Func<Point, bool>? Pressed;      // the left button went down there: true = the box does not hear of it
        public Func<Point, Cursor?>? CursorAt;      // the cursor over something there (null: the box's own)
        public Func<bool>? Dragged;      // paragraphs are being dragged over: the cursor stays the margin's
        public Func<bool>? MovingItem;      // an item is being dragged: the cursor says so
        public event Action<int>? Zooming;      // Ctrl + wheel
        public Point ReleasedAt;      // where the button came up (or went down, when the box took the release itself)
        public static bool Held => (MouseButtons & MouseButtons.Left) != 0;

        protected override void WndProc(ref Message m)
        {
            // the box would glide there, late: the wheel moves it at once (with Ctrl: TextEditor.Zoom)
            if (m.Msg == 0x20A /* WM_MOUSEWHEEL */)
            {
                int delta = (short)((long)m.WParam >> 16);
                if (((long)m.WParam & 8 /* MK_CONTROL */) != 0) Zooming?.Invoke(delta); else Wheel(delta);
                return;
            }
            if (m.Msg == 0x7B /* WM_CONTEXTMENU */) { long l = m.LParam.ToInt64(); MenuAsked?.Invoke(new Point((short)l, (short)(l >> 16))); return; }
            if (m.Msg is 0x201 or 0x203 /* the left button down, twice */ && Pressed?.Invoke(new Point((short)(long)m.LParam, (short)((long)m.LParam >> 16))) == true) return;
            // (the box would put its I-beam over it at once)
            if (m.Msg == 0x20 /* WM_SETCURSOR */ && (short)(long)m.LParam == 1 /* HTCLIENT */ && !Held && CursorAt?.Invoke(PointToClient(MousePosition)) is { } cursor)
            {
                Cursor.Current = cursor;
                m.Result = 1;
                return;
            }
            // getting the keys after its look has changed the box scrolls to the cursor, before the click that gave it the keys is looked at
            if (m.Msg == 0x07 /* WM_SETFOCUS */)
            {
                var at = ScrollAt;
                Hold(true);
                try { base.WndProc(ref m); }
                finally { ScrollAt = at; Hold(false); }
                Caret();
                return;
            }
            bool held = Held;
            if (held) Dragging++;
            try { if (m.Msg == 0x0F /* WM_PAINT */) PaintWithEmoji(ref m); else base.WndProc(ref m); }
            finally { if (held) Dragging--; }
            if (m.Msg is 0x201 or 0x202 or 0x203) ReleasedAt = new Point((short)(long)m.LParam, (short)((long)m.LParam >> 16));
            if (m.Msg == 0x200 /* the mouse moved: the box sets a cursor of its own */ && (Dragged?.Invoke() == true ? MarginCursor : Held ? null : CursorAt?.Invoke(new Point((short)(long)m.LParam, (short)((long)m.LParam >> 16)))) is { } over) Cursor.Current = over;
            if (m.Msg == 0x200 && ((long)m.WParam & 1 /* MK_LBUTTON */) != 0) MovedHeld?.Invoke(new Point((short)(long)m.LParam, (short)((long)m.LParam >> 16)));
            if (m.Msg == 0x200 && MovingItem?.Invoke() == true) Cursor.Current = Cursors.SizeAll;
            switch (m.Msg)
            {
                case 0x202 /* button up */: Released?.Invoke(); break;
                case 0x201 or 0x203 when !Held: Released?.Invoke(); break;      // (the box took the release itself)
                case 0x318 /* WM_PRINTCLIENT */: OverlayEmoji(m.WParam); break;
                case 0x0F /* WM_PAINT */: Scrolled?.Invoke(); break;
                case 0x115: Scrolled?.Invoke(); break;
            }
            if (ReadOnly) Caret();      // (after every message: many make the box show its cursor again, filling it most of all)
        }

        // Lines 1.3 apart, the whole text (in twentieths of a line).
        private const int Apart = 26;
        // The selected line gets exactly this height, in twentieths of a point; 0: the ordinary one.
        // `bare`: and no room around it.
        public void LineHeight(int twips, bool bare)
        {
            var f = new ParaFormat { Size = Marshal.SizeOf<ParaFormat>(), Mask = bare ? 0x1C0u /* with space before and after */ : 0x100u, LineSpacingRule = (byte)(twips > 0 ? 4 : 5), LineSpacing = twips > 0 ? twips : Apart };
            SendMessagePara(Handle, 0x447, 0, ref f);
        }

        // Room above and below the selected line, in twentieths of a point.
        public void Around(int before, int after)
        {
            var f = new ParaFormat { Size = Marshal.SizeOf<ParaFormat>(), Mask = 0xC0 /* PFM_SPACEBEFORE | PFM_SPACEAFTER */, SpaceBefore = before, SpaceAfter = after };
            SendMessagePara(Handle, 0x447, 0, ref f);
        }

        // While held the box draws nothing, not even a selection.
        public void Hold(bool on)
        {
            if (on && _held++ == 0) SendMessage(Handle, 0x0B /* WM_SETREDRAW */, 0, null);
            if (on) HideSelected(true);
            else
            {
                HideSelected(false);
                if (--_held == 0) { SendMessage(Handle, 0x0B, 1, null); Invalidate(true); }      // (with the dividers in it: they are wiped, too)
            }
        }

        private int _held, _hidden;

        private void HideSelected(bool on)
        {
            if (on ? _hidden++ == 0 : --_hidden == 0) SendMessage(Handle, 0x43F /* EM_HIDESELECTION */, on ? 1 : 0, null);
        }

        public void SpaceLines()
        {
            var f = new ParaFormat { Size = Marshal.SizeOf<ParaFormat>(), Mask = 0x100 /* PFM_LINESPACING */, LineSpacingRule = 5 /* in twentieths of a line */, LineSpacing = Apart };
            SelectAll();
            SendMessagePara(Handle, 0x447 /* EM_SETPARAFORMAT */, 0, ref f);
        }

        // while the mouse is down in a box the box itself may be dragging some of its text about
        public static int Dragging;

        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.Style |= 0x02000000 /* WS_CLIPCHILDREN: the dividers are not painted over */; return p; } }

        // The selection replaced, as one step that can be undone.
        public void Replace(string text) => SendMessage(Handle, 0xC2 /* EM_REPLACESEL */, 1, text);

        public void Theme() => SetWindowTheme(Handle, Twin.Theme.Dark ? "DarkMode_Explorer" : "Explorer", null);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ParaFormat
    {
        public int Size; public uint Mask; public short Numbering, Reserved; public int StartIndent, RightIndent, Offset; public short Alignment, TabCount;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public int[] Tabs;
        public int SpaceBefore, SpaceAfter, LineSpacing; public short Style; public byte LineSpacingRule, OutlineLevel;
        public short ShadingWeight, ShadingStyle, NumberingStart, NumberingStyle, NumberingTab, BorderSpace, BorderWidth, Borders;
    }
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessagePara(IntPtr h, int msg, nint w, ref ParaFormat f);

    // Is some of a box's text being dragged right now? A panel does not take that for a drop.
    public static bool DraggingText => Box.Dragging > 0;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr h, int msg, nint w, string? l);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(IntPtr h, string? app, string? ids);
}
