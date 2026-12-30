using System.Text.RegularExpressions;

namespace Twin;

// TextEditor: finding and replacing (TextFind) in a bar above the text, which takes the place of the host's header (Head). Ctrl+F opens it (a content search opens it with its text: Seek), Ctrl+H (or its button) adds
// the replacing row; Enter / F3 the next hit, with Shift the one before, Esc closes the bar. All hits are coloured (TextEditor.Hits). The hit is the box's selection; hidden marks of its line are shown, as on the cursor's line.
internal sealed partial class TextEditor
{
    private FindBar? _find;
    private List<int> _hits = new();
    private List<int> _lengths = new();      // of each hit
    private (string Text, string What, bool Case, Regex? Pattern) _hitsOf = ("", "", false, null);
    private string _sought = "";      // the text of a content search, to be shown in the text (Seek)
    private Regex? _pattern;          // what it finds besides its letters; gone as soon as other words are looked for
    private bool _finds;            // the bar is open
    private bool _replaced;         // Ctrl+Z in the bar means the replacing, not the typing in its field
    private int _showing = -1;      // the hit about to be selected: its line shows its marks first

    private int _head;              // the height of the host's header, over which this control lies
    private Size _corner;           // the host's buttons at its right end

    private int BarHeight => _finds ? _find!.Height : _head;
    public bool Finds => _finds;

    // The host draws its header in the top of this control: all of it is left out, while the bar is open only the corner with the host's buttons. The text does
    // not move when the bar opens.
    public void Head(int height, Size corner)
    {
        if ((height, corner) == (_head, _corner)) return;
        (_head, _corner) = (height, corner);
        PerformLayout();
    }

    private void CutHead()
    {
        var old = Region;
        if (_head == 0) { if (old != null) { Region = null; old.Dispose(); } return; }
        var seen = new Region(new Rectangle(0, 0, Width, Height));
        seen.Exclude(_finds ? new Rectangle(Width - _corner.Width, 0, _corner.Width, _corner.Height) : new Rectangle(0, 0, Width, _head));
        Region = seen;
        old?.Dispose();
    }

    public void ToggleFind() { if (_finds) CloseFind(); else OpenFind(false); }

    private bool Finding => _finds && _find!.ContainsFocus;

    // The text of the content search that found this file ("" = none): the bar is open with it and goes to the first hit, without taking the keys. It is told again
    // after another file is shown; a bar that it opened closes when the search is over.
    public void Seek(string words)
    {
        bool was = _sought.Length > 0;
        _sought = words;
        if (words.Length > 0) ShowSought();
        else if (was && _finds && !_find!.ContainsFocus) CloseFind();
    }

    private void ShowSought()
    {
        if (_sought.Length == 0 || _loading) return;      // (Open asks again once the text is in)
        MakeFind();
        _box.Select(0, 0);
        _find!.What.Text = _sought;      // (Typed: the first hit)
        _pattern = Search.LinePattern(_sought);
        if (Hits().Count == 0) { if (!_finds) _pattern = null; else if (!_find.ContainsFocus) CloseFind(); return; }      // found by its name: nothing to mark
        _find.CanReplace = Writable;
        _find.Visible = _finds = true;
        PerformLayout(); Invalidate();
        ShowHit(TextFind.Next(Hits(), 0, false));
        Relook(Anew.Light);
        StatusChanged?.Invoke();
    }

    private void MakeFind()
    {
        if (_find == null)
        {
            _find = new FindBar { Visible = false };
            _find.Typed += () => { _replaced = false; _pattern = null; ShowHit(TextFind.Next(Hits(), _box.SelectionStart, false)); };
            _find.Next += FindNext;
            _find.Replace += ReplaceHit;
            _find.Switched += () => OpenFind(!_find.Replacing);
            _find.Entered += () => { Restyle(); StatusChanged?.Invoke(); };
            Controls.Add(_find);
        }
    }

    public void OpenFind(bool replace)
    {
        MakeFind();
        if (!_find!.ContainsFocus && _box.SelectedText is { Length: > 0 } words && !words.Contains('\n') && !words.Contains('\t') && HitAt() < 0) _find.What.Text = words;
        _find.CanReplace = Writable;
        if (!replace && _find.With.ContainsFocus) _find.What.Input.Focus();      // (first: a hidden field would hand the keys to anybody)
        _find.Replacing = replace && Writable;
        _find.Visible = _finds = true;
        PerformLayout(); Invalidate();
        var field = replace && _find.Replacing && _find.What.Text.Length > 0 ? _find.With : _find.What;
        field.Input.Focus(); field.Input.SelectAll();
        CountHits();
        StatusChanged?.Invoke();
    }

    private void CloseFind()
    {
        if (!_finds) return;
        var f = _find!;
        if (f.ContainsFocus) _box.Focus();      // (first: a hidden control would hand the keys to anybody)
        if (!Edits && HitAt() >= 0) _box.Select(_box.SelectionStart, 0);      // (only read: the selected hit is part of the highlighting; edited, it is where one goes on)
        f.Visible = _finds = false; _pattern = null;
        PerformLayout(); Invalidate(); Restyle(); Light(); PlaceRules();
        StatusChanged?.Invoke();
    }

