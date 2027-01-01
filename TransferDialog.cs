namespace Twin;

// F5 / F6: where the items go. The other panel's folder is fixed (shown above the field); what is typed below it is a path: folders to add
// below it, then the name (TransferName). The remembered names are offered as in renaming and creating: folders for the parts before the
// last "\", names (with the item's own extension) for the last one; Up / Down walk them, Tab takes the highlighted variable. The dialog only draws and
// forwards what the user does (the filter for files: TransferDialog.Files.cs; a folder to choose, for an import: TransferDialog.Import.cs); the text, the suggestions and what OK comes to are the TransferSession's.
internal sealed partial class TransferDialog : ThemedForm
{
    private readonly Label _label = new() { AutoSize = false, UseMnemonic = false };
    private readonly Label _root = new() { AutoSize = false, UseMnemonic = false };
    internal readonly FieldBox _box = new();
    internal readonly RoundButton _ok = new() { Primary = true, DialogResult = DialogResult.OK }, _cancel = new() { DialogResult = DialogResult.Cancel };
    private readonly RoundButton _zip = new();      // a choice made before confirming: the items go into one new archive and the field names it
    internal readonly RoundButton _skip = new() { Text = "Skip existing", Box = true };      // no questions: what is there already is left out, what only has the same name is numbered
    private readonly TransferSession _s;
    private bool _writing;      // the box is being written from the session: its change events are not the user's
    private readonly RenamePopup _pop = new();
    private string _rootPath, _rootShown;
    private readonly Action<string, bool>? _used, _forgotten;
    internal Answer? _result;
    private readonly int _wDesign = 600;

    // What the dialog is opened with. Items: the chosen ones, or none with `Files`, a filter to find them. Root = the folder they go to.
    // ZipBase: the name of the folder the items are in (the archive's name for several items). ZipOnly: why a plain copy cannot go there (null = it can): the dialog then starts as an archive and stays one.
    public sealed record Ask(string Verb, string Question, List<Entry> Items, string Root, string RootShown)
    {
        public Func<(List<string> Folders, List<string> Files)>? Patterns; public Action<string, bool>? Used, Forgotten;
        public string ZipBase = ""; public string? ZipOnly;
        public bool Skip; public FileChoice? Files; public ToChoice? To;
        public Func<Entry, string>? PathOf;      // where the chosen items are
    }

    // Root: where they go (an import chooses it). Items and their Paths: null where they were given (the files the filter found otherwise).
    public sealed record Answer(TransferName.Result Where, bool Skip, List<(Entry File, string Path)>? Found, string Root = "", string Name = "");

    internal TransferDialog(Ask a)
    {
        var (verb, question, items, rootPath, rootShown) = a; var (patterns, used, forgotten, zipOnly) = (a.Patterns, a.Used, a.Forgotten, a.ZipOnly);
        _files = a.Files; _to = a.To; _rootPath = rootPath;
        Text = verb;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
        _used = used; _forgotten = forgotten;
        var (folders, files) = patterns?.Invoke() ?? (new List<string>(), new List<string>());
        _s = new(new(items, rootPath, question, a.ZipBase, folders, files, ZipOnly: zipOnly, Skip: a.Skip, Files: _files != null, PathOf: a.PathOf));
        _label.Text = _s.View.Label; _zip.On = _s.AsZip; _zip.Enabled = zipOnly == null;      // (a plain copy cannot go there: the box is checked and stays so)
         _rootShown = rootShown.TrimEnd('\\') + "\\";
        _ok.Text = verb; _cancel.Text = "Cancel"; _zip.Text = "As ZIP archive"; _zip.Click += (_, _) => SetZip(!_s.AsZip);
        _skip.Click += (_, _) => { _s.Skip = !_s.Skip; Recount(); Choices(); if (_files == null) _box.Input.Focus(); Draw(); };
        if (_files != null) { _zip.Visible = false; Controls.AddRange(new Control[] { _from, _filter }); StartFiles(); }
        if (_to != null) StartTo();
        Controls.AddRange(new Control[] { _label, _root, _box, _zip, _skip, _ok, _cancel });
        Choices();
        AcceptButton = _ok; CancelButton = _cancel;
        foreach (var b in new[] { _ok, _cancel }) b.Click += (_, _) => { if (!Modal) Close(); };
        _box.Text = _s.Text;
        _box.Input.TextChanged += (_, _) => Typed();
        _box.Input.KeyUp += (_, _) => Typed();
        _box.Input.MouseUp += (_, _) => Typed();
        _pop.Picked += i => { if (InFilter) { PickFilter(i); return; } if (InTo) { PickTo(i); return; } _s.PickRow(i); Show(); _box.Input.Focus(); };
        _pop.Forget += i => { if (InFilter) { ForgetFilter(i); return; } if (InTo) { ForgetTo(i); return; } _s.Forget(i); Passed(); Show(); _box.Input.Focus(); };
        FormClosing += (_, e) => { if (DialogResult == DialogResult.OK && !Accept()) { e.Cancel = true; DialogResult = DialogResult.None; } };
        FormClosed += (_, _) => { _pop.Hide(); };
        StartList();
        ApplyLayout();
    }

    protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); ApplyLayout(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); ApplyLayout(); }
    protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); if (IsHandleCreated) BeginInvoke(ApplyLayout); }
    protected override void OnTheme() { base.OnTheme(); if (IsHandleCreated) ApplyLayout(); }
    protected override void Dispose(bool disposing) { if (disposing) { _pop.Dispose(); StopFiles(); } base.Dispose(disposing); }

    // The fixed folder on one line: the start and the last folders, the middle is "…".
    private string Short(string path, int width)
    {
        bool Fits(string s) => TextRenderer.MeasureText(s, Font, Size.Empty, TextFormatFlags.NoPadding).Width <= width;
        if (Fits(path)) return path;
        var parts = path.TrimEnd('\\').Split('\\');
        for (int keep = parts.Length - 1; keep >= 1; keep--)
            if (parts[0] + "\\…\\" + string.Join("\\", parts[^keep..]) + "\\" is var s && Fits(s)) return s;
        return parts[0] + "\\…\\" + parts[^1] + "\\";
    }

    private void ApplyLayout()
    {
        if (_ok == null) return;
        int w = Px(_wDesign), pad = Px(20), tw = w - 2 * pad;
        _label.Font = Font; _label.ForeColor = Theme.P.Text; _label.BackColor = BackColor;
        int bh = Px(28), gap = Px(8), top = pad;
        if (_files != null)
        {
            _from.Font = Font; _from.ForeColor = Theme.P.Text; _from.BackColor = BackColor;
            _from.SetBounds(pad, top, tw, TextRenderer.MeasureText(_from.Text, Font, new Size(tw, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Height + Px(4));
            _filter.Font = Font; _filter.SetBounds(pad, _from.Bottom + Px(6), tw, _filter.FitHeight); top = _filter.Bottom + Px(14);
        }
        var sz = TextRenderer.MeasureText(_label.Text, _label.Font, new Size(tw, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        _label.SetBounds(pad, top, tw, sz.Height + Px(4));
        int under = _label.Bottom + Px(6); if (_to != null) under = LayoutTo(pad, under, tw, bh) + Px(14);
        _root.Font = Font; _root.ForeColor = _to != null ? Theme.P.Text : Theme.P.Dim; _root.BackColor = BackColor; _root.Text = _to != null ? "Folders and name there:" : Short(_rootShown, tw);
        _root.SetBounds(pad, under, tw, TextRenderer.MeasureText("Ag", Font).Height + Px(4));
        _box.Font = Font; _zip.Font = _skip.Font = Font; _zip.Box = true;
        int Wide(RoundButton b) => Px(16 + 8) + TextRenderer.MeasureText(b.Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width + Px(4);
        int zw = Math.Max(_files == null ? Wide(_zip) : 0, Wide(_skip));
        _box.SetBounds(pad, _root.Bottom + Px(4), tw - zw - Px(16), _box.FitHeight);
        _zip.SetBounds(w - pad - zw, _box.Top + (_box.Height - bh) / 2, zw, bh);      // next to the field it changes; the suggestions open below the field, left of the buttons: nothing covers it
        _skip.SetBounds(_zip.Left, _files == null ? _zip.Bottom + Px(4) : _zip.Top, zw, bh);
        int y = (_files == null ? _skip.Bottom + Px(10) : _box.Bottom + Px(18)), right = w - pad;
        foreach (var b in new[] { _cancel, _ok })
        {
            if (!b.Visible) continue;
            int bw = Math.Max(Px(84), TextRenderer.MeasureText(b.Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width + Px(24));
            b.SetBounds(right - bw, y, bw, bh); right -= bw + gap;
        }
        if (_to != null) _offer.SetBounds(pad, y, Wide(_offer), bh);
        var want = new Size(w, y + bh + pad + Px(2));
        if (ClientSize != want) ClientSize = want;
    }

    protected override void OnLoad(EventArgs e) { base.OnLoad(e); ApplyLayout(); if (_to?.Unasked == true) PlaceQuietly(); else if (Owner != null || Parent != null) CenterToParent(); }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_to != null) { if (_to.Unasked && ActiveForm != this) return; StartFocus(); }
        else (_files != null ? _filter : _box).Input.Focus();
        if (!_pop.Visible) _pop.Show(this);
        Show();
    }

    // ---- the session and the box ------------------------------------------------------------------------------------------
    private bool InFilter => _files != null && _filter.Input.Focused;
    private void Choices() { _skip.On = _s.Skip; _skip.Enabled = _s.CanSkip; _zip.On = _s.AsZip; }

    // The user typed or moved the caret.
    private void Typed()
    {
        if (_writing || !IsHandleCreated) return;
        bool other = _s.Text != _box.Input.Text;
        _s.Typed(_box.Input.Text, _box.Input.SelectionStart, _box.Input.SelectionLength);
        if (other) { if (_found != null && !_takenRead && TakenDate.In(_s.Text)) _found = null; Recount(); }      // (a name that asks when they were taken: they are read for it)
        Draw();
    }

    // The session changed the text or the selection (a key, a pick, the ZIP choice): the box shows it.
    private new void Show()
    {
        var v = _s.View; var t = _box.Input;
        _writing = true;
        try { if (t.Text != v.Text) { _box.Text = v.Text; Recount(); } t.Select(v.SelStart, v.SelLen); }
        finally { _writing = false; }
        Draw();
    }

    // The remembered names the user forgot go on to the settings.
    private void Passed() { foreach (var (text, folder) in _s.TakeForgotten()) _forgotten?.Invoke(text, folder); }

    // The list can be in the way: a click anywhere beside it puts it away for the field it belongs to, a click in that field or Down brings it back (F4 and Alt+Down / Up do both).
    private FieldBox? _shut;
    private FieldBox Field => InFilter ? _filter : InTo ? _dest : _box;
    internal bool Listed => _pop.Visible;
    internal void PutAway() { _shut = Field; Draw(); }
    private void Bring(FieldBox field) { if (_shut == field) _shut = null; Draw(); }

    private void StartList()
    {
        foreach (var c in new Control[] { this, _label, _root, _from }) c.MouseDown += (_, _) => PutAway();
        foreach (var f in new[] { _filter, _dest, _box }) { f.MouseDown += (_, _) => { f.Input.Focus(); Bring(f); }; f.Input.MouseDown += (_, _) => Bring(f); f.Input.GotFocus += (_, _) => { if (_shut != f) _shut = null; }; }
    }

    protected override void WndProc(ref Message m) { if (m.Msg == 0xA1 /* WM_NCLBUTTONDOWN */) PutAway(); base.WndProc(ref m); }

    private bool ListKey(Keys keys)
    {
        if (!_filter.Input.Focused && !_dest.Input.Focused && !_box.Input.Focused) return false;
        bool toggle = keys is Keys.F4 or (Keys.Alt | Keys.Down) or (Keys.Alt | Keys.Up);
        if (_shut == Field && (toggle || keys is Keys.Down or Keys.Up)) { Bring(Field); return true; }
        if (toggle && Listed) PutAway();
        return toggle;
    }

    private void Draw()
    {
        if (!IsHandleCreated || _pop.IsDisposed) return;
        if (_shut == Field && (Field != _box || _s.View.Vars.Count == 0)) { _pop.Hide(); return; }      // (an open "[" asks for its list)
        if (InFilter) { DrawFilter(); return; }
        if (InTo) { DrawTo(); return; }
        var v = _s.View;
        if (!v.Suggest || _files != null && !_box.Input.Focused) { _pop.Hide(); return; }      // the field names the archive: nothing to suggest
        _pop.Glyphs = null; _pop.Fixed = 0;
        _pop.SetState(v.Vars.ToList(), v.VarSel, new(), 0, v.Hint, v.Rows.ToList(), v.RowSel);
        // the popup is as wide as the room left of the buttons (they are on the right): its lines are shortened, it never covers them
        _pop.PlaceAt(_box.RectangleToScreen(_box.ClientRectangle), Px(380), Math.Min(_ok.Left, _cancel.Left) - _box.Left - Px(10));
        if (!_pop.Visible) _pop.Show(this);
    }

    private void SetZip(bool on)
    {
        _s.SetZip(on); Choices(); _label.Text = _s.View.Label;
        ApplyLayout(); _zip.Invalidate(); _box.Input.Focus(); Show();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (ListKey(keyData)) return true;
        if (InFilter && FilterKey(keyData & Keys.KeyCode, (keyData & Keys.Shift) != 0)) return true;
        if (InTo && ToKey(keyData & Keys.KeyCode, (keyData & Keys.Shift) != 0)) return true;
        if (_box.Input.Focused)
        {
            var k = keyData & Keys.KeyCode; bool shift = (keyData & Keys.Shift) != 0, plain = (keyData & (Keys.Control | Keys.Alt)) == 0;
            EditSession.EditKey? key = !plain ? null : k switch
            {
                Keys.Tab => EditSession.EditKey.Tab, Keys.Enter => EditSession.EditKey.Enter, Keys.Up => EditSession.EditKey.Up, Keys.Down => EditSession.EditKey.Down,
                Keys.Delete when shift => EditSession.EditKey.Forget, _ => null
            };
            if (key is { } ek)
            {
                bool used = _s.Key(ek);
                if (used) { Passed(); Show(); }
                if (used || ek == EditSession.EditKey.Tab && _files == null) return true;      // Tab: not on to the buttons
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // OK: what is typed must lead to names; the names with variables are remembered.
    private bool Accept()
    {
        if (!FilesReady()) return false;
        var o = _s.Commit();
        if (o.Result == null) { System.Media.SystemSounds.Beep.Play(); _box.Input.Focus(); Bring(_box); return false; }      // (the list says what is wrong)
        _result = new(o.Result, _s.Skip, _found, _rootPath, _s.Text);
        if (_files != null && SearchSuggestions.Worth(TransferFilter.Query(_filter.Text))) _files.Remember(_filter.Text.Trim());
        foreach (var (pattern, folder) in o.Remember) _used?.Invoke(pattern, folder);
        return true;
    }

    // null = cancelled
    public static Answer? Show(IWin32Window owner, Ask ask)
    {
        using var d = new TransferDialog(ask);
        return d.ShowDialog(owner) == DialogResult.OK ? d._result : null;
    }
}
