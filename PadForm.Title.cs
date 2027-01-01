namespace Twin;

// PadForm: the name in the header is the file's title (TitleBox, as over a text in Twin): typing there renames the file, with Enter, Tab or Down, which go on to the text, or when
// the field is left; Esc takes it back. A new text has no file yet: its title is the name "Save as" proposes. Tests: tests/PadFormTests.cs.
internal sealed partial class PadForm
{
    private TitleBox? _title;
    private string _given = "";      // the path whose title the field holds
    private bool _titled, _retitling;

    private void PlaceTitle()
    {
        bool there = !_note && _editor.CanEdit && !_editor.Finds;
        if (!there)
        {
            if (_title is not { Visible: true } gone) return;
            gone.HideOffer();
            if (gone.ContainsFocus) _editor.Focus();
            gone.Visible = false;
            return;
        }
        if (_title == null)
        {
            _title = new TitleBox
            {
                Titled = () => _editor.FilePath is { Length: > 0 } path ? path : TextTitle.New,
                Patterns = () => (NamePatterns.Top(_s.FolderPatterns), NamePatterns.Top(_s.FilePatterns)),
                Used = (pattern, _) => { var now = DateTime.Now; _s.Change(s => NamePatterns.Record(s.FilePatterns, pattern, now)); },
                Forgotten = (pattern, folder) => _s.Change(s => NamePatterns.Forget(folder ? s.FolderPatterns : s.FilePatterns, pattern)),
            };
            _title.Done += () => _ = RenameByTitle();
            Controls.Add(_title);
        }
        if (!_retitling && (!_titled || _given != _editor.FilePath))
        {
            (_titled, _given) = (true, _editor.FilePath);
            _title.Input.PlaceholderText = _editor.Untitled ? Called : "";
            _title.Text = GivenTitle;
        }
        _title.Font = _bold;
        _title.SetBounds(Px(8), _rName.Top, Math.Max(Px(40), _rName.Right - Px(8)), _rName.Height);
        if (!_title.Visible) { _title.Visible = true; _title.BringToFront(); }
    }

    private string GivenTitle => _editor.FilePath.Length == 0 ? "" : TextTitle.Of(Called);

    // The name a new text is to be saved under.
    private string Proposed()
    {
        var name = PadStart.Suggest(_editor.AllText);
        return _title is { Text.Length: > 0 } ? TextTitle.Name(_title.Words(), name) ?? name : name;
    }

    private bool TitleKey(Keys key)
    {
        if (_title is not { ContainsFocus: true } title) return false;
        if (title.OfferKey(key)) return true;
        switch (key)
        {
            case Keys.Enter or Keys.Down or Keys.Tab: _ = ToText(); return true;
            case Keys.Up: title.OfferUp(); return true;
            case Keys.Escape: title.Text = GivenTitle; _editor.Focus(); return true;
            default: return false;
        }
        async Task ToText() { if (await RenameByTitle()) _editor.Focus(); else title.Input.SelectAll(); }      // (a name that cannot be had stays to be corrected)
    }

    // The file gets the name typed. False = it could not. A file of this PC is renamed before this returns.
    private async Task<bool> RenameByTitle()
    {
        var from = _editor.FilePath;
        if (_title == null || from.Length == 0 || from != _given || _retitling) return true;
        var old = OnlinePath.Is(from) ? OnlinePath.Leaf(from) : Path.GetFileName(from);
        var typed = _title.Text;
        if (TextTitle.Name(_title.Words(), old) is not { } name) { if (typed != TextTitle.Of(old)) _title.Text = TextTitle.Of(old); return true; }
        _retitling = true; _title.Input.ReadOnly = true;
        try
        {
            await TitleBox.RenameFile(_editor, from, name);
            _title.Remember(typed);
            _titled = false;
            return true;
        }
        catch (Exception ex)
        {
            if (!IsDisposed) { if (!_title.ContainsFocus) _title.Text = TextTitle.Of(old); _editor.Say("Not renamed: " + ex.Message); }
            return false;
        }
        finally { _retitling = false; if (!IsDisposed) { _title.Input.ReadOnly = false; Named(); } }
    }
}
