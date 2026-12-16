namespace Twin;

// Rename with variables ("[N] [C:3].[E]"): suggestions while a "[" is open (Up / Down + Enter apply one), a live preview of the
// resulting name(s), and the same editor for several marked items at once.
internal sealed partial class PaneView
{
    private List<Entry>? _rnTargets;                  // several marked items; null = the item under the cursor
    private bool _rnActive;
    private RenamePopup? _rnPop;
    private List<RenameMask.Var> _rnSugg = new();
    private int _rnSel = -1, _rnTok = -1;

    private void InitRename()
    {
        _edit.TextChanged += (_, _) => UpdateRn();
        _edit.KeyUp += (_, _) => UpdateRn();
        _edit.MouseUp += (_, _) => UpdateRn();
    }

    private bool RnActive => _rnActive && _renaming && _newEntry == null && _edit.Visible;

    // F2 with more than one marked item
    private void BeginMultiRename(List<Entry> targets)
    {
        CancelEdit(false);
        _rnTargets = targets; _renaming = true;
        int y = RowsTop + (_cursor - _top) * _rowH;
        ShowEdit(new Rectangle(Px(30), y, Math.Max(Px(120), _xNameEnd - Px(34)), _rowH));
        _edit.Text = "[N].[E]"; _edit.SelectAll();
        StartRnUi();
    }

    private void StartRnUi()
    {
        _rnActive = true; _rnSel = -1;
        _rnPop ??= new RenamePopup();
        _rnPop.Picked -= RnPicked; _rnPop.Picked += RnPicked;
        _rnPop.Show(FindForm());
        UpdateRn();
    }

    private void EndRnUi()
    {
        _rnActive = false; _rnTargets = null; _rnSel = -1; _rnSugg = new();
        if (_rnPop != null) { _rnPop.Picked -= RnPicked; _rnPop.Hide(); }
    }

    private string RnFolder(Entry e) => System.IO.Path.GetDirectoryName(PathOf(e)) ?? _path;

    private List<string> RnNames(List<Entry> items, string mask)
    {
        var l = new List<string>(items.Count);
        for (int i = 0; i < items.Count; i++) l.Add(RenameMask.Expand(mask, items[i], RnFolder(items[i]), i).Trim());
        return l;
    }

    // first problem with the planned names, or null
    private string? RnProblem(List<Entry> items, List<string> names)
    {
        var inv = System.IO.Path.GetInvalidFileNameChars();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var current = new HashSet<string>(items.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < names.Count; i++)
        {
            var n = names[i];
            if (n.Length == 0) return $"Empty name for \"{items[i].Name}\"";
            if (n.IndexOfAny(inv) >= 0) return $"Invalid characters in \"{n}\"";
            if (!seen.Add(n)) return $"\"{n}\" would be used twice";
            if (!current.Contains(n) && (File.Exists(System.IO.Path.Combine(RnFolder(items[i]), n)) || Directory.Exists(System.IO.Path.Combine(RnFolder(items[i]), n))))
                return $"\"{n}\" already exists";
        }
        return null;
    }

