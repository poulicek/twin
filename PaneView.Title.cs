namespace Twin;

// PaneView: the name in the header of the F3 text view. While the text is edited it is a field with the file's title (TextTitle), and what is typed there renames the file: with Enter, Tab or Down, which go on
// to the text, or when the field is left; Esc takes it back. Also the new text offered on the way up ("..") and by the last row of Notes, which opens with its title ready to be typed and has no file until its first save (TextDraft). Tests: tests/ViewFocusTests.cs.
internal sealed partial class PaneView
{
    private FieldBox? _title;             // in the panel that shows the view (made at the first editing)
    private string _titled = "";          // the file whose title it holds ("" = it is not shown)
    private TextDraft? _draft;            // the new text shown, while the list is still on the ".." it was made from
    private bool _retitling;              // a rename is under way (online it takes a moment)
    private Task _opening = Task.CompletedTask;      // of the text shown

    private bool TitleFocused => _title?.ContainsFocus == true;
    private bool Untitled(string path) => _draft is { Path: null } d && d.Key == path;      // there is no file to name yet

    // In the viewer: the new text is what is shown, though the cursor is on "..".
    private bool Drafting => _draft is { } d && _of is { Current: { IsUp: true } or { IsAdd: true }, InResults: false } src && PaneLocation.Same(d.Dir, src._path);

    // What the view of this panel's item shows.
    private FullKind ViewedKind => _viewer is { Drafting: true } ? FullKind.Text : KindOf(Current);

    // Shown while the text is edited and the find bar does not lie there.
    private void SyncTitle()
    {
        if (!TextShown || !_editor!.Edits || _editor.Finds || _editing.Length == 0)
        {
            if (_title is not { Visible: true } gone) return;
            _ = RenameByTitle();
            if (TitleFocused && TextShown) _editor!.Activate(toEnd: false);      // (first: a hidden field would hand the keys to anybody)
            gone.Visible = false; _titled = "";
            return;
        }
        if (_title == null)
        {
            _title = new FieldBox { Visible = false };
            _title.Enter += (_, _) => ViewEntered();
            _title.Input.LostFocus += (_, _) => WhenLeft(_title.Input, () => _ = RenameByTitle());
            _title.Input.TextChanged += (_, _) => { if (_draft is { } d && d.Key == _titled) d.Title = _title.Text; };
            Controls.Add(_title);
        }
        if (!_retitling && _titled != _editing)
        {
            _titled = _editing;
            _title.Input.PlaceholderText = Untitled(_titled) ? TextTitle.Of(TextTitle.New) : "";
            _title.Text = Untitled(_titled) ? "" : TextTitle.Of(OnlinePath.Leaf(_titled));
        }
        PlaceTitle();
        if (!_title.Visible) { _title.Visible = true; _title.BringToFront(); }
    }

    // Its words stand where the header shows the name.
    private void PlaceTitle()
    {
        if (_title == null) return;
        _title.Font = _font;
        _title.SetBounds(Px(8), (_barH - _btn) / 2, Math.Max(Px(40), ViewButtonsLeft - Px(6) - Px(8)), _btn);
    }

    private void TypeTitle()
    {
        _editor!.BeginEdit();
        SyncTitle();
        _title!.Input.Focus(); _title.Input.SelectAll();
    }

    // The keys while the title has them; the others are the field's.
    private bool TitleKey(Keys key)
    {
        void Then(Action go) { var t = RenameByTitle(); if (!t.IsCompleted || t.Result) go(); else _title!.Input.SelectAll(); }      // (a name that cannot be had stays to be corrected)
        void ToText() => _editor!.Activate(toEnd: false);
        switch (key)
        {
            case Keys.Enter or Keys.Down or Keys.Tab: Then(ToText); return true;
            // An empty new text on the last row of Notes does not hold the cursor: Up goes on in the list.
            case Keys.Up when _of is { Current.IsAdd: true } src && Untitled(_titled) && _title!.Text.Length == 0:
                src.LeaveView(); src.HandleKey(Keys.Up); return true;
            case Keys.Escape: _title!.Text = Untitled(_titled) ? "" : TextTitle.Of(OnlinePath.Leaf(_titled)); ToText(); return true;
            case Keys.F2: Then(() => _editor!.EndEditing()); return true;
            case Keys.Control | Keys.F2: Then(() => _of?.EditLarge()); return true;
            default: return false;
        }
    }

