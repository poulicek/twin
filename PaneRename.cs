namespace Twin;

// Renaming in place with variables ("[Name] [C:3].[E]"), one item or several marked ones with one mask. The editing session (EditSession.cs) decides what is
// suggested, previewed and renamed; this opens the editor, shows what the session offers in the popup, and renames what Enter comes to.
internal sealed partial class PaneView
{
    private RenamePopup? _rnPop;      // the variables of an open "[", and when renaming the remembered names and the preview of the new names

    // The remembered names (the same as for new items).
    public Func<(List<string> Folders, List<string> Files)>? Patterns;

    private string RnFolder(Entry e) => System.IO.Path.GetDirectoryName(PathOf(e)) ?? _path;

    private EditSession.RenameContext RnContext(List<Entry> items)
    {
        var (folders, files) = Patterns?.Invoke() ?? (new List<string>(), new List<string>());
        return new(items, RnFolder, PathOf, () => InOnline ? _items.Where(x => !x.IsUp).Select(x => PathOf(x)).ToHashSet(StringComparer.OrdinalIgnoreCase) : null, folders, files);
    }

    // F2 with more than one marked item
    private void BeginMultiRename(List<Entry> targets)
    {
        CancelEdit(false);
        _renaming = true; EnsureVisible();
        int y = RowsTop + (_cursor - _top) * _rowH;
        ShowEdit(new Rectangle(Px(30), y, Math.Max(Px(120), _xNameEnd - Px(34)), _rowH));
        StartSession(EditSession.RenameManyItems(RnContext(targets)));
    }

    // Hands the keys of the editor to the session: its popups are wired, and what it offers is shown.
    private void StartSession(EditSession ses)
    {
        _rnPop ??= new RenamePopup();
        _rnPop.Picked -= RnPicked; _rnPop.Picked += RnPicked;
        _rnPop.Forget -= RnForget; _rnPop.Forget += RnForget;
        if (ses.Mode == EditSession.Kind.NewItem)
        {
            _pop ??= new NewPopup();
            _pop.Picked -= PopPicked; _pop.Picked += PopPicked;
            _pop.Forget -= ForgetPattern; _pop.Forget += ForgetPattern;
        }
        else if (ses.Mode != EditSession.Kind.Address) _rnPop.Show(FindForm());
        _ses = ses;
        ShowSession();
    }

    private void EndRnUi()
    {
        if (_rnPop != null) { _rnPop.Picked -= RnPicked; _rnPop.Forget -= RnForget; _rnPop.Hide(); }
    }

    // A click on a variable or, when renaming and no "[" is open, on a remembered name.
    private void RnPicked(int i)
    {
        if (_ses == null) return;
        if (_ses.View.Vars.Count > 0) _ses.PickVar(i); else _ses.PickRow(i);
        ShowSession();
    }

    private void RnForget(int i)
    {
        if (_ses == null || _ses.Mode == EditSession.Kind.NewItem) return;
        _ses.Forget(i); ShowSession();
        BeginInvoke(() => { if (_ses != null && _edit.Visible && !_edit.Focused) _edit.Focus(); });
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

    private void RenameNow(EditSession.RenameOne o)
    {
        var cur = o.Item; var text = o.NewName;
        try
        {
            if (InOnline) { _ = RenameOnline(cur, text); return; }
            var src = PathOf(cur); var dst = System.IO.Path.Combine(RnFolder(cur), text);
            using (FolderWatch.LetGo(new[] { src })) if (cur.IsDir) Directory.Move(src, dst); else File.Move(src, dst);
            Renamed(new() { (cur, text) });
        }
        catch (Exception ex) { ShowMessage(ex.Message); }
    }

    // All of them or, when one is in use, none.
    private void RenameManyNow(EditSession.RenameMany m)
    {
        var targets = m.Items.ToList();
        if (InOnline) { _ = RenameOnlineMany(targets, m.Names, m.Plan); return; }
        try
        {
            using (FolderWatch.LetGo(m.Plan.Select(i => i.Path).ToList())) Renaming.Run(m.Plan);
            Renamed(targets.Select((e, i) => (e, m.Names[i])).ToList());
        }
        catch (Exception ex) { ShowMessage(ex.Message); Refresh2(); }
    }

    // OneDrive: each rename is a request; when one is refused the ones done are renamed back (Renaming.Run)
    private async Task RenameOnlineMany(List<Entry> targets, List<string> names, List<Renaming.Item> plan)
    {
        using var busy = Busy("Renaming…");
        try
        {
            await Task.Run(() => Renaming.Run(plan, (from, to, _) => OnlineServices.Of(from).Rename(from, System.IO.Path.GetFileName(to))));
            Renamed(targets.Select((e, i) => (e, names[i])).ToList());
        }
        catch (Exception ex) { ShowMessage(ex.Message); Refresh2(); }
    }
}
