namespace Twin;

// F5 / F6: where the items go. The other panel's folder is fixed (shown above the field); what is typed below it is a path: folders to add
// below it, then the name (TransferName). The remembered names are offered as in renaming and creating: folders for the parts before the
// last "\", names (with the item's own extension) for the last one; Up / Down walk them, Tab takes the highlighted variable.
internal sealed class TransferDialog : ThemedForm
{
    private sealed record Row(string Show, List<(string Text, bool Folder)> From);

    private readonly Label _label = new() { AutoSize = false, UseMnemonic = false };
    private readonly Label _root = new() { AutoSize = false, UseMnemonic = false };
    private readonly FieldBox _box = new();
    private readonly RoundButton _ok = new() { Primary = true, DialogResult = DialogResult.OK }, _cancel = new() { DialogResult = DialogResult.Cancel };
    private readonly RoundButton _zip = new();      // a choice made before confirming: the items go into one new archive and the field names it
    private readonly string _zipBase, _question;
    private bool _asZip;
    private string _nameText = "", _zipText = "";
    private readonly RenamePopup _pop = new();
    private readonly List<Entry> _items;
    private readonly string _rootPath, _rootShown;
    private readonly Func<(List<string> Folders, List<string> Files)>? _patterns;
    private readonly Action<string, bool>? _used, _forgotten;
    private List<RenameMask.Var> _vars = new();
    private List<Row> _rows = new();
    private int _tok = -1, _selVar = -1, _selRow = -1;
    private string _rowText = "", _picked = "";
    private TransferName.Result? _result;
    private readonly int _wDesign = 600;

    private TransferDialog(string verb, string question, List<Entry> items, string rootPath, string rootShown, Func<(List<string>, List<string>)>? patterns, Action<string, bool>? used, Action<string, bool>? forgotten, string zipBase)
    {
        Text = verb;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
        _items = items; _rootPath = rootPath; _patterns = patterns; _used = used; _forgotten = forgotten;
        _label.Text = _question = question; _rootShown = rootShown.TrimEnd('\\') + "\\";
        _ok.Text = verb; _cancel.Text = "Cancel"; _zip.Text = "As ZIP archive"; _zipBase = zipBase; _zip.Click += (_, _) => SetZip(!_asZip);
        Controls.AddRange(new Control[] { _label, _root, _box, _zip, _ok, _cancel });
        AcceptButton = _ok; CancelButton = _cancel;
        _box.Text = TransferName.Default(items);
        _box.Input.TextChanged += (_, _) => Refresh2();
        _box.Input.KeyUp += (_, _) => Refresh2();
        _box.Input.MouseUp += (_, _) => Refresh2();
        _pop.Picked += i => Pick(i);
        _pop.Forget += Forget;
        FormClosing += (_, e) => { if (DialogResult == DialogResult.OK && !Accept(_asZip)) e.Cancel = true; };
        FormClosed += (_, _) => { _pop.Hide(); };
        ApplyLayout();
    }

    protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); ApplyLayout(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); ApplyLayout(); }
    protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); if (IsHandleCreated) BeginInvoke(ApplyLayout); }
    protected override void OnTheme() { base.OnTheme(); if (IsHandleCreated) ApplyLayout(); }
    protected override void Dispose(bool disposing) { if (disposing) _pop.Dispose(); base.Dispose(disposing); }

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
        int bh = Px(28), gap = Px(8);
        _zip.Font = Font; _zip.Text = _asZip ? "✓ As ZIP archive" : "As ZIP archive";
        int zw = Math.Max(Px(84), TextRenderer.MeasureText("✓ As ZIP archive", Font, Size.Empty, TextFormatFlags.NoPadding).Width + Px(24));
        _zip.SetBounds(w - pad - zw, pad, zw, bh);      // the choice sits on the question's row: nothing opens over it
        int lw = tw - zw - gap;
        var sz = TextRenderer.MeasureText(_label.Text, _label.Font, new Size(lw, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        _label.SetBounds(pad, pad + Math.Max(0, (bh - (sz.Height + Px(4))) / 2), lw, sz.Height + Px(4));
        _root.Font = Font; _root.ForeColor = Theme.P.Dim; _root.BackColor = BackColor; _root.Text = Short(_rootShown, tw);
        _root.SetBounds(pad, Math.Max(_label.Bottom, _zip.Bottom) + Px(6), tw, TextRenderer.MeasureText("Ag", Font).Height + Px(4));
        _box.Font = Font;
        _box.SetBounds(pad, _root.Bottom + Px(4), tw, _box.FitHeight);
        int y = _box.Bottom + Px(18), right = w - pad;
        foreach (var b in new[] { _cancel, _ok })
        {
            if (!b.Visible) continue;
            int bw = Math.Max(Px(84), TextRenderer.MeasureText(b.Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width + Px(24));
            b.SetBounds(right - bw, y, bw, bh); right -= bw + gap;
        }
        var want = new Size(w, y + bh + pad + Px(2));
        if (ClientSize != want) ClientSize = want;
    }

    protected override void OnLoad(EventArgs e) { base.OnLoad(e); ApplyLayout(); if (Owner != null || Parent != null) CenterToParent(); }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _box.Input.Focus();
        var (st, len) = TransferName.Selection(_items); _box.Input.Select(st, len);
        _pop.Show(this); Refresh2();
    }

    // ---- suggestions -------------------------------------------------------------------------------------------------
    private List<Row> Rows(bool last)
    {
        var l = new List<Row>();
        if (_patterns?.Invoke() is not var (folders, files)) return l;
        void Add(string show, string text, bool folder)
        {
            if (l.FirstOrDefault(x => x.Show.Equals(show, StringComparison.OrdinalIgnoreCase)) is { } same) same.From.Add((text, folder));
            else l.Add(new(show, new() { (text, folder) }));
        }
        if (last) { foreach (var t in folders) Add(NamePatterns.ForRename(t), t, true); foreach (var t in files) Add(NamePatterns.ForRename(t), t, false); }      // the same as when renaming
        else foreach (var t in folders) Add(t, t, true);
        return l;
    }

    private void Refresh2()
    {
        if (!IsHandleCreated || _pop.IsDisposed) return;
        if (_asZip) { _pop.Hide(); return; }      // the field names the archive: nothing to suggest
        string text = _box.Input.Text; int caret = Math.Clamp(_box.Input.SelectionStart, 0, text.Length);
        if (_selRow >= 0 && text != _rowText) _selRow = -1;      // typed over
        var vars = new List<RenameMask.Var>(); _tok = -1;
        int lb = caret > 0 ? text.LastIndexOf('[', caret - 1) : -1;
        if (lb >= 0 && !text.AsSpan(lb, caret - lb).Contains(']'))
        {
            _tok = lb; string typed = text.Substring(lb, caret - lb);
            vars = RenameMask.Vars.Where(v => v.Token.StartsWith(typed, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        if (!vars.SequenceEqual(_vars)) _selVar = -1;
        _vars = vars; if (_selVar >= vars.Count) _selVar = -1;
        _rows = vars.Count > 0 ? new() : Rows(TransferName.Segment(text, caret).Last);
        if (_selRow >= _rows.Count) _selRow = -1;
        var (_, problem) = TransferName.Resolve(text, _items, _rootPath);
        string hint = problem ?? "Type [ for variables:  [Name]   [E] extension   [C] counter   [D] date";
        _pop.SetState(vars, _selVar, new(), 0, hint, _rows.Select(r => r.Show).ToList(), _selRow);
        // the popup is as wide as the room left of the buttons (they are on the right): its lines are shortened, it never covers them
        _pop.PlaceAt(_box.RectangleToScreen(_box.ClientRectangle), Px(380), Math.Min(_ok.Left, _cancel.Left) - _box.Left - Px(10));
        if (!_pop.Visible) _pop.Show(this);
    }

    // The choice before confirming: the field then names the archive (nothing is renamed), else it names the items.
    private void SetZip(bool on)
    {
        if (on == _asZip) return;
        string text = _box.Input.Text;
        _asZip = on; _zip.On = on;
        if (on)
        {
            _nameText = text; _label.Text = "Name of the ZIP archive:";
            _box.Text = _zipText.Length > 0 ? _zipText : TransferName.ZipDefault(_items, _zipBase) + ".zip";
            string t = _box.Input.Text; _box.Input.Select(0, t.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? t.Length - 4 : t.Length);
        }
        else
        {
            _zipText = text; _label.Text = _question; _box.Text = _nameText;
            if (_nameText == TransferName.Default(_items)) { var (st, len) = TransferName.Selection(_items); _box.Input.Select(st, len); }
        }
        ApplyLayout(); _zip.Invalidate(); _box.Input.Focus(); Refresh2();
    }

    private void ApplyVar(int i)
    {
        if (i < 0 || i >= _vars.Count || _tok < 0) return;
        var t = _box.Input; string text = t.Text; int caret = Math.Clamp(t.SelectionStart, 0, text.Length);
        string tok = _vars[i].Token; int at = _tok;
        t.Text = text[..at] + tok + text[caret..]; t.SelectionStart = at + tok.Length; t.SelectionLength = 0;
        _selVar = -1; Refresh2();
    }

    // A remembered name replaces the part the caret is in; its [Name] is selected to be typed over.
    private void Pick(int i)
    {
        if (i < 0 || i >= _rows.Count) return;
        var t = _box.Input; string text = t.Text;
        var (s, e, last) = TransferName.Segment(text, t.SelectionStart);
        var row = _rows[i]; var full = text[..s] + row.Show + text[e..];
        _selRow = i; _rowText = full; if (last) _picked = row.Show;
        t.Text = full;
        var (st, len) = NamePatterns.Selection(row.Show, false); t.Select(s + st, len);
        Refresh2(); t.Focus();
    }

    private void Forget(int i)
    {
        if (i < 0 || i >= _rows.Count) return;
        var row = _rows[i]; _rows.RemoveAt(i); _selRow = -1;
        foreach (var (text, folder) in row.From) _forgotten?.Invoke(text, folder);
        Refresh2(); _box.Input.Focus();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_box.Input.Focused)
        {
            var k = keyData & Keys.KeyCode; bool shift = (keyData & Keys.Shift) != 0, plain = (keyData & (Keys.Control | Keys.Alt)) == 0;
            if (plain && k == Keys.Tab) { if (_vars.Count > 0) ApplyVar(_selVar >= 0 ? _selVar : 0); return true; }      // not on to the buttons
            if (plain && k == Keys.Enter && _vars.Count > 0 && _selVar >= 0) { ApplyVar(_selVar); return true; }
            if (plain && k is Keys.Up or Keys.Down)
            {
                bool down = k == Keys.Down;
                if (_vars.Count > 0) { int n = _vars.Count; _selVar = down ? (_selVar + 1) % n : (_selVar <= 0 ? n - 1 : _selVar - 1); Refresh2(); return true; }
                if (_rows.Count > 0) { int n = _rows.Count; Pick(down ? (_selRow + 1) % n : (_selRow <= 0 ? n - 1 : _selRow - 1)); return true; }
            }
            if (plain && shift && k == Keys.Delete && _selRow >= 0) { Forget(_selRow); return true; }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // OK: what is typed must lead to names; the patterns used are remembered (folders for the parts, names for the last one).
    private bool Accept(bool zip)
    {
        string text = _box.Input.Text;
        if (zip)      // the text names the archive; what was typed for the names of the items is not remembered
        {
            var (path, _) = TransferName.ResolveZip(text, _items, _rootPath, _zipBase);
            if (path == null) { System.Media.SystemSounds.Beep.Play(); _box.Input.Focus(); return false; }
            _result = new TransferName.Result(new(), new()) { Zip = path };
            return true;
        }
        var (res, problem) = TransferName.Resolve(text, _items, _rootPath);
        if (res == null) { System.Media.SystemSounds.Beep.Play(); _box.Input.Focus(); return false; }
        _result = res;
        var parts = text.Split('\\', '/');
        foreach (var d in parts[..^1]) if (NamePatterns.Of(d, null) is { } p) _used?.Invoke(p, true);
        if (NamePatterns.Of(parts[^1], _picked.Length > 0 ? _picked : null) is { } n && NamePatterns.Strip(n) is { Length: > 0 } s && !NamePatterns.IsName(s)) _used?.Invoke(s, false);
        return true;
    }

    // null = cancelled
    // zipBase: the name of the folder the items are in (the archive's name for several items)
    public static TransferName.Result? Ask(IWin32Window owner, string verb, string question, List<Entry> items, string rootPath, string rootShown,
        Func<(List<string> Folders, List<string> Files)>? patterns, Action<string, bool>? used, Action<string, bool>? forgotten, string zipBase = "")
    {
        using var d = new TransferDialog(verb, question, items, rootPath, rootShown, patterns, used, forgotten, zipBase);
        return d.ShowDialog(owner) == DialogResult.OK ? d._result : null;
    }
}
