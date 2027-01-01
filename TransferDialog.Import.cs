namespace Twin;

// TransferDialog for an import (MainForm.Import.cs): the folder is not that of the other panel but chosen here, among those used last (ImportPreset) or by browsing, and looked at in the background.
// Unasked = Twin shows it on its own when a card is put in: in the corner of the window and without taking the keyboard; the OK button has the focus once the user goes there.
internal sealed partial class TransferDialog
{
    public sealed record ToChoice(Func<IReadOnlyList<string>> Used, string? Pictures, string Name, Action<string> Forget, bool Offer, Action<bool> SetOffer, bool Unasked);

    private readonly ToChoice? _to;
    internal readonly FieldBox _dest = new();
    private readonly RoundButton _browse = new() { Text = "Browse…" };
    internal readonly RoundButton _offer = new() { Text = "Offer this when a card or device is connected", Box = true };
    private bool _toKnown;
    private string? _toWhy;      // (when known) why it cannot go there
    private List<string> _toRows = new();
    private int _toSel = -1;

    private bool InTo => _to != null && _dest.Input.Focused;
    protected override bool ShowWithoutActivation => _to?.Unasked == true;

    private void StartTo()
    {
        Controls.AddRange(new Control[] { _dest, _browse, _offer });
        int n = 0; foreach (var c in new Control[] { _filter, _dest, _browse, _box, _skip, _offer, _ok, _cancel }) c.TabIndex = n++;
        _offer.On = _to!.Offer;
        _offer.Click += (_, _) => { _offer.On = !_offer.On; _to.SetOffer(_offer.On); };
        _browse.Click += (_, _) => Browse();
        _dest.Input.GotFocus += (_, _) => Draw(); _dest.Input.LostFocus += (_, _) => Draw();
        _dest.Input.TextChanged += (_, _) => ToChanged();
        _filter.Text = SearchSuggestions.MediaLabel; _s.Start(_to.Name);
        _dest.Text = _to.Used().FirstOrDefault() ?? "";
        ToChanged();
        // (not as the active control now: that would take the keyboard from Twin)
        void First(object? s, EventArgs e) { Activated -= First; BeginInvoke(() => { if (MouseButtons == MouseButtons.None) StartFocus(); }); }      // (a click goes where it is)
        if (_to.Unasked) Activated += First;
    }

    private void StartFocus() { if (_dest.Text.Length == 0) _dest.Input.Focus(); else _ok.Focus(); }

    private int LayoutTo(int x, int y, int width, int buttonHeight)
    {
        _dest.Font = _browse.Font = _offer.Font = Font;
        int bw = Math.Max(Px(84), TextRenderer.MeasureText(_browse.Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width + Px(24));
        _dest.SetBounds(x, y, width - bw - Px(8), _dest.FitHeight); _browse.SetBounds(x + width - bw, y + (_dest.Height - buttonHeight) / 2, bw, buttonHeight);
        return _dest.Bottom;
    }

    // In the lower right corner of Twin, or of the screen while Twin is minimized.
    private void PlaceQuietly()
    {
        var room = Screen.FromControl(Owner ?? this).WorkingArea; var at = Owner?.Bounds ?? room;
        Location = new(Math.Clamp(at.Right - Width - Px(24), room.Left, Math.Max(room.Left, room.Right - Width)), Math.Clamp(at.Bottom - Height - Px(24), room.Top, Math.Max(room.Top, room.Bottom - Height)));
    }

    private void ToChanged()
    {
        _rootPath = _s.Root = ImportPreset.Plain(_dest.Text); _toKnown = false; _toSel = -1; _dest.Reserve(0, 0); _dest.Note = "";
        Recount(); Draw();
    }

    private async Task LookAt(CancellationToken stop)
    {
        var (to, card) = (_rootPath, _files!.Source);
        // (a network drive that is away answers late: it is not there then)
        var why = await Task.Run(() => ImportPreset.Problem(to, card, p => Promptly.Ask([p], Directory.Exists, late: false, failed: false, wait: 8000)[0]));
        if (stop.IsCancellationRequested || IsDisposed) return;
        _toKnown = true; _toWhy = why; if (why != null) _go = false;
        _dest.Reserve(0, why == null ? 0 : Px(170)); _dest.Note = why ?? "";
    }

    private void Browse()
    {
        using var d = new FolderBrowserDialog { Description = "Import to", UseDescriptionForTitle = true, InitialDirectory = _toKnown && _toWhy == null ? _rootPath : _to!.Pictures ?? "" };
        if (d.ShowDialog(this) == DialogResult.OK) { _dest.Text = d.SelectedPath; _ok.Focus(); }
    }

    // ---- the folders used last ----
    private void DrawTo()
    {
        _toRows = ImportPreset.Rows(_to!.Used(), _to.Pictures, _dest.Text);
        if (_toRows.Count == 0) { _pop.Hide(); return; }
        _toSel = Math.Min(_toSel, _toRows.Count - 1);
        _pop.Glyphs = _toRows.Select(r => Used(r) ? "\uE81C" : "\uEB9F").ToList(); _pop.Fixed = 0;
        _pop.SetState(new(), -1, new(), 0, "A folder that is there already", _toRows, _toSel);
        _pop.PlaceAt(_dest.RectangleToScreen(_dest.ClientRectangle), Px(380), _dest.Width);
        if (!_pop.Visible) _pop.Show(this);
    }
    private bool Used(string row) => _to!.Used().Contains(row, StringComparer.OrdinalIgnoreCase);

    private void PickTo(int i) { if (i < 0 || i >= _toRows.Count) return; _dest.Text = _toRows[i]; _pop.Hide(); _ok.Focus(); }
    private void ForgetTo(int i) { if (i < 0 || i >= _toRows.Count || !Used(_toRows[i])) return; _to!.Forget(_toRows[i]); _toSel = -1; Draw(); _dest.Input.Focus(); }

    private bool ToKey(Keys k, bool shift)
    {
        if (_toRows.Count == 0 || !_pop.Visible) return false;
        switch (k)
        {
            case Keys.Down or Keys.Up: _toSel = NamePatterns.Cycle(_toSel, _toRows.Count, k == Keys.Down); Draw(); return true;
            case Keys.Enter when _toSel >= 0: PickTo(_toSel); return true;
            case Keys.Delete when shift && _toSel >= 0: ForgetTo(_toSel); return true;
        }
        return false;
    }
}
