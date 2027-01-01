namespace Twin;

// PaneView: the inline editor (rename, new item, typed path); EditSession decides, this shows and carries out.
internal sealed partial class PaneView
{
    // ---- inline editing (rename / path) ---------------------------------------------------------------------------
    private void ShowEdit(Rectangle box)
    {
        // a fresh font object per use: the editor owns it, nothing else can dispose it
        _edit.Font = Ui.Font(13f * DeviceDpi / 96f);
        _edit.BackColor = Theme.P.Field; _edit.ForeColor = Theme.P.Text;
        _editBox = box;
        int h = _edit.LineHeight, pad = Px(8);
        _edit.SetBounds(box.X + pad, box.Y + (box.Height - h) / 2, Math.Max(Px(20), box.Width - 2 * pad), h);
        _edit.Visible = true; _edit.Focus();
        _nav.Hold();      // the rows stay where they are while a name is typed
        Invalidate();
    }

    // F2: the item under the cursor, or all marked items at once (one mask); marked = false renames only the cursor item
    public void BeginRename() => BeginRename(true);
    public void BeginRename(bool marked)
    {
        if (Current is not { IsItem: true, IsDrive: false } c) return;
        var several = marked && !InFavorites ? _items.Where(x => x.Sel && Selectable(x)).ToList() : new List<Entry>();      // (favorites: one name at a time)
        if (several.Count > 1) { NeedTaken(several); BeginMultiRename(several); return; }
        NeedTaken([c]);      // (a name may ask for it)
        _renaming = true; EnsureVisible();
        ShowEdit(EditRect());
        StartSession(EditSession.RenameOneItem(RnContext(new List<Entry> { c })));
    }

    private Entry? _newEntry;

    // F7: a placeholder folder row at the top of the list, named in place (Enter creates it, Esc discards it).
    public void BeginNewFolder() => BeginNewItem(new List<NewChoice> { new() { Label = "Folder", Icon = ShellIcons.FolderIcon(), IsFolder = true } });

    public List<Entry> Marked() => _list.Marked;

    // a placeholder row at the top of the list, named in place (Enter creates it, Esc discards it)
    private void BeginNew(string name)
    {
        if (_path.Length == 0) return;
        LeaveTiles();
        ForgetKept(); CancelEdit(false);
        var ne = new Entry { IsDir = true, IsNew = true, Name = name, Stem = name };
        int at = _items.Count > 0 && _items[0].IsUp ? 1 : 0;
        _list.Keep(l => l.Insert(at, ne)); _newEntry = ne; _cursor = at; _renaming = true; _qs = "";
        EnsureVisible(); Invalidate();
        int y = RowY(_cursor);
        ShowEdit(new Rectangle(Px(30), y, Math.Max(Px(120), _xNameEnd - Px(34)), _rowH));
        _edit.Text = name;
        _edit.SelectAll();
    }

    // ---- naming a new item: the editing session decides (EditSession.cs), this only shows it and carries out what Enter comes to ----
    private SessionField _field = null!;
    private EditSession? _ses => _field.Session;      // of what the inline editor names; null while it is closed
    public event Action<string, bool>? PatternUsed;      // (pattern, folder?) a new item was named with variables
    public event Action<string, bool>? PatternForgotten;      // (pattern, folder?) its × or Shift+Del
    private NewPopup? _pop;

    public void BeginNewItem(List<NewChoice> choices, IReadOnlyList<string>? folderPatterns = null, IReadOnlyList<string>? filePatterns = null)
    {
        if (_path.Length == 0) return;
        if (_lister is { } f) { f.Focus(); f.BeginNewItem(choices, folderPatterns, filePatterns); return; }      // (the list beside the tiles has rows)
        ForgetKept(); CancelEdit(false);
        string folder = _path; bool online = InOnline;
        var ses = EditSession.NewItem(new(folder, online,
            () => _list.Names(but: _newEntry),
            n => !online && new DiskPlace().Taken(folder, n),
            choices, folderPatterns ?? Array.Empty<string>(), filePatterns ?? Array.Empty<string>()));
        BeginNew(ses.Text);
        StartSession(ses);
    }

