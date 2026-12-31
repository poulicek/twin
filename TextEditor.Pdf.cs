namespace Twin;

// TextEditor: "Save as PDF…" in the right-click menu and the button in the view's header. The whole text as it is shown now, folded and unsaved lines too (made by TextPdf). Not in a sticky note, which has no foot to say how it went.
internal sealed partial class TextEditor
{
    private bool _savingPdf;
    public bool CanSavePdf => _doc != null || _loading;      // (not a text shown in part; while it opens nobody knows yet)

    // Asks where: Windows' own dialog, in the folder of the file (an online one: where it was last).
    internal static Func<IWin32Window?, string, string?> AskPdf = (owner, path) =>
    {
        using var d = new SaveFileDialog
        {
            Title = "Save as PDF", Filter = "PDF (*.pdf)|*.pdf", DefaultExt = "pdf", AddExtension = true, OverwritePrompt = true,
            FileName = Path.GetFileNameWithoutExtension(TextSaves.Name(path)) + ".pdf",
        };
        if (!OnlinePath.Is(path)) d.InitialDirectory = Path.GetDirectoryName(path);
        return d.ShowDialog(owner) == DialogResult.OK ? d.FileName : null;
    };

    internal async Task SavePdf()
    {
        if (_savingPdf || _doc is not { } doc) return;
        var (text, title) = (Source(_box.Text), Path.GetFileNameWithoutExtension(TextSaves.Name(_path)));
        _savingPdf = true;
        try
        {
            if (AskPdf(FindForm(), _path) is not { } to) return;
            void Tell(string status) { if (!IsDisposed && doc == _doc) Say(status); }      // (another file may be shown by now)
            Tell("Making the PDF…");
            try { await Task.Run(() => TextPdf.Save(text, title, to)); Tell("Saved as " + Path.GetFileName(to)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!IsDisposed) Lost?.Invoke("PDF not saved: " + ex.Message);
                Tell("PDF not saved");
            }
        }
        finally { _savingPdf = false; }
    }
}