    private void UpdateRn()
    {
        if (!RnActive || _rnPop == null) return;
        string text = _edit.Text; int caret = Math.Clamp(_edit.SelectionStart, 0, text.Length);
        // suggestions: the caret sits in an open "[..."
        var sugg = new List<RenameMask.Var>();
        _rnTok = -1;
        int lb = caret > 0 ? text.LastIndexOf('[', caret - 1) : -1;
        if (lb >= 0 && !text.AsSpan(lb, caret - lb).Contains(']'))
        {
            _rnTok = lb;
            string typed = text.Substring(lb, caret - lb);
            sugg = RenameMask.Vars.Where(v => v.Token.StartsWith(typed, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        if (!sugg.SequenceEqual(_rnSugg)) _rnSel = -1;
        _rnSugg = sugg;
        if (_rnSel >= sugg.Count) _rnSel = -1;
        // preview
        var prev = new List<RenamePopup.Prev>(); int more = 0; string hint = "";
        if (_rnTargets != null)
        {
            var names = RnNames(_rnTargets, text);
            var dup = names.GroupBy(x => x, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            int shown = Math.Min(6, names.Count);
            for (int i = 0; i < shown; i++)
            {
                bool bad = names[i].Length == 0 || names[i].IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || dup.Contains(names[i]);
                prev.Add(new(_rnTargets[i].Name, names[i], bad));
            }
            more = names.Count - shown;
        }
        else if (Current is { } cur && RenameMask.HasVars(text))
        {
            var n = RenameMask.Expand(text, cur, RnFolder(cur), 0).Trim();
            prev.Add(new(cur.Name, n, n.Length == 0 || n.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0));
        }
        else hint = "Type [ for variables:  [N] name   [E] extension   [C] counter   [D] date";
        _rnPop.SetState(sugg, _rnSel, prev, more, hint);
        _rnPop.PlaceAt(_edit.RectangleToScreen(_edit.ClientRectangle), Px(380));
    }

    private void RnPicked(int i) => ApplySugg(i);

    private void ApplySugg(int i)
    {
        if (i < 0 || i >= _rnSugg.Count || _rnTok < 0) return;
        string text = _edit.Text; int caret = Math.Clamp(_edit.SelectionStart, 0, text.Length);
        string tok = _rnSugg[i].Token;
        _edit.Text = text[.._rnTok] + tok + text[caret..];
        _edit.SelectionStart = _rnTok + tok.Length; _edit.SelectionLength = 0;
        _rnSel = -1;
        UpdateRn();
    }

    // keys for the editor; true = handled
    private bool RnKey(KeyEventArgs e)
    {
        if (!RnActive || _rnSugg.Count == 0 || e.Alt || e.Control) return false;
        if (e.KeyCode is Keys.Up or Keys.Down)
        {
            int n = _rnSugg.Count;
            _rnSel = e.KeyCode == Keys.Down ? (_rnSel + 1) % n : (_rnSel <= 0 ? n - 1 : _rnSel - 1);
            UpdateRn();
            return true;
        }
        if (e.KeyCode == Keys.Enter && _rnSel >= 0) { ApplySugg(_rnSel); return true; }
        return false;
    }

    // The items have their new names on disk: a folder is read again with the cursor on the first one; search results stay open and only
    // show the new names (also when they no longer match the search), so the cursor and the marks stay where they are.
    private void Renamed(List<(Entry E, string New)> items)
    {
        if (!_sShowing) { Navigate(_path, items.Count > 0 ? items[0].New : null, false); return; }
        foreach (var (e, name) in items)
        {
            string old = System.IO.Path.Combine(e.Folder ?? "", e.Name), now = System.IO.Path.Combine(e.Folder ?? "", name);
            e.Rename(name);
            if (!e.IsDir) continue;
            foreach (var x in _items)      // hits inside a renamed folder
                if (x.Folder is { } f && (f.Equals(old, StringComparison.OrdinalIgnoreCase) || f.StartsWith(old + "\\", StringComparison.OrdinalIgnoreCase))) x.Folder = now + f[old.Length..];
        }
        Invalidate();
    }

    // Enter in multi mode: validate, then rename (two steps through temporary names when new names collide with old ones)
    private bool CommitMulti(List<Entry> targets, string mask)
    {
        var names = RnNames(targets, mask);
        var problem = RnProblem(targets, names);
        if (problem != null) { ShowMessage(problem); return false; }
        _closing = true; try { _edit.Visible = false; } finally { _closing = false; }
        EndRnUi(); Focus();
        var pairs = targets.Select((e, i) => (E: e, New: names[i])).Where(p => !string.Equals(p.New, p.E.Name, StringComparison.Ordinal)).ToList();
        try
        {
            var olds = new HashSet<string>(pairs.Select(p => p.E.Name), StringComparer.OrdinalIgnoreCase);
            bool overlap = pairs.Any(p => olds.Contains(p.New) && !string.Equals(p.New, p.E.Name, StringComparison.OrdinalIgnoreCase));
            void Mv(Entry e, string src, string dst) { if (e.IsDir) Directory.Move(src, dst); else File.Move(src, dst); }
            if (overlap)
            {
                var tmp = new List<(Entry E, string Tmp, string New)>();
                foreach (var p in pairs)
                {
                    var t = System.IO.Path.Combine(RnFolder(p.E), Guid.NewGuid().ToString("N") + ".twin-rename");
                    Mv(p.E, PathOf(p.E), t); tmp.Add((p.E, t, p.New));
                }
                foreach (var t in tmp) Mv(t.E, t.Tmp, System.IO.Path.Combine(RnFolder(t.E), t.New));
            }
            else foreach (var p in pairs) Mv(p.E, PathOf(p.E), System.IO.Path.Combine(RnFolder(p.E), p.New));
            if (!_sShowing) foreach (var n in names) _pending.Add((_path, n));      // keep the marks over the reload
            Renamed(targets.Select((e, i) => (e, names[i])).ToList());
        }
        catch (Exception ex) { ShowMessage(ex.Message); Refresh2(); }
        return true;
    }
}
