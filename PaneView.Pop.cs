namespace Twin;

// PaneView: the shown text goes into a window of its own (Twinpad) and the view closes; back in, its preview is open.
internal sealed partial class PaneView
{
    public event Action<string>? PopRequested;      // the file to open there

    // In the viewer: the button is there for a text file (a book or one in an archive is only read here).
    private bool CanPop => _of is { InZip: false, Current: { } it } && Commands.IsText(it);

    // The shown text. It is saved first, and renamed when its title was changed; what cannot be saved stays here.
    public async void PopOut()
    {
        if (_viewer is not { TextShown: true, CanPop: true } v) return;
        if (!await v.RenameByTitle() || _viewer != v) return;
        var path = v._text.Path;
        if ((await v.EndEdit()).Length > 0) return;
        if (_viewer == v) CloseFull();
        if (path.Length > 0) PopRequested?.Invoke(path);
    }

    private bool _wantPreview;      // the place being opened is to have the preview of its item open

    // A text comes back from its window: the list goes to it, its preview as wide as the panel is.
    public void PopIn(string path)
    {
        if (_lister is { } list) { list.Focus(); list.PopIn(path); return; }      // (the list beside the tiles)
        Navigate(PaneLocation.ParentOf(path) ?? "", OnlinePath.Leaf(path));
        _wantPreview = true;
    }
}
