namespace Twin;

// PaneView: the name in the header of the F3 text view. While the text is edited it is a field with the file's title (TextTitle), and what is typed there renames the file (an ending typed with it changes the file's). Under the field are
// the suggestions of renaming (EditSession.TitleItem): the remembered names (Up / Down), the variables of an open "[" and the name they give. It renames with Enter or Tab, or Down without names to walk, which go on
// to the text, or when the field is left; Esc takes it back. Tests: tests/ViewFocusTests.cs.
internal sealed partial class PaneView
{
    private FieldBox? _title;             // in the panel that shows the view (made at the first editing)
    private bool _retitling;              // a rename is under way (online it takes a moment)
    private Task _opening = Task.CompletedTask;      // of the text shown
    private RenamePopup? _titlePop;
    private SessionField? _titleField;
    private EditSession? _titleSes => _titleField?.Session;      // what is offered while the title is typed
    private string _titlePick = "";      // the remembered name picked for it

    private bool TitleFocused => _title?.ContainsFocus == true;

    // What the view of this panel's item shows.
    private FullKind ViewedKind => KindOf(Current);

    // Shown while the text is edited and the find bar does not lie there.
    private void SyncTitle()
    {
        if (!TextShown || !_editor!.Edits || _editor.Finds || _text.Path.Length == 0)
        {
            if (_title is not { Visible: true } gone) return;
            HideTitleOffer();
            _ = RenameByTitle();
            if (TitleFocused && TextShown) _editor!.Activate(toEnd: false);      // (first: a hidden field would hand the keys to anybody)
            gone.Visible = false; _text.DropTitle();
            return;
        }
        if (_title == null)
        {
            _title = new FieldBox { Visible = false };
            _title.Enter += (_, _) => ViewEntered();
            _title.Input.LostFocus += (_, _) => WhenLeft(_title.Input, () => _ = RenameByTitle());
            _title.Input.GotFocus += (_, _) => OfferTitle();
            _title.Input.LostFocus += (_, _) => HideTitleOffer();
            if (FindForm() is { } form) { form.Deactivate += (_, _) => HideTitleOffer(); form.LocationChanged += (_, _) => HideTitleOffer(); }
            _titleField = new(_title.Input, ShowTitleOffer);
            Controls.Add(_title);
        }
        if (!_retitling && _text.Retitle())
        {
            _title.Text = GivenTitle;
        }
        PlaceTitle();
        if (!_title.Visible) { _title.Visible = true; _title.BringToFront(); }
    }

    // The title as the file has it.
    private string GivenTitle => TextTitle.Of(OnlinePath.Leaf(_text.Titled));

    // What the title comes to: the variables filled in for the file it names.
    private string TitleWords()
    {
        var path = _text.Titled;
        var name = path.Length == 0 ? TextTitle.New : OnlinePath.Leaf(path);
        return TextTitle.Expand(_title!.Text, name, path.Length > name.Length ? path[..^name.Length].TrimEnd('\\', '/') : "", DateTime.Now);
    }

    private void OfferTitle()
    {
        if (_title == null || _text.Titled.Length == 0) return;
        var src = _of ?? this;
        var path = _text.Titled; var name = OnlinePath.Leaf(path);
        var e = new Entry { Time = DateTime.Now };
        e.Rename(name);
        var (folders, files) = src.Patterns?.Invoke() ?? (new List<string>(), new List<string>());
        var folder = path[..^name.Length].TrimEnd('\\', '/');
        _titleField!.Start(EditSession.TitleItem(new(new[] { e }, _ => folder, _ => path, () => null, folders, files), _title.Text));
        _titlePick = "";
        if (_titlePop == null)
        {
            _titlePop = new RenamePopup();
            _titlePop.Picked += _titleField.PickOffered;
            _titlePop.Forget += _titleField.Forget;
            Theme.Changed += () => _titlePop.Invalidate();
        }
        ShowTitleOffer();
    }

    private void ShowTitleOffer()
    {
        if (_titleSes == null || _title == null || _titlePop == null) return;
        var src = _of ?? this;
        foreach (var (pattern, isFolder) in _titleSes.TakeForgotten()) src.PatternForgotten?.Invoke(pattern, isFolder);
        _titlePick = _titleSes.PickedPattern;
        _titleField!.Write(caret: false);
        _titlePop.Offer(_titleSes.View, _title.RectangleToScreen(_title.ClientRectangle), Px(380));
        if (!_titlePop.Visible && FindForm() is { } form) _titlePop.Show(form);
    }

