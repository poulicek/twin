namespace Twin;

// TransferDialog with a filter in place of chosen items: the field for it with the suggestions of a search (TransferFilter), the files it finds, looked for in the background, and how many of
// them would arrive. OK while they are still looked for waits for them.
internal sealed partial class TransferDialog
{
    // Source = the folder they are looked for in, with its subfolders.
    public sealed record FileChoice(string Source, string SourceShown, bool ShowHidden, Func<IReadOnlyList<string>> Recent, Action<string> Remember, Action<string> Forget);

    private readonly FileChoice? _files;
    private readonly Label _from = new() { AutoSize = false, UseMnemonic = false };
    internal readonly FieldBox _filter = new();
    private readonly System.Windows.Forms.Timer _soon = new() { Interval = 250 };
    private CancellationTokenSource? _looking;
    private List<(Entry File, string Path)>? _found;      // null = not known (yet)
    private bool _takenRead;      // ... and when each was taken is known
    private int? _fresh;
    private string? _problem;
    private bool _go;      // OK was pressed while they were looked for
    private List<SearchSuggestions.Row> _rows = new();
    private int _rowSel = -1;

    private void StartFiles()
    {
        _from.Text = $"{Text} files from {_files!.SourceShown} and its subfolders:";
        _filter.Input.TextChanged += (_, _) => FilterChanged();
        _filter.Input.GotFocus += (_, _) => Draw(); _filter.Input.LostFocus += (_, _) => Draw();
        _box.Input.GotFocus += (_, _) => Draw(); _box.Input.LostFocus += (_, _) => Draw();
        _soon.Tick += (_, _) => { _soon.Stop(); Look(); };
        Recount();
    }

    private void StopFiles() { _soon.Dispose(); _looking?.Cancel(); }

    private void FilterChanged()
    {
        _found = null; _rowSel = -1; _s.SetItems(Array.Empty<Entry>()); _s.Start(_to?.Name ?? TransferFilter.NameFor(_filter.Text));
        Recount(); Show();
    }

    // Something the numbers depend on is different: the files are looked for only when the filter is.
    private void Recount()
    {
        if (_files == null) return;
        _looking?.Cancel(); _fresh = null; _problem = TransferFilter.Problem(_filter.Text); _go = false;
        _soon.Stop(); if (_problem == null) _soon.Start();
        Note();
    }

    private void Note()
    {
        int room = Px(190);
        _filter.Reserve(0, room);
        _filter.Note = _problem != null ? _filter.Text.Trim().Length == 0 ? "" : _problem : TransferFilter.Note(_found?.Count, _fresh);
    }

    private async void Look()
    {
        var stop = _looking = new CancellationTokenSource(); var t = stop.Token;
        try
        {
            if (_to != null && !_toKnown)
            {
                await LookAt(t);
                if (t.IsCancellationRequested || IsDisposed) return;
                if (_toWhy == null && _found != null && _go) { _go = false; Finish(); return; }
            }
            if (_found == null)
            {
                var q = new SearchQuery(_files!.Source, TransferFilter.Query(_filter.Text)); bool hidden = _files.ShowHidden, taken = TakenDate.In(_s.Text);
                var found = await Task.Run(() =>
                {
                    var all = Search.Files(q, hidden, t);
                    if (taken) foreach (var f in all) { t.ThrowIfCancellationRequested(); TakenDate.Ready(f.File, f.Path); }
                    return all.OrderBy(f => TakenDate.Order(f.File)).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
                });
                if (t.IsCancellationRequested || IsDisposed) return;
                _found = found; _takenRead = taken; _s.SetItems(found.Select(f => f.File).ToList()); Note(); Draw();
                if (_go) { _go = false; Finish(); return; }
            }
            var (files, name, root, skip) = (_found, _s.Text, _rootPath, _s.Skip);
            if (!skip || files.Count == 0 || _toWhy != null) return;
            var fresh = await Task.Run(() => CountNew(files, name, root, t));
            if (t.IsCancellationRequested || IsDisposed) return;
            _fresh = fresh; Note();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OnlineException) { if (!t.IsCancellationRequested && !IsDisposed) { _problem = ex.Message; _go = false; Note(); } }
    }

