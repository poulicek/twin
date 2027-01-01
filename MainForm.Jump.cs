namespace Twin;

// MainForm: the jump list of the taskbar button (JumpList) and a favorite opened from it.
internal sealed partial class MainForm
{
    private readonly string? _favorite;      // the one to open at the start
    private JumpList? _jump;                 // (none while a picture is made: --shot)
    private string? _jumpState;

    private void StartJumpList()
    {
        _jump = new(gone => { try { BeginInvoke(() => _saved.HideFromJumpList(gone)); } catch (InvalidOperationException) { } });      // (closed meanwhile)
        ShowJumpList();
    }

    // Asked at every change and whenever the window is used again: Windows is told only what is new.
    private void ShowJumpList()
    {
        if (_jump == null || _saved.JumpListState is var now && now == _jumpState) return;
        _jumpState = now;
        _jump.Show(JumpRow.Of(_saved.ForJumpList()));
    }

    // From the jump list, in the window that is open already. It may have been saved by another window.
    private void GoTo(string favorite) { _s.Refresh(); OpenFavorite(_active, favorite); _active.Focus(); }
}