    private void HideTitleOffer() { _titleField?.End(); _titlePop?.Hide(); }

    // A name with variables was used: offered the next time, as after F2.
    private void RememberTitle(string typed)
    {
        if (NamePatterns.Worth(typed, _titlePick.Length > 0 ? _titlePick : null) is { } p) (_of ?? this).PatternUsed?.Invoke(p, false);
        _titlePick = "";
    }

    // Its words stand where the header shows the name.
    private void PlaceTitle()
    {
        if (_title == null) return;
        _title.Font = _font;
        _title.SetBounds(Px(8), (_barH - _btn) / 2, Math.Max(Px(40), ViewButtonsLeft - Px(6) - Px(8)), _btn);
    }

    // The keys while the title has them; the others are the field's.
    private bool TitleKey(Keys key)
    {
        void Then(Action go) { var t = RenameByTitle(); if (!t.IsCompleted || t.Result) go(); else _title!.Input.SelectAll(); }      // (a name that cannot be had stays to be corrected)
        void ToText() => _editor!.Activate(toEnd: false);
        var v = _titleSes?.View;
        bool vars = v is { Vars.Count: > 0 }, walks = vars || v is { Pats.Count: > 0 };
        void Offer(EditSession.EditKey k) => _titleField!.Key(k);
        switch (key)
        {
            case Keys.Down when walks: Offer(EditSession.EditKey.Down); return true;
            case Keys.Up when vars || v is { PatSel: >= 0 }: Offer(EditSession.EditKey.Up); return true;
            case Keys.Enter when vars && v!.VarSel >= 0: Offer(EditSession.EditKey.Enter); return true;
            case Keys.Tab when vars: Offer(EditSession.EditKey.Tab); return true;
            case Keys.Shift | Keys.Delete when v is { PatSel: >= 0 }: Offer(EditSession.EditKey.Forget); return true;
            case Keys.Enter or Keys.Down or Keys.Tab: Then(ToText); return true;
            case Keys.Up when walks: Offer(EditSession.EditKey.Up); return true;
            case Keys.Escape: _title!.Text = GivenTitle; ToText(); return true;
            case Keys.F2: Then(() => _editor!.EndEditing()); return true;
            case Keys.Control | Keys.F2: Then(() => _of?.EditLarge()); return true;
            default: return false;
        }
    }

    // The file gets the name typed as its title; the text goes on as it is. False = it could not. A file of this PC is renamed before this returns, so that no list sees it half done.
    private async Task<bool> RenameByTitle()
    {
        if (_title == null || _text.Titled.Length == 0 || _retitling) return true;
        string from = _text.Titled, old = OnlinePath.Leaf(from);
        var typed = _title.Text;
        if (TextTitle.Name(TitleWords(), old) is not { } name) { if (_title.Text != TextTitle.Of(old)) _title.Text = TextTitle.Of(old); return true; }
        var src = _of ?? this; bool online = OnlinePath.Is(from);
        var to = from[..^old.Length] + name;
        Entry? Listed(string path) => src._items.Find(x => !x.IsUp && src.PathOf(x) == path);
        _retitling = true; _title.Input.ReadOnly = true;
        try
        {
            var taken = online ? src.TakenPaths() : null;
            if (Renaming.Problem([new(from, false, name)], taken == null ? null : taken.Contains) is { } problem) throw new IOException(problem);
            using var busy = online ? src.Busy("Renaming…") : null;
            if (!_opening.IsCompleted) await _opening;
            IPlace place = online ? new OnlinePlace(_ => false) : new DiskPlace();
            await _editor!.Rename(from, to, () => PlaceOperations.Rename(place, from, false, name));
            RememberTitle(typed);
            if (_text.Renamed(from, to)) _title.Text = TextTitle.Of(name);
            if (Listed(from) is { } e) src.Renamed([(e, name)]);
            else if (PaneLocation.Same(PaneLocation.ParentOf(to) ?? "", src._path)) src.Arrived(to);      // (the list does not have it yet)
            return true;
        }
        catch (Exception ex)
        {
            if (!TitleFocused && _text.Titled == from) _title.Text = TextTitle.Of(old);
            src.ShowMessage("Not renamed: " + ex.Message);
            if (src == this) _editor!.Say("Not renamed: " + ex.Message);      // (the list's status line is covered)
            return false;
        }
        finally { _retitling = false; _title.Input.ReadOnly = false; SyncTitle(); Invalidate(); }
    }
}
