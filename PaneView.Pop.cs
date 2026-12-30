namespace Twin;

// PaneView: the shown text goes into a window of its own (Twin Pad) and the view closes; back in, it is shown in Notes.
internal sealed partial class PaneView
{
    public event Action<string?>? PopRequested;      // the file to open there; null = a new text

    // In the viewer: the button is there for a text file (a book or one in an archive is only read here).
    private bool CanPop => Drafting || _of is { InZip: false, Current: { } it } && Commands.IsText(it);

    // The text under the cursor, shown or not. It is saved first, and renamed when its title was changed; what cannot be saved stays here.
    public async void PopOut()
    {
        if (_viewer is { } v && (v.Drafting || v.TextShown))
        {
            if (!v.CanPop) return;
            if (!await v.RenameByTitle() || _viewer != v) return;
            var (path, draft) = (v._text.Path, v._text.Draft);
            if ((await v.EndEdit()).Length > 0) return;
            if (_viewer == v) CloseFull();      // (not by the user: a favorite still opens its notes)
            PopRequested?.Invoke(draft != null ? draft.Path : path.Length > 0 ? path : null);
        }
        else if (Current is { } it && !InZip && Commands.IsText(it))
        {
            var path = PathOf(it);
            if (_viewer != null) CloseFull();
            PopRequested?.Invoke(path);
        }
    }

    // A text comes back from its window.
    public void PopIn(string path) => Navigate(PaneLocation.ParentOf(path) ?? "", OnlinePath.Leaf(path), view: PanelView.Notes);
}
