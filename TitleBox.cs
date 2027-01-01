namespace Twin;

// The title over a text (the F3 view of Twin and Twinpad): seen as its words, lit under the mouse and a field with the keys (FieldBox.Quiet). While typed it offers what renaming does
// (EditSession.TitleItem): the remembered names (Up / Down), the variables of an open "[" and the name they give. What becomes of the words is the owner's: PaneView.Title, PadForm.Title.
internal sealed class TitleBox : FieldBox
{
    private readonly SessionField _field;
    private RenamePopup? _pop;
    private Form? _watched;
    private string _pick = "";      // the remembered name picked

    public Func<string> Titled = () => "";      // the path of the file titled ("" = none)
    public Func<(List<string> Folders, List<string> Files)?> Patterns = () => null;
    public Action<string, bool>? Used, Forgotten;
    public event Action? Done;      // the keys have gone elsewhere in the window

    public TitleBox()
    {
        Visible = false;
        Quiet = true;
        _field = new(Input, ShowOffer);
        Input.GotFocus += (_, _) => Offer();
        Input.LostFocus += (_, _) =>
        {
            HideOffer();
            if (IsHandleCreated) BeginInvoke(() => { if (!IsDisposed && Visible && !Input.Focused && FindForm()?.ContainsFocus == true) Done?.Invoke(); });      // (only now the focus is where it goes)
        };
    }

    private (string Name, string Folder) Split()
    {
        var path = Titled();
        var name = path.Length == 0 ? TextTitle.New : OnlinePath.Leaf(path);
        return (name, path.Length > name.Length ? path[..^name.Length].TrimEnd('\\', '/') : "");
    }

    // What the title comes to: the variables filled in for the file it names.
    public string Words() { var (name, folder) = Split(); return TextTitle.Expand(Text, name, folder, DateTime.Now); }

    private void Offer()
    {
        var path = Titled();
        if (path.Length == 0) return;
        if (_watched == null && (_watched = FindForm()) != null) { _watched.Deactivate += (_, _) => HideOffer(); _watched.LocationChanged += (_, _) => HideOffer(); }
        var (name, folder) = Split();
        var e = new Entry { Time = DateTime.Now };
        e.Rename(name);
        var (folders, files) = Patterns() ?? (new List<string>(), new List<string>());
        _field.Start(EditSession.TitleItem(new(new[] { e }, _ => folder, _ => path, () => null, folders, files), Text));
        _pick = "";
        if (_pop == null)
        {
            _pop = new RenamePopup();
            _pop.Picked += _field.PickOffered;
            _pop.Forget += _field.Forget;
            Theme.Changed += () => _pop.Invalidate();
        }
        ShowOffer();
    }

    private void ShowOffer()
    {
        if (_field.Session is not { } s || _pop == null) return;
        foreach (var (pattern, isFolder) in s.TakeForgotten()) Forgotten?.Invoke(pattern, isFolder);
        _pick = s.PickedPattern;
        _field.Write(caret: false);
        _pop.Offer(s.View, RectangleToScreen(ClientRectangle), (int)Math.Round(380 * DeviceDpi / 96f));
        if (!_pop.Visible && FindForm() is { } form) _pop.Show(form);
    }

    public void HideOffer() { _field.End(); _pop?.Hide(); }

    // A name with variables was used: offered the next time, as after F2.
    public void Remember(string typed)
    {
        if (NamePatterns.Worth(typed, _pick.Length > 0 ? _pick : null) is { } p) Used?.Invoke(p, false);
        _pick = "";
    }

    // Is the key one of the offer's?
    public bool OfferKey(Keys key)
    {
        var v = _field.Session?.View;
        bool vars = v is { Vars.Count: > 0 }, walks = vars || v is { Pats.Count: > 0 };
        EditSession.EditKey? k = key switch
        {
            Keys.Down when walks => EditSession.EditKey.Down,
            Keys.Up when vars || v is { PatSel: >= 0 } => EditSession.EditKey.Up,
            Keys.Enter when vars && v!.VarSel >= 0 => EditSession.EditKey.Enter,
            Keys.Tab when vars => EditSession.EditKey.Tab,
            Keys.Shift | Keys.Delete when v is { PatSel: >= 0 } => EditSession.EditKey.Forget,
            _ => null,
        };
        if (k is not { } act) return false;
        _field.Key(act);
        return true;
    }

    // Up where there is nothing else it does walks the remembered names.
    public bool OfferUp()
    {
        if (_field.Session?.View is not { Pats.Count: > 0 }) return false;
        _field.Key(EditSession.EditKey.Up);
        return true;
    }

    // The file `from`, shown in `editor`, gets the name `name`. `taken`: the names a server has (null: asked of the disk). Throws what stands in the way.
    public static async Task RenameFile(TextEditor editor, string from, string name, ICollection<string>? taken = null)
    {
        if (Renaming.Problem([new(from, false, name)], taken == null ? null : taken.Contains) is { } problem) throw new IOException(problem);
        IPlace place = OnlinePath.Is(from) ? new OnlinePlace(_ => false) : new DiskPlace();
        await editor.Rename(from, from[..^OnlinePath.Leaf(from).Length] + name, () => PlaceOperations.Rename(place, from, false, name));
    }
}
