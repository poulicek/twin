namespace Twin;

// PadForm: the day the file was made, in the header left of the buttons; a click changes it by the calendar (rules: CreatedDate), as over a text in Twin (PaneView.Created).
// Of a new text it is the day its file will get with the first save. Not known, and not shown, of a file of an online drive. Tests: tests/PadFormTests.cs.
internal sealed partial class PadForm
{
    private DateTime? _made, _day;      // of the file; picked for a new text
    private Rectangle _rDay;

    internal DateTime? DayShown => _editor.Untitled ? _day ?? DateTime.Now : _made;
    private bool DaySets => _editor.CanEdit && (_editor.Untitled || CreatedDate.CanSet(_editor.FilePath));
    private string DayTip => DayShown is not { } day ? "" : (_editor.Untitled ? $"The file will be created with the date {CreatedDate.Day(day)}" : $"Created {day:d MMM yyyy, HH:mm}") + " (click to change the day)";

    private void ReadMade(string path)
    {
        _made = null;
        if (path.Length > 0 && !OnlinePath.Is(path)) try { if (File.Exists(path)) _made = File.GetCreationTime(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void PickDay(int button, Point below)
    {
        if (!DaySets || DayShown is not { } was) return;
        var path = _editor.FilePath;
        _held = button;
        TextEditor.ShowCalendar(_editor, below, was, day =>
        {
            _editor.Focus();
            if (path == _editor.FilePath) _ = SetDay(day);
        }, () => { _held = -1; Invalidate(); });
    }

    // The time of day stays.
    internal async Task SetDay(DateTime day)
    {
        if (DayShown is not { } was || CreatedDate.On(day, was) is var made && made == was) return;
        if (_editor.Untitled) { _day = made; Refit(); return; }
        var path = _editor.FilePath;
        await _editor.Save();
        await SetMade(path, made);
        if (!IsDisposed && path == _editor.FilePath) Named();
    }

    private async Task SetMade(string path, DateTime made)
    {
        try
        {
            await TextSaves.Shared.After(path);
            await Task.Run(() => CreatedDate.Set(path, made, DateTime.Now));
        }
        catch (Exception ex) { if (!IsDisposed) _editor.Say("Date not changed: " + ex.Message); }
    }
}