    // The file gets the name typed as its title; the text goes on as it is. False = it could not. A file of this PC is renamed before this returns, so that no list sees it half done.
    private async Task<bool> RenameByTitle()
    {
        if (_title == null || _titled.Length == 0 || _retitling || Untitled(_titled)) return true;
        string from = _titled, old = OnlinePath.Leaf(from);
        if (TextTitle.Name(_title.Text, old) is not { } name) { if (_title.Text != TextTitle.Of(old)) _title.Text = TextTitle.Of(old); return true; }
        var src = _of ?? this; bool online = OnlinePath.Is(from);
        var to = from[..^old.Length] + name;
        Entry? Listed(string path) => src._items.Find(x => !x.IsUp && src.PathOf(x) == path);
        _retitling = true; _title.Input.ReadOnly = true;
        try
        {
            var taken = online ? src._list.All.Where(x => !x.IsUp).Select(src.PathOf).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
            if (Renaming.Problem([new(from, false, name)], taken == null ? null : taken.Contains) is { } problem) throw new IOException(problem);
            using var busy = online ? src.Busy("Renaming…") : null;
            if (!_opening.IsCompleted) await _opening;
            IPlace place = online ? new OnlinePlace(_ => false) : new DiskPlace();
            await _editor!.Rename(from, to, () => PlaceOperations.Rename(place, from, false, name));
            if (_editing == from) _editing = to;
            if (_titled == from) { _titled = to; _title.Text = TextTitle.Of(name); }
            if (Listed(from) is { } e) src.Renamed([(e, name)]);
            else if (PaneLocation.Same(PaneLocation.ParentOf(to) ?? "", src._path)) src.Arrived(to);      // (the list does not have it yet)
            return true;
        }
        catch (Exception ex)
        {
            if (!TitleFocused && _titled == from) _title.Text = TextTitle.Of(old);
            src.ShowMessage("Not renamed: " + ex.Message);
            if (src == this) _editor!.Say("Not renamed: " + ex.Message);      // (the list's status line is covered)
            return false;
        }
        finally { _retitling = false; _title.Input.ReadOnly = false; SyncTitle(); Invalidate(); }
    }

    // ---- a new text, offered where the view stands on the way up or on the last row of Notes ----

    // In this panel's folder, shown in the view and edited, the title first. False = the view does not offer it.
    private bool NewText()
    {
        if (_viewer is not { } v || KindOf(Current) != FullKind.New) return false;
        if (v.Drafting) { v.TypeTitle(); return true; }      // (it is offered already: back to its title)
        v.StartDraft(this);
        return true;
    }

    // In the viewer.
    private void StartDraft(PaneView src)
    {
        bool online = src.InOnline;
        var taken = online ? src._list.All.Where(x => !x.IsUp).Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;      // (asked on the saving thread)
        var draft = new TextDraft(online ? new OnlinePlace(taken!.Contains) : new DiskPlace(), src._path);
        draft.Made += path => { if (IsHandleCreated) BeginInvoke(() => DraftMade(src, draft, path)); };
        _ = RenameByTitle();
        MakeEditor();
        _draft = draft; _was = ""; _editing = draft.Key; _stamp = ""; _opening = Task.CompletedTask;
        PlaceText();
        _editor!.Visible = true;
        _editor.OpenDraft(draft);
        TypeTitle();
        Invalidate();
    }

    // The first save has made the file: the list gets it, and its cursor goes there unless the text was left meanwhile.
    private void DraftMade(PaneView src, TextDraft draft, string path)
    {
        if (IsDisposed || src.IsDisposed) return;
        var name = OnlinePath.Leaf(path);
        bool held = _draft == draft && _editing == draft.Key;
        if (held)
        {
            _editor!.Adopt();
            _editing = path;
            if (_titled == draft.Key)
            {
                _titled = path;
                _title!.Input.PlaceholderText = "";
                if (!TitleFocused || _title.Text.Length == 0) _title.Text = TextTitle.Of(name);      // (what is being typed renames it when left)
            }
        }
        bool here = !src.InResults && PaneLocation.Same(draft.Dir, src._path);
        if (!OnlinePath.Is(path) || !here) { if (held || !here) src.Arrived(path); else src.Refresh2(); }
        else
        {
            var made = src._made.Add(draft.Dir, name, false); src._made.Finished(made);      // (the server may not list it yet)
            src._list.Renew(src._list.All.Append(made.E).ToList());
            if (held) { src._list.Focus(PaneList.Key(made.E)); src.EnsureVisible(); }
            src.Invalidate(); src._nav.Refresh();
        }
        Invalidate();
    }
}
