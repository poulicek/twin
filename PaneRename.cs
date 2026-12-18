namespace Twin;

// Rename with variables ("[Name] [C:3].[E]"): suggestions while a "[" is open (Up / Down + Enter apply one), a live preview of the
// resulting name(s), and the same editor for several marked items at once.
internal sealed partial class PaneView
{
    private List<Entry>? _rnTargets;                  // several marked items; null = one item
    private Entry? _rnItem;                           // the one item, whatever is under the cursor by the time of Enter
    private bool _rnActive;
    private RenamePopup? _rnPop;
    private List<RenameMask.Var> _rnSugg = new();
    private int _rnSel = -1, _rnTok = -1;

    // The remembered names (the same as for new items), as they read for renaming: the item keeps its extension ("[Name] [D].[E]").
    public Func<(List<string> Folders, List<string> Files)>? Patterns;
    public sealed record RnPat(string Show, List<(string Text, bool Folder)> From);
    private List<RnPat> _rnPats = new();
    private int _rnPatSel = -1;
    private string _rnPatText = "", _rnPatPick = "";      // what applying the picked one put in the editor; the picked one
    private bool ShowingPats => _newEntry == null && _rnSugg.Count == 0 && _rnPats.Count > 0;

    private List<RnPat> RnPatterns()
    {
        var l = new List<RnPat>();
        if (Patterns?.Invoke() is not var (folders, files)) return l;
        foreach (var (text, folder) in folders.Select(t => (t, true)).Concat(files.Select(t => (t, false))))
        {
            var show = NamePatterns.ForRename(text);
            if (l.FirstOrDefault(x => x.Show.Equals(show, StringComparison.OrdinalIgnoreCase)) is { } same) same.From.Add((text, folder));
            else l.Add(new(show, new() { (text, folder) }));
        }
        return l;
    }

    // Up / Down walk the remembered names (when no "[" list is open); the name is put in the editor with its [Name] selected.
    private void ApplyRnPattern(int i)
    {
        if (i < 0 || i >= _rnPats.Count) return;
        var row = _rnPats[i]; _rnPatSel = i; _rnPatPick = row.Show; _rnPatText = row.Show;
        _edit.Text = row.Show;
        var (st, len) = NamePatterns.Selection(row.Show, false); _edit.Select(st, len);
        UpdateRn();
    }

    private void ForgetRnPattern(int i)
    {
        if (i < 0 || i >= _rnPats.Count) return;
        var row = _rnPats[i]; _rnPats.RemoveAt(i); _rnPatSel = -1;
        foreach (var (text, folder) in row.From) PatternForgotten?.Invoke(text, folder);
        UpdateRn();
        BeginInvoke(() => { if (_edit.Visible && !_edit.Focused) _edit.Focus(); });
    }

    // What was typed for renaming, as a pattern to remember (null = nothing); without the extension, which is the item's own.
    private void RememberRename(string typed, bool folder, string? pick = null)
    {
        pick ??= _rnPatPick;
        if (NamePatterns.Of(typed, pick.Length > 0 ? pick : null) is { } p && NamePatterns.Strip(p) is { Length: > 0 } s) PatternUsed?.Invoke(s, folder);
    }

    private void InitRename()
    {
        _edit.TextChanged += (_, _) => UpdateRn();
        _edit.KeyUp += (_, _) => UpdateRn();
        _edit.MouseUp += (_, _) => UpdateRn();
    }

    // (also while a new item is being named: the same variables, with the list of types instead of the preview when no "[" is open)
    private bool RnActive => _rnActive && _renaming && _edit.Visible && (_newEntry == null || _ncAll != null);

    // F2 with more than one marked item
    private void BeginMultiRename(List<Entry> targets)
    {
        CancelEdit(false);
        _rnTargets = targets; _renaming = true; EnsureVisible();
        int y = RowsTop + (_cursor - _top) * _rowH;
        ShowEdit(new Rectangle(Px(30), y, Math.Max(Px(120), _xNameEnd - Px(34)), _rowH));
        _edit.Text = "[Name].[E]"; _edit.SelectAll();
        StartRnUi();
    }

    private void StartRnUi()
    {
        _rnActive = true; _rnSel = -1; _rnPatSel = -1; _rnPatPick = ""; _rnPats = _newEntry == null ? RnPatterns() : new();
        _rnPop ??= new RenamePopup();
        _rnPop.Picked -= RnPicked; _rnPop.Picked += RnPicked;
        _rnPop.Forget -= RnForget; _rnPop.Forget += RnForget;
        if (_newEntry == null) _rnPop.Show(FindForm());
        UpdateRn();
    }

