namespace Twin;

// TextEditor: a new text of Twin Pad, which has no name until the user gives it one, and "Save as". It is never saved on its own: the host asks for a place (SaveAsked, SaveAs)
// and about a text that would be lost (HasUnsaved). Tests: tests/PadFormTests.cs.
internal sealed partial class TextEditor
{
    public const Keys PopKey = Keys.Control | Keys.Shift | Keys.F3;      // out of Twin into Twin Pad, and back

    public bool Untitled { get; private set; }
    public event Action? SaveAsked;      // Ctrl+S over a text without a name
    public event Action? PopAsked;
    public string FilePath => _path;     // "" = none
    public string AllText => _doc?.Text ?? "";
    public bool HasUnsaved => _doc is { Unsaved: true };

    // Holds nothing: a text without a name is written by SaveAs only.
    private sealed class Nowhere : ITextStore
    {
        public bool ReadOnly => false;
        public byte[] Read(int limit) => [];
        public void Write(byte[] bytes) => throw new IOException("The text has no name yet");
    }

    public void OpenUntitled()
    {
        CloseFind();
        Tell(Finish());
        _load++; Untitled = true; _loading = false;
        ForgetThumbs();
        _view = new();
        AtOnce(() => { Fill(""); _doc = TextDocument.Open(new Nowhere()).Doc; _edits = true; Lock(); Restyle(true); }, 0);
        UpdateTags();
        ModeChanged();
        Say("New text");
    }

    // The text goes on in this file of this PC, with its undo; a file that is there is written over. False = it could not (the status says why).
    public async Task<bool> SaveAs(string path)
    {
        if (_doc is not { } doc || Busy) return false;
        if (!Untitled && path.Equals(_path, StringComparison.OrdinalIgnoreCase)) { await Save(); return !doc.Unsaved; }
        _auto.Stop();
        var job = Begin(Work.Storing, doc);      // (nothing is typed while it changes places)
        try
        {
            if (!Untitled) await Saves.After(_path);
            await Saves.Run(path, doc, () => doc.SaveTo(bytes => TextStores.Put(path, bytes)));
            if (doc != _doc) return true;
            (Untitled, _path) = (false, path);
            ChangesFromHere();
            ForgetThumbs();
            Say("Saved");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { Say("Not saved: " + ex.Message); return false; }
        finally { End(job); Relook(Anew.Look | Anew.Rules); }
    }

    // Windows shuts down: a text without a name is kept as a copy.
    public string KeepUntitled() => Untitled && _doc is { Unsaved: true } doc ? doc.KeepCopy(PadStart.Suggest(doc.Text), KeepIn) : "";
}