    // By names and sizes only, and given up after some seconds (a network drive).
    private static int? CountNew(List<(Entry File, string Path)> files, string name, string root, CancellationToken stop)
    {
        if (PaneLocation.Of(root).Kind != LocationKind.Folder || TransferName.Resolve(name, files.Select(f => f.File).ToList(), root, null, twice: true).Result is not { } to) return null;
        var clock = System.Diagnostics.Stopwatch.StartNew(); bool Stop() => stop.IsCancellationRequested || clock.ElapsedMilliseconds > 5000;
        return SkipExisting.CountNew(files.Select((f, i) => (to.Dirs[i], to.Names[i], f.File.Size)), dir =>
        {
            var there = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase); var at = new DirectoryInfo(Path.Combine(root, dir));
            if (at.Exists) foreach (var i in at.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true })) { if (Stop()) break; there[i.Name] = i is FileInfo f ? f.Length : -1; }
            return there;
        }, Stop);
    }

    private void Finish() { DialogResult = DialogResult.OK; if (!Modal) Close(); }

    // OK with a filter: false = not yet, or something is missing.
    private bool FilesReady()
    {
        if (_files == null) return true;
        if (_toKnown && _toWhy != null) { System.Media.SystemSounds.Beep.Play(); _dest.Input.Focus(); return false; }
        if (_problem == null && (_found == null || _to != null && !_toKnown)) { _go = true; _soon.Stop(); if (_looking is not { IsCancellationRequested: false }) Look(); return false; }
        if (_problem == null && _found!.Count > 0) return true;
        System.Media.SystemSounds.Beep.Play(); _filter.Input.Focus(); return false;
    }

    // ---- the suggestions ----
    private void DrawFilter()
    {
        _rows = _filter.Text.Trim().Length == 0 ? TransferFilter.Rows(_files!.Recent()) : new();
        if (_rows.Count == 0) { _pop.Hide(); return; }
        _rowSel = Math.Min(_rowSel, _rows.Count - 1);
        _pop.Glyphs = _rows.Select(r => r.Recent ? "\uE81C" : "\uEB9F").ToList(); _pop.Fixed = _rows.Count(r => !r.Recent);
        _pop.SetState(new(), -1, new(), 0, "As in a search: *.jpg;*.png or a part of the name", _rows.Select(r => r.Label).ToList(), _rowSel);
        _pop.PlaceAt(_filter.RectangleToScreen(_filter.ClientRectangle), Px(380), _filter.Width);
        if (!_pop.Visible) _pop.Show(this);
    }

    private void PickFilter(int i)
    {
        if (i < 0 || i >= _rows.Count) return;
        _filter.Text = TransferFilter.Shown(_rows[i]); _filter.Input.SelectionStart = _filter.Text.Length; _filter.Input.Focus();
    }

    private void ForgetFilter(int i)
    {
        if (i < 0 || i >= _rows.Count || !_rows[i].Recent) return;
        _files!.Forget(_rows[i].Query); _rowSel = -1; Draw(); _filter.Input.Focus();
    }

    private bool FilterKey(Keys k, bool shift)
    {
        if (_rows.Count == 0 || !_pop.Visible) return false;
        switch (k)
        {
            case Keys.Down or Keys.Up: _rowSel = NamePatterns.Cycle(_rowSel, _rows.Count, k == Keys.Down); Draw(); return true;
            case Keys.Enter when _rowSel >= 0: PickFilter(_rowSel); return true;
            case Keys.Delete when shift && _rowSel >= 0: ForgetFilter(_rowSel); return true;
        }
        return false;
    }
}