    // What the session offers, shown: the editor's text and selection, then the popups. A new item shows the types (and the type of the new row) or the
    // variables of an open "[", renaming the variables or the remembered names and the preview of the new names.
    private void ShowSession()
    {
        if (_ses == null || _rnPop == null) return;
        foreach (var (pattern, folder) in _ses.TakeForgotten()) PatternForgotten?.Invoke(pattern, folder);
        var v = _ses.View;
        _field.Write(caret: true);
        if (_ses.Mode == EditSession.Kind.Address) return;      // the text only
        var at = _edit.RectangleToScreen(_edit.ClientRectangle);
        if (_ses.Mode != EditSession.Kind.NewItem)
        {
            _rnPop.Offer(v, at, Px(380));
            return;
        }
        if (_pop == null) return;
        if (_newEntry != null && v.Shape is { } shape && (_newEntry.IsDir != shape.IsFolder || _newEntry.Ext != (shape.IsFolder ? "" : shape.Ext)))
        {
            _newEntry.IsDir = shape.IsFolder; _newEntry.Ext = shape.IsFolder ? "" : shape.Ext; Invalidate();
        }
        bool vars = v.Vars.Count > 0;
        if (vars) _rnPop.Offer(v, at, Px(380));
        else { _pop.SetItems(v.Rows.ToList(), v.RowSel); _pop.SetNote(v.Note, v.NoteBad); _pop.PlaceAt(at, Px(300)); }
        Form show = vars ? _rnPop : _pop, hide = vars ? _pop : _rnPop;
        if (!show.Visible) show.Show(FindForm());
        if (hide.Visible) hide.Hide();
    }

    // A click on the list: the name stays selected (the editor keeps the focus; after the click is through, once more, in case Windows moved it)
    private void PopPicked(int i)
    {
        if (_ses == null) return;
        _field.PickRow(i);
        BeginInvoke(() => { if (_ses != null && _edit.Visible) { if (!_edit.Focused) _edit.Focus(); var v = _ses.View; _edit.Select(v.SelStart, v.SelLen); } });
    }
    // A remembered name goes from the list and the settings; what is typed stays.
    private void ForgetPattern(int i)
    {
        if (_ses == null) return;
        _field.Forget(i);
        KeepKeys();
    }

    // The keys stay in the editor after a click on its popup (once the click is through).
    private void KeepKeys() => BeginInvoke(() => { if (_ses != null && _edit.Visible && !_edit.Focused) _edit.Focus(); });

    // The one way the editor goes, with what it shows; the session ends and the rows may move again. (Hiding it posts WhenLeft, which asks whether it is still seen.)
    private void CloseEditor(bool focus)
    {
        _edit.Visible = false;
        if (_pop != null) { _pop.Picked -= PopPicked; _pop.Hide(); }
        if (_rnPop != null) { _rnPop.Picked -= _field.PickOffered; _rnPop.Forget -= ForgetPattern; _rnPop.Hide(); }
        _field.End();
        CloseBox();
        DropNewEntry();
        if (focus) Focus();
        _nav.Release();
        Invalidate();
    }

    private void DropNewEntry()
    {
        if (_newEntry == null) return;
        var e = _newEntry; _newEntry = null;
        _list.Remove(e);
    }

    // An item just made online, in the list before the server lists it.
    private void ShowMade(Entry e, bool focus)
    {
        _list.Renew(_list.All.Append(e).ToList());
        if (focus) { _list.Focus(PaneList.Key(e)); EnsureVisible(); }
        Invalidate();
    }

    // Enter: the session says what it comes to, this carries it out.
    private void CommitSession(EditSession ses)
    {
        var outcome = ses.Commit();
        if (outcome is EditSession.Refused { KeepOpen: true } stay) { ShowMessage(stay.Message); return; }      // all or none: the editor stays to be corrected
        CloseEditor(focus: true);
        if (outcome.Remember is { } r) PatternUsed?.Invoke(r.Pattern, r.Folder);
        switch (outcome)
        {
            case EditSession.Refused refused: ShowMessage(refused.Message); break;
            case EditSession.MakeItem make: MakeNew(make); break;
            case EditSession.RenameOne one: RenameNow(one); break;
            case EditSession.RenameMany many: RenameManyNow(many); break;
            case EditSession.GoTo go: Navigate(go.Dir, go.Focus); break;
            case EditSession.OpenLink link: OnlineLinkEntered?.Invoke(this, link.Link); break;
        }
    }

