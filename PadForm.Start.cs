using System.Runtime.InteropServices;

namespace Twin;

// PadForm: its start. What a thread can do is done while the window is made: the settings and the file are read, the fonts, the edit box's library and the reading of Markdown made ready.
// The window shows with its text in place and without a white flash (FirstShow); a file that takes longer (one kept online) comes into the open window.
internal sealed partial class PadForm
{
    private const int Patience = 600;      // the longest wait for the file, in ms

    private readonly FirstShow _show;
    private readonly Task<TextEditor.Contents>? _ahead;
    private bool _open;      // on the screen

    // For the program's first and only window.
    public static PadForm Launch(string? file)
    {
        var settings = Task.Run(() => Settings.Load());
        new Thread(Ui.Warm) { IsBackground = true }.Start();
        _ = Task.Run(() => LoadLibrary("msftedit.dll"));
        // (a file of an online drive needs the settings first)
        var ahead = file == null || OnlinePath.Is(file) ? null : Task.Run(() => TextEditor.ContentsOf(file));
        _ = Task.Run(() => MarkdownStyle.Of("# A\n- **b** #c [d](e)\n\n| f | g |\n|---|---|\n| h | `i` |\n"));
        return new(file, settings.GetAwaiter().GetResult, ahead);
    }

    private void Ground(Graphics g) => g.Clear(Theme.P.Back);

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (_first == null) { _editor.OpenUntitled(); Named(); return; }
        if (_ahead != null) Task.WaitAny([_ahead], Patience);
        _ = Open(_first, _ahead);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _open = true;
        _editor.Shown();
        FollowPin();
        if (!_s.KeepFile) BeginInvoke(() => PadRegister.RefreshFileIcon());      // (a test leaves Windows alone)
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint LoadLibrary(string name);
}
