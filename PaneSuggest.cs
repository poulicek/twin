namespace Twin;

// Under the address / search box while nothing is typed in it (or only the folder's own path, as the box opens): the preset "Media files" and the last
// searches. A click or Enter on a row fills the box and searches at once; × or Shift+Del forgets a recent search. What the rows are is SearchSuggestions.cs;
// the list is kept in the settings by MainForm. Only plain searches are offered and remembered (not with the contents / exact options), and the preset
// only where wildcards work (not in OneDrive / Google Drive).
internal sealed partial class PaneView
{
    private RenamePopup? _sugPop;
    private List<SearchSuggestions.Row> _sugRows = new();
    private int _sugSel = -1;
    private bool _sugOff;      // a row was picked: nothing more is offered until the box gets the focus again

    public Func<IReadOnlyList<string>>? RecentSearches;
    public event Action<string>? SearchRemembered;
    public event Action<string>? SearchForgotten;

    private bool SuggestWanted()
    {
        if (!_search || !_sbox.Visible || !_sbox.Focused || InResults || _query.Content || _query.Exact) return false;
        var t = _sbox.Text.Trim();
        return t.Length == 0 || t.Equals(_path, StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateSuggest()
    {
        if (_sugOff || !SuggestWanted()) { HideSuggest(); return; }
        _sugRows = SearchSuggestions.For(RecentSearches?.Invoke() ?? Array.Empty<string>(), !OnlinePath.Is(_query.Root));
        if (_sugRows.Count == 0) { HideSuggest(); return; }
        if (_sugPop == null)
        {
            _sugPop = new RenamePopup();
            _sugPop.Picked += PickSuggest;
            _sugPop.Forget += ForgetSuggest;
            if (FindForm() is { } form) { form.Deactivate += (_, _) => HideSuggest(); form.LocationChanged += (_, _) => HideSuggest(); }
        }
        _sugSel = Math.Min(_sugSel, _sugRows.Count - 1);
        _sugPop.Glyphs = _sugRows.Select(r => r.Recent ? "\uE81C" : "\uEB9F").ToList();
        _sugPop.Fixed = _sugRows.Count(r => !r.Recent);
        _sugPop.SetState(new(), -1, new(), 0, _sugRows.Any(r => r.Recent) ? "Shift+Del forgets a search" : "", _sugRows.Select(r => r.Label).ToList(), _sugSel);
        _sugPop.PlaceAt(RectangleToScreen(_rAddr), _rAddr.Width);
        if (!_sugPop.Visible) _sugPop.Show(FindForm());
    }

    private void HideSuggest() { _sugSel = -1; _sugPop?.Hide(); }

    // Arrows pick a row, Enter takes it, Shift+Del forgets a recent search. True when the key was used.
    private bool SuggestKey(KeyEventArgs e)
    {
        if (_sugPop is not { Visible: true } || e.Alt || e.Control) return false;
        switch (e.KeyCode)
        {
            case Keys.Down: _sugSel = Math.Min(_sugSel + 1, _sugRows.Count - 1); break;
            case Keys.Up: _sugSel = Math.Max(_sugSel - 1, -1); break;
            case Keys.Enter when _sugSel >= 0 && !e.Shift: e.SuppressKeyPress = true; e.Handled = true; PickSuggest(_sugSel); return true;
            case Keys.Delete when e.Shift && _sugSel >= 0 && _sugRows[_sugSel].Recent: e.SuppressKeyPress = true; e.Handled = true; ForgetSuggest(_sugSel); return true;
            default: return false;
        }
        e.SuppressKeyPress = true; e.Handled = true; UpdateSuggest();
        return true;
    }

    // The box gets the query and the search starts at once; the keys go to the results like after Enter.
    private void PickSuggest(int i)
    {
        if (i < 0 || i >= _sugRows.Count) return;
        var q = _sugRows[i].Query;
        _sugOff = true; HideSuggest();
        _sbox.Text = q; _sbox.SelectionStart = q.Length;
        _sDebounce.Stop(); RunSearch(q); RememberSearch(q);
        Focus(); HideSuggest();
        BeginInvoke(HideSuggest);      // (whatever the focus change brings, the list stays away)
    }

    private void ForgetSuggest(int i)
    {
        if (i < 0 || i >= _sugRows.Count || !_sugRows[i].Recent) return;
        SearchForgotten?.Invoke(_sugRows[i].Query);
        UpdateSuggest();
        BeginInvoke(() => { if (_search && _sbox.Visible && !_sbox.Focused && !InResults) _sbox.Focus(); });      // (a click on the × must leave the keys in the box)
    }

    // A search the user asked for (Enter, or on to the results with the arrows) is worth remembering when it is a plain name, not a path.
    private void RememberSearch(string text)
    {
        if (_query.Content || _query.Exact || !SearchSuggestions.Worth(text) || IsPathText(text.Trim())) return;
        SearchRemembered?.Invoke(text.Trim());
    }
}