    // `text`: the box's, where it is at hand (asked for, the box makes a copy of all of it).
    private List<int> Hits(string? text = null)
    {
        var now = (Text: text ?? _box.Text, What: _find?.What.Text ?? "", Case: _find?.MatchCase == true, Pattern: _pattern);
        if (now != _hitsOf)
        {
            _hitsOf = now;
            var lines = Lines();
            if (now.Pattern is { } p)
            {
                var found = TextFind.Matches(now.Text, now.What, p, lines);
                (_hits, _lengths) = (found.Select(h => h.At).ToList(), found.Select(h => h.Length).ToList());
            }
            else
            {
                _hits = TextFind.All(now.Text, now.What, now.Case, lines);
                _lengths = Enumerable.Repeat(now.What.Length, _hits.Count).ToList();
            }
        }
        return _hits;
    }

    // The number of the hit that is selected, -1 = the selection is none.
    private int HitAt()
    {
        if (_box.SelectionLength == 0) return -1;
        int i = Hits().BinarySearch(_box.SelectionStart);
        return i >= 0 && _lengths[i] == _box.SelectionLength ? i : -1;
    }

    private void CountHits(string? done = null)
    {
        Light();
        if (!_finds || _filling || _making) return;
        var f = _find!;
        int n = Hits().Count, at = HitAt();
        f.Say(done ?? (f.What.Text.Length == 0 ? "" : n == 0 ? "Not found" : at >= 0 ? $"{at + 1} of {n}" : $"{n} found"), n > 0, n > 0 && Writable && _pattern == null);
        Invalidate(Strip);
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
                    ShowPlace(_showing);
                    Restyle();      // (first: the box moves a selection beside hidden text)
                    _box.Select(_showing, _lengths[hit]);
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
        if (_find is not { } f || !Writable || _pattern != null) return;      // (a pattern's hits are only found)
        var hits = Hits(); int at = HitAt(), count = hits.Count;
        if (!all && at < 0) { FindNext(false); return; }
        if (TextFind.Replace(_box.Text, all ? hits : new() { hits[at] }, f.What.Text.Length, f.With.Text, Lines()) is not { } c) return;
        Make(c);
        _replaced = true;
        if (all) { _box.BringInSight(); CountHits($"{count} replaced"); }
        else ShowHit(TextFind.Next(Hits(), c.SelStart, false));
    }

    // The keys while the bar has them.
    internal bool FindKey(Keys key)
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
            case Keys.Control | Keys.Z when _replaced: UndoRedo(_box.Undo); CountHits(); return true;
            case Keys.Control | Keys.S: _ = Save(); return true;
        }
        return false;
    }

    private sealed class FindBar : Control
    {
        public readonly FieldBox What = new(), With = new();
        public event Action? Typed, Entered, Switched;
        public event Action<bool>? Next, Replace;      // back; all

        private readonly RoundButton _case = new() { Text = "Aa", Flat = true }, _prev = new() { Text = "\uE70E", Flat = true }, _next = new() { Text = "\uE70D", Flat = true }, _switch = new() { Text = "\uE8AB", Flat = true };
        private readonly RoundButton _one = new() { Text = "Replace" }, _all = new() { Text = "Replace all" };
        private readonly ToolTip _tip = new() { InitialDelay = 300, ReshowDelay = 100 };
        private bool _replacing, _canReplace;
        private int _corner;

        public int Corner { set { if (_corner == value) return; _corner = value; PerformLayout(); } }      // left free at the right end of the upper row

        public bool MatchCase => _case.On;
        public bool Replacing { get => _replacing; set { _replacing = value; With.Visible = _one.Visible = _all.Visible = _switch.On = value; Fit(); } }
        public bool CanReplace { set { _switch.Visible = _canReplace = value; if (!value) Replacing = false; PerformLayout(); } }

        public FindBar()
        {
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Default;
            Controls.AddRange([What, With, _one, _all]);
            What.Controls.AddRange([_case, _switch, _prev, _next]);
            What.Input.TextChanged += (_, _) => Typed?.Invoke();
            Cue(What, "Find"); Cue(With, "Replace with");
            foreach (var f in new[] { What, With }) { f.Input.GotFocus += (_, _) => Entered?.Invoke(); f.Input.LostFocus += (_, _) => { if (IsHandleCreated) BeginInvoke(() => Entered?.Invoke()); }; }      // (once it is known who has the keys)
            On(_case, "Match case", () => { _case.On = !_case.On; Typed?.Invoke(); });
            On(_switch, "Replace (Ctrl+H)", () => Switched?.Invoke());
            On(_prev, "Previous (Shift+Enter)", () => Next?.Invoke(true));
            On(_next, "Next (Enter)", () => Next?.Invoke(false));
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
            b.Click += (_, _) => { What.Input.Focus(); run(); };
        }

        public void Say(string count, bool some, bool writable)
        {
            What.Note = count;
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
            foreach (var c in new Control[] { _switch, _prev, _next }) c.Font = icons;
            Fit();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int h = Px(30), gap = Px(6), size = Px(28);      // (as the address box and the options in it)
            What.SetBounds(0, 0, Math.Max(Px(40), Width - _corner), h);
            int x = What.Width - Px(2);
            foreach (var b in new[] { _next, _prev, _switch, _case })
            {
                if (b == _switch && !_canReplace) continue;
                x -= size; b.SetBounds(x + Px(1), Px(4), size - Px(2), h - Px(8));
            }
            What.Reserve(What.Width - x, Math.Min(Px(84), Math.Max(0, x - Px(100))));
            int all = Px(88), one = Px(68), low = h + Px(6);
            _all.SetBounds(Width - all, low, all, h);
            _one.SetBounds(_all.Left - gap - one, low, one, h);
            With.SetBounds(0, low, Math.Max(Px(40), _one.Left - gap), h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            Gfx.Line(e.Graphics, Twin.Theme.P.Stroke, 0, Height - 1, Width, Height - 1);
        }
    }
}