    private void MakeNew(EditSession.MakeItem make)
    {
        string text = make.Name; var nc = make.Type;
        try
        {
            if (InOnline) { _ = CreateOnline(text, nc is { IsFolder: false, Make: not null } ? nc : null); return; }
            bool file = nc is { IsFolder: false };
            if (PlaceOperations.Make(Place(), _path, text, !file, file ? nc!.Pack ?? nc.Make : null) is { } refused)
            {
                ShowMessage(refused.Message);
                if (refused.Taken) { _list.Focus(text); EnsureVisible(); }
                return;
            }
            if (file && nc!.Pack != null) return;      // the archive is made in the background and announces itself
            Arrived(System.IO.Path.Combine(_path, text.Split('\\', '/')[0]));
        }
        catch (Exception ex) { ShowMessage(ex); }
    }

    public void BeginPathEdit()
    {
        if (_lister is { } f) { f.BeginPathEdit(); return; }
        if (_search) { FocusBox(); _sbox.SelectAll(); return; }
        if (NoBox()) return;
        if (!InZip)      // the address bar is the search box: the path is selected, anything else typed searches
        {
            BeginSearch(); _sbox.Text = _path; _sbox.SelectAll();
            return;
        }
        _renaming = false;
        OpenBox();
        ShowEdit(_rAddr);
        StartSession(EditSession.AddressItem(new(_path, t => Places.Resolve(t, _path))));
    }

    private void EditKey(object? s, KeyEventArgs e)
    {
        if (_ses != null && !e.Alt && !e.Control)
        {
            EditSession.EditKey? k = e.KeyCode switch { Keys.Up => EditSession.EditKey.Up, Keys.Down => EditSession.EditKey.Down, Keys.Enter => EditSession.EditKey.Enter, Keys.Delete when e.Shift => EditSession.EditKey.Forget, _ => null };
            if (k != null && _field.Key(k.Value))
            {
                e.SuppressKeyPress = true; e.Handled = true;
                if (k == EditSession.EditKey.Forget) KeepKeys();
                return;
            }
        }
        if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; CancelEdit(true); }
        else if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; CommitEdit(); }
    }

    private void CancelEdit(bool focus) { if (_edit.Visible) CloseEditor(focus); }

    // Enter in the editor: the session says what it comes to.
    private void CommitEdit() { if (_ses != null) CommitSession(_ses); }

    // file = a file type from the New list: made empty (or from its template) in a temporary folder and uploaded; null = a folder
    private async Task CreateOnline(string name, NewChoice? file = null)
    {
        var dir = _path; var place = Place();
        if (PlaceOperations.Vet(place, dir, name) is { } refused) { ShowMessage(refused.Message); return; }
        var made = _made.Add(dir, name, file == null);
        if (!InResults) ShowMade(made.E, focus: true);
        using var busy = Busy(file == null ? "Creating the folder…" : "Creating the file…");
        try
        {
            await Task.Run(() => { if (file == null) place.MakeFolder(dir, name); else place.MakeFile(dir, name, file.Make!, false); });
            _made.Finished(made);
            if (InResults || !PaneLocation.Same(dir, _path)) ShowMessage($"Created {name} in {dir}"); else _nav.Refresh();
        }
        catch (Exception ex)
        {
            _made.Remove(made);
            _list.Remove(made.E);
            Invalidate(); ShowMessage(ex);
        }
    }

    // The operations on the items of this panel's place; online, a name is taken when the list shown now has it (asked on other threads, too).
    private IPlace Place() => InOnline ? new OnlinePlace(_list.Names().Contains) : new DiskPlace();
    private HashSet<string> TakenPaths() => _list.All.Where(x => !x.IsUp).Select(PathOf).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private async Task RenameOnline(Entry e, string name)
    {
        using var busy = Busy("Renaming…");
        var src = PathOf(e); var place = Place();
        try { await Task.Run(() => PlaceOperations.Rename(place, src, e.IsDir, name)); Renamed(new() { (e, name) }); }
        catch (Exception ex) { ShowMessage(ex); }
    }
}
