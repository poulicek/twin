namespace Twin;

// PaneView: the name in the header of the F3 text view. While the text is edited it is a field with the file's title (TextTitle), and what is typed there renames the file: with Enter, Tab or Down, which go on
// to the text, or when the field is left; Esc takes it back. Also the new text file offered on the way up (".."), which opens with its title ready to be typed. Tests: tests/ViewFocusTests.cs.
internal sealed partial class PaneView
{
    private FieldBox? _title;             // in the panel that shows the view (made at the first editing)
    private string _titled = "";          // the file whose title it holds ("" = it is not shown)
    private string _fresh = "";           // a file just made: once it is shown its title is typed
    private bool _retitling;              // a rename is under way (online it takes a moment)
    private Task _opening = Task.CompletedTask;      // of the text shown

    private bool TitleFocused => _title?.ContainsFocus == true;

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
            Controls.Add(_title);
        }
        if (!_retitling && _titled != _editing) { _titled = _editing; _title.Text = TextTitle.Of(OnlinePath.Leaf(_titled)); }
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
            case Keys.Escape: _title!.Text = TextTitle.Of(OnlinePath.Leaf(_titled)); ToText(); return true;
            case Keys.F2: Then(() => _editor!.EndEditing()); return true;
            case Keys.Control | Keys.F2: Then(() => _of?.EditLarge()); return true;
            default: return false;
        }
    }

    // The file gets the name typed as its title; the text goes on as it is. False = it could not. A file of this PC is renamed before this returns, so that no list sees it half done.
    private async Task<bool> RenameByTitle()
    {
        if (_title == null || _titled.Length == 0 || _retitling) return true;
        string from = _titled, old = OnlinePath.Leaf(from);
        if (TextTitle.Name(_title.Text, old) is not { } name) { if (_title.Text != TextTitle.Of(old)) _title.Text = TextTitle.Of(old); return true; }
        var src = _of ?? this; bool online = OnlinePath.Is(from);
        var to = from[..^old.Length] + name;
        Entry? Listed(string path) => src._items.Find(x => !x.IsUp && src.PathOf(x) == path);
        _retitling = true; _title.Input.ReadOnly = true;
        try
        {
            var taken = online ? src._items.Where(x => !x.IsUp).Select(src.PathOf).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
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

    // ---- a new text file, offered where the view stands on the way up ----
    private bool _makingText;

    // In this panel's folder, shown in the view and edited, the title first. False = the view does not offer it.
    private bool NewText()
    {
        if (_viewer == null || KindOf(Current) != FullKind.New) return false;
        if (!_makingText) _ = MakeText();
        return true;
    }

    private async Task MakeText()
    {
        _makingText = true;
        string dir = _path; bool online = InOnline; var place = Place();
        var name = Transfer.FreeName(TextTitle.New, false, n => place.Taken(dir, n), first: true);
        void Make() { if (PlaceOperations.Make(place, dir, name, false, p => File.Create(p).Dispose()) is { } no) throw new IOException(no.Message); }
        try
        {
            using var busy = online ? Busy("Creating the file…") : null;
            if (online) await Task.Run(Make); else Make();
            bool here = !InResults && PaneLocation.Same(dir, _path);
            if (here && _viewer is { } v && KindOf(Current) == FullKind.New) v._fresh = PathOf(new Entry { Name = name });
            if (!online || !here) { Arrived(OnlinePath.Join(dir, name)); return; }
            var made = _made.Add(dir, name, false); _made.Finished(made);      // (the server may not list it yet)
            bool go = _viewer?._fresh.Length > 0;
            _list.Renew(_items.Append(made.E).ToList());
            if (go) { _list.Focus(PaneList.Key(made.E)); EnsureVisible(); }
            Invalidate(); _nav.Refresh();
        }
        catch (Exception ex) { ShowMessage(ex); }
        finally { _makingText = false; }
    }

    private Rectangle _rNew;      // its button in the view

    private void DrawNew(Graphics g, Palette p, Rectangle area)
    {
        const string text = "New text file";
        int words = TextRenderer.MeasureText(g, text, _font, Size.Empty, TextFormatFlags.NoPadding).Width, w = words + Px(48), h = Px(34);
        if (w > area.Width || h > area.Height) return;
        _rNew = new(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
        Gfx.FillRound(g, _hoverView == ViewButton.New ? p.Hover : p.Field, _rNew, Px(5));
        Gfx.StrokeRound(g, _of is { _inView: true, Focused: true } ? p.Accent : p.Stroke, _rNew, Px(5));      // (Enter presses it)
        Gfx.Glyph(g, "\uE710", _icons, new(_rNew.X + Px(10), _rNew.Y, Px(20), h), p.AccentText);
        TextRenderer.DrawText(g, text, _font, new Rectangle(_rNew.X + Px(36), _rNew.Y, words + Px(2), h), p.Text, Gfx.Cell);
    }
}
