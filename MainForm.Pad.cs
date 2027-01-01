namespace Twin;

// MainForm: Twinpad, the text editor in a window of its own (PadForm), and a text that comes back from it.
internal sealed partial class MainForm
{
    private void OpenPad(string? path)
    {
        try { TwinWindows.OpenPad(path); }
        catch (Exception ex) { _active.ShowMessage(ex); }
    }


    private void PopIn(string path)
    {
        if (OnlinePath.Is(path) && !OnlineServices.Of(path).Ready(path)) { _active.ShowMessage(OnlineServices.NotReady(path)); return; }
        _active.PopIn(path);
        _active.Focus();
    }
}