    private void EndRnUi()
    {
        _rnActive = false; _rnTargets = null; _rnSel = -1; _rnSugg = new(); _rnPats = new(); _rnPatSel = -1; _rnPatPick = "";
        if (_rnPop != null) { _rnPop.Picked -= RnPicked; _rnPop.Forget -= RnForget; _rnPop.Hide(); }
    }

    private string RnFolder(Entry e) => System.IO.Path.GetDirectoryName(PathOf(e)) ?? _path;

    private List<string> RnNames(List<Entry> items, string mask)
    {
        var l = new List<string>(items.Count);
        for (int i = 0; i < items.Count; i++) l.Add(RenameMask.Expand(mask, items[i], RnFolder(items[i]), i).Trim());
        return l;
    }

    private List<Renaming.Item> RnPlan(List<Entry> items, List<string> names) => items.Select((e, i) => new Renaming.Item(PathOf(e), e.IsDir, names[i])).ToList();

    private void UpdateRn()
    {
        if (!RnActive || _rnPop == null) return;
        string text = _edit.Text; int caret = Math.Clamp(_edit.SelectionStart, 0, text.Length);
        if (_rnPatSel >= 0 && text != _rnPatText) _rnPatSel = -1;      // typed over
        // suggestions: the caret sits in an open "[..."
        var sugg = new List<RenameMask.Var>();
        _rnTok = -1;
        int lb = caret > 0 ? text.LastIndexOf('[', caret - 1) : -1;
        if (lb >= 0 && !text.AsSpan(lb, caret - lb).Contains(']'))
        {
            _rnTok = lb;
            string typed = text.Substring(lb, caret - lb);
            sugg = (_newEntry == null ? RenameMask.Vars : RenameMask.NewVars).Where(v => v.Token.StartsWith(typed, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        if (!sugg.SequenceEqual(_rnSugg)) _rnSel = -1;
        _rnSugg = sugg;
        if (_rnSel >= sugg.Count) _rnSel = -1;
        if (_newEntry != null) { UpdateNewPops(); return; }
        // preview
        var prev = new List<RenamePopup.Prev>(); int more = 0; string hint = "";
        if (_rnTargets != null)
        {
            var names = RnNames(_rnTargets, text);
            string Full(int i) => RnFolder(_rnTargets[i]) + "\\" + names[i];
            var dup = names.Select((_, i) => Full(i)).GroupBy(x => x, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            int shown = Math.Min(6, names.Count);
            for (int i = 0; i < shown; i++)
            {
                bool bad = names[i].Length == 0 || names[i].IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || dup.Contains(Full(i));
                prev.Add(new(_rnTargets[i].Name, names[i], bad));
            }
            more = names.Count - shown;
        }
        else if (_rnItem is { } cur && text.Trim() != cur.Name && RenameMask.HasVars(text))
        {
            var n = RenameMask.Expand(text, cur, RnFolder(cur), 0).Trim();
            prev.Add(new(cur.Name, n, n.Length == 0 || n.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0));
        }
        else hint = "Type [ for variables:  [Name]   [E] extension   [C] counter   [D] date";
        _rnPop.SetState(sugg, _rnSel, prev, more, hint, sugg.Count == 0 ? _rnPats.Select(p => p.Show).ToList() : new(), _rnPatSel);
        _rnPop.PlaceAt(_edit.RectangleToScreen(_edit.ClientRectangle), Px(380));
    }

    // A new item: the variables while a "[" is open, else the types; both show the name that comes out.
    private void UpdateNewPops()
    {
        if (_pop == null || _rnPop == null) return;
        string text = _edit.Text, note = NewHint; bool bad = false;
        if (NewVars(text)) { var n = ResolveNew(text).Name; bad = NewName.Problem(text, n) != null; note = "\u2192  " + (n.Length == 0 ? "(empty)" : n); }
        var at = _edit.RectangleToScreen(_edit.ClientRectangle);
        bool vars = _rnSugg.Count > 0;
        if (vars && note == NewHint) note = "";
        if (vars) { _rnPop.SetState(_rnSugg, _rnSel, new(), 0, note); _rnPop.PlaceAt(at, Px(380)); }
        else { _pop.SetNote(note, bad); _pop.PlaceAt(at, Px(300)); }
        Form show = vars ? _rnPop : _pop, hide = vars ? _pop : _rnPop;
        if (!show.Visible) show.Show(FindForm());
        if (hide.Visible) hide.Hide();
    }

    private void RnPicked(int i) { if (ShowingPats) ApplyRnPattern(i); else ApplySugg(i); }
    private void RnForget(int i) { if (ShowingPats) ForgetRnPattern(i); }

    private void ApplySugg(int i)
    {
        if (i < 0 || i >= _rnSugg.Count || _rnTok < 0) return;
        string text = _edit.Text; int caret = Math.Clamp(_edit.SelectionStart, 0, text.Length);
        string tok = _rnSugg[i].Token; int at = _rnTok;      // (setting the text runs UpdateRn, which changes _rnTok)
        _edit.Text = text[..at] + tok + text[caret..];
        _edit.SelectionStart = at + tok.Length; _edit.SelectionLength = 0;
        _rnSel = -1;
        UpdateRn();
    }

    // keys for the editor; true = handled
    private bool RnKey(KeyEventArgs e)
    {
        if (RnActive && ShowingPats && !e.Alt && !e.Control)
        {
            int n = _rnPats.Count;
            if (e.KeyCode is Keys.Up or Keys.Down) { ApplyRnPattern(e.KeyCode == Keys.Down ? (_rnPatSel + 1) % n : (_rnPatSel <= 0 ? n - 1 : _rnPatSel - 1)); return true; }
            if (e.KeyCode == Keys.Delete && e.Shift && _rnPatSel >= 0) { ForgetRnPattern(_rnPatSel); return true; }
        }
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

    // The items have their new names on disk: a folder is read again; search results stay open and only
    // show the new names (also when they no longer match the search), so the cursor and the marks stay where they are.
    private void Renamed(List<(Entry E, string New)> items)
    {
        foreach (var (e, name) in items)
        {
            string old = System.IO.Path.Combine(e.Folder ?? "", e.Name), now = System.IO.Path.Combine(e.Folder ?? "", name);
            e.Rename(name);      // the cursor and the marks stay on it
            if (!InResults || !e.IsDir) continue;
            foreach (var x in _items)      // hits inside a renamed folder
                if (x.Folder is { } f && (f.Equals(old, StringComparison.OrdinalIgnoreCase) || f.StartsWith(old + "\\", StringComparison.OrdinalIgnoreCase))) x.Folder = now + f[old.Length..];
        }
        if (!InResults) { _nav.Refresh(renamed: true); return; }
        if (_again != null) StartSearch(true);      // the new hits may still have the old names
        else if (_sPump.Enabled && items.Count > 0) _focusHit = PathOf(items[0].E);      // stay on it when the finished list is sorted
        Invalidate();
    }

    // OneDrive: each rename is a request; when one is refused the ones done are renamed back (Renaming.Run)
    private async Task RenameOnlineMany(List<Entry> targets, List<string> names, List<Renaming.Item> plan)
    {
        using var busy = Busy("Renaming…");
        try
        {
            await Task.Run(() => Renaming.Run(plan, (from, to, _) => OnlineDrive.Rename(from, System.IO.Path.GetFileName(to))));
            Renamed(targets.Select((e, i) => (e, names[i])).ToList());
        }
        catch (Exception ex) { ShowMessage(ex.Message); Refresh2(); }
    }

    // Enter in multi mode: all of them or, when one is in use, none
    private bool CommitMulti(List<Entry> targets, string mask)
    {
        var names = RnNames(targets, mask);
        var plan = RnPlan(targets, names);
        HashSet<string>? taken = InOnline ? _items.Where(x => !x.IsUp).Select(x => PathOf(x)).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
        if (Renaming.Problem(plan, taken == null ? null : p => taken.Contains(p)) is { } problem) { ShowMessage(problem); return false; }
        RememberRename(_edit.Text, targets.All(t => t.IsDir));
        _closing = true; try { _edit.Visible = false; } finally { _closing = false; }
        EndRnUi(); Focus(); _nav.Release();
        if (InOnline) { _ = RenameOnlineMany(targets, names, plan); return true; }
        try
        {
            using (FolderWatch.LetGo(plan.Select(i => i.Path).ToList())) Renaming.Run(plan);
            Renamed(targets.Select((e, i) => (e, names[i])).ToList());
        }
        catch (Exception ex) { ShowMessage(ex.Message); Refresh2(); }
        return true;
    }
}
