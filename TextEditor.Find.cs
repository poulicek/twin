namespace Twin;

// TextEditor: finding and replacing (TextFind) in a bar above the text. Ctrl+F opens it, Ctrl+H (or its button) adds the replacing row; Enter / F3 the next hit, with Shift
// the one before, Esc closes the bar. All hits are coloured (TextEditor.Hits). The hit is the box's selection; hidden marks of its line are shown, as on the cursor's line.
internal sealed partial class TextEditor
{
    private FindBar? _find;
    private List<int> _hits = new();
    private (string Text, string What, bool Case) _hitsOf = ("", "", false);
    private bool _finds;            // the bar is open
    private bool _replaced;         // Ctrl+Z in the bar means the replacing, not the typing in its field
    private int _showing = -1;      // the hit about to be selected: its line shows its marks first

    private int BarHeight => _finds ? _find!.Height : 0;
    private bool Finding => _finds && _find!.ContainsFocus;

    public void OpenFind(bool replace)
    {
        if (_find == null)
        {
            _find = new FindBar { Visible = false };
            _find.Typed += () => { _replaced = false; ShowHit(TextFind.Next(Hits(), _box.SelectionStart, false)); };
            _find.Next += FindNext;
            _find.Replace += ReplaceHit;
            _find.Closed += CloseFind;
            _find.Switched += () => OpenFind(!_find.Replacing);
            _find.Entered += () => { Restyle(); StatusChanged?.Invoke(); };
            Controls.Add(_find);
        }
        if (!_find.ContainsFocus && _box.SelectedText is { Length: > 0 } words && !words.Contains('\n') && !words.Contains('\t') && HitAt() < 0) _find.What.Text = words;
        _find.CanReplace = Writable;
        if (!replace && _find.With.ContainsFocus) _find.What.Input.Focus();      // (first: a hidden field would hand the keys to anybody)
        _find.Replacing = replace && Writable;
        _find.Visible = _finds = true;
        PerformLayout(); Invalidate();
        var field = replace && _find.Replacing && _find.What.Text.Length > 0 ? _find.With : _find.What;
        field.Input.Focus(); field.Input.SelectAll();
        CountHits();
    }

    private void CloseFind()
    {
        if (!_finds) return;
        var f = _find!;
        if (f.ContainsFocus) _box.Focus();      // (first: a hidden control would hand the keys to anybody)
        f.Visible = _finds = false;
        PerformLayout(); Invalidate(); Restyle(); Light(); PlaceRules();
    }

    private List<int> Hits()
    {
        var now = (_box.Text, _find?.What.Text ?? "", _find?.MatchCase == true);
        if (now != _hitsOf) { _hitsOf = now; _hits = TextFind.All(now.Text, now.Item2, now.Item3, _markdown ? Lines() : null); }
        return _hits;
    }

    // The number of the hit that is selected, -1 = the selection is none.
    private int HitAt() => _box.SelectionLength > 0 && _box.SelectionLength == _find?.What.Text.Length ? Math.Max(-1, Hits().BinarySearch(_box.SelectionStart)) : -1;

    private void CountHits(string? done = null)
    {
        Light();
        if (!_finds || _filling || _making) return;
        var f = _find!;
        int n = Hits().Count, at = HitAt();
        f.Say(done ?? (f.What.Text.Length == 0 ? "" : n == 0 ? "Not found" : at >= 0 ? $"{at + 1} of {n}" : $"{n} found"), n > 0, n > 0 && Writable);
    }

    private void FindNext(bool back)
    {
        if (_find == null || _find.What.Text.Length == 0) { OpenFind(_finds && _find!.Replacing); return; }
        ShowHit(TextFind.Next(Hits(), back ? _box.SelectionStart : _box.SelectionStart + _box.SelectionLength, back));
    }

    private void ShowHit(int hit)
    {
        if (hit < 0) _box.Select(_box.SelectionStart, 0);
        else
        {
            try
            {
                During(Own.Making, () =>      // (nothing on the way is a place of the cursor)
                {
                    _showing = Hits()[hit];
                    Restyle();      // (first: the box moves a selection beside hidden text)
                    _box.Select(_showing, _find!.What.Text.Length);
                    _box.BringInSight();
                });
            }
            finally { _showing = -1; }
            Invalidate(Strip); UpdateBar(); PlaceRules();
        }
        CountHits();
    }

    // The selected hit, then on to the next one; when none is selected only that. All: every hit, as one step that Ctrl+Z takes back.
    private void ReplaceHit(bool all)
    {
        if (_find is not { } f || !Writable) return;
        var hits = Hits(); int at = HitAt(), count = hits.Count;
        if (!all && at < 0) { FindNext(false); return; }
        if (TextFind.Replace(_box.Text, all ? hits : new() { hits[at] }, f.What.Text.Length, f.With.Text, _markdown ? Lines() : null) is not { } c) return;
        Make(c);
        _replaced = true;
        if (all) { _box.BringInSight(); CountHits($"{count} replaced"); }
        else ShowHit(TextFind.Next(Hits(), c.SelStart, false));
    }

    // The keys while the bar has them.
    private bool FindKey(Keys key)
    {
        var f = _find!;
        switch (key)
        {
            case Keys.Escape: CloseFind(); return true;
            case Keys.Enter when f.With.Input.Focused: ReplaceHit(false); return true;
            case Keys.Control | Keys.Enter when f.Replacing: ReplaceHit(true); return true;
            case Keys.Enter or Keys.F3: FindNext(false); return true;
            case Keys.Shift | Keys.Enter or (Keys.Shift | Keys.F3): FindNext(true); return true;
            case Keys.Tab or (Keys.Shift | Keys.Tab):
                var to = f.Replacing && f.What.Input.Focused ? f.With : f.What;
                to.Input.Focus(); to.Input.SelectAll();
                return true;
            case Keys.Control | Keys.F: OpenFind(false); return true;
            case Keys.Control | Keys.H: OpenFind(true); return true;
            case Keys.Control | Keys.Z when _replaced: AsItWas(() => _box.Undo()); CountHits(); return true;
            case Keys.Control | Keys.S: _ = Save(); return true;
        }
        return false;
    }

    private sealed class FindBar : Control
    {
        public readonly FieldBox What = new(), With = new();
        public event Action? Typed, Closed, Entered, Switched;
        public event Action<bool>? Next, Replace;      // back; all

        private readonly RoundButton _case = new() { Text = "Aa" }, _prev = new() { Text = "\uE70E" }, _next = new() { Text = "\uE70D" }, _close = new() { Text = "\uE8BB" }, _switch = new() { Text = "\uE8AB" };
        private readonly RoundButton _one = new() { Text = "Replace" }, _all = new() { Text = "Replace all" };
        private readonly ToolTip _tip = new() { InitialDelay = 300, ReshowDelay = 100 };
        private Rectangle _rCount;
        private string _count = "";
        private bool _replacing, _canReplace;

        public bool MatchCase => _case.On;
        public bool Replacing { get => _replacing; set { _replacing = value; With.Visible = _one.Visible = _all.Visible = _switch.On = value; Fit(); } }
        public bool CanReplace { set { _switch.Visible = _canReplace = value; if (!value) Replacing = false; PerformLayout(); } }

        public FindBar()
        {
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Default;
            Controls.AddRange([What, With, _switch, _case, _prev, _next, _close, _one, _all]);
            What.Input.TextChanged += (_, _) => Typed?.Invoke();
            Cue(What, "Find"); Cue(With, "Replace with");
            foreach (var f in new[] { What, With }) { f.Input.GotFocus += (_, _) => Entered?.Invoke(); f.Input.LostFocus += (_, _) => { if (IsHandleCreated) BeginInvoke(() => Entered?.Invoke()); }; }      // (once it is known who has the keys)
            On(_case, "Match case", () => { _case.On = !_case.On; Typed?.Invoke(); });
            On(_switch, "Replace (Ctrl+H)", () => Switched?.Invoke());
            On(_prev, "Previous (Shift+Enter)", () => Next?.Invoke(true));
            On(_next, "Next (Enter)", () => Next?.Invoke(false));
            On(_close, "Close (Esc)", () => Closed?.Invoke());
            On(_one, "Replace this one, go to the next (Enter in the lower field)", () => Replace?.Invoke(false));
            On(_all, "Replace every one (Ctrl+Enter)", () => Replace?.Invoke(true));
            Gfx.StyleTip(_tip, () => Ui.Font(Px(12)), Px);
            Colors(); Twin.Theme.Changed += Colors;
        }

        protected override void Dispose(bool disposing) { if (disposing) { Twin.Theme.Changed -= Colors; _tip.Dispose(); } base.Dispose(disposing); }

        private int Px(float v) => (int)Math.Round(v * DeviceDpi / 96f);
        private void Colors() { BackColor = Twin.Theme.P.Back; Invalidate(true); }
        private static void Cue(FieldBox f, string hint) => f.Input.HandleCreated += (_, _) => SendMessage(f.Input.Handle, 0x1501 /* EM_SETCUEBANNER */, 1, hint);

        // A button does its work and gives the keys to the upper field.
        private void On(RoundButton b, string tip, Action run)
        {
            b.TabStop = false;
            _tip.SetToolTip(b, tip);
            b.Click += (_, _) => { if (b != _close) What.Input.Focus(); run(); };
        }

        public void Say(string count, bool some, bool writable)
        {
            if (_count != count) { _count = count; Invalidate(_rCount); }
            _prev.Enabled = _next.Enabled = some;
            _one.Enabled = _all.Enabled = writable;
        }

        private void Fit()
        {
            int want = Px(_replacing ? 72 : 38);
            if (Height != want) Height = want;
            PerformLayout();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Fonts(); }
        protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); Fonts(); }

        private void Fonts()
        {
            Font text = Ui.Font(13f * DeviceDpi / 96f), icons = Ui.IconFont(Px(11));
            foreach (var c in new Control[] { What, With, _case, _one, _all }) c.Font = text;
            foreach (var c in new Control[] { _switch, _prev, _next, _close }) c.Font = icons;
            Fit();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int h = Px(28), gap = Px(4), top = Px(3), x = Width - Px(4);
            foreach (var b in new[] { _close, _next, _prev, _case, _switch })
            {
                if (b == _switch && !_canReplace) continue;
                x -= h; b.SetBounds(x, top, h, h); x -= gap;
            }
            int count = Math.Min(Px(84), Math.Max(0, x - Px(120)));
            _rCount = new Rectangle(x - count, top, count, h);
            What.SetBounds(Px(4), top, Math.Max(Px(40), _rCount.X - gap - Px(4)), h);
            int all = Px(88), one = Px(68), low = top + h + Px(6);
            _all.SetBounds(Width - Px(4) - all, low, all, h);
            _one.SetBounds(_all.Left - gap - one, low, one, h);
            With.SetBounds(Px(4), low, Math.Max(Px(40), Math.Min(What.Width, _one.Left - gap - Px(4))), h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var p = Twin.Theme.P;
            e.Graphics.Clear(BackColor);
            TextRenderer.DrawText(e.Graphics, _count, What.Font, _rCount, p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            Gfx.Line(e.Graphics, p.Stroke, Px(4), Height - 1, Width - Px(4), Height - 1);
        }
    }
}
