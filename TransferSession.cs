namespace Twin;

// One use of the F5 / F6 field, from the dialog's opening until OK: the text below the fixed folder ("dirs\name mask"), its selection, the variables of an open "[",
// the remembered names offered for the part the caret is in, the one picked, and the choice "as ZIP archive" with the text of each of its two modes.
// "Skip existing" is a choice of its own (`Skip`), not together with the archive. With a filter (`Context.Files`) the items come later and change (`SetItems`, `Start`).
// It owns all of that and what OK comes to; it knows nothing of the TextBox, the popup, the disk or the clock (given at the start). The dialog (TransferDialog)
// feeds it what the user did (`Typed`, `Key`, `PickRow`, `PickVar`, `Forget`, `SetZip`), draws `View` and carries out the one `Outcome` that `Commit` gives.
// What it shares with renaming (EditSession) is in NamePatterns. Tested in tests/TransferSessionTests.cs.
internal sealed class TransferSession
{
    public const string Hint = "Type [ for variables:  [Name]   [E] extension   [C] counter   [D] date";
    public const string ZipQuestion = "Name of the ZIP archive:";

    // What it is given at the start.
    public sealed record Context(
        IReadOnlyList<Entry> Items,
        string Root,                                    // the fixed folder (its name is [F] while there is no folder of its own below it)
        string Question,                                // what the field is for, when it names the items
        string ZipBase,                                 // the name of the folder the items are in (the archive's name for several items)
        IReadOnlyList<string> FolderPatterns,           // remembered names with variables
        IReadOnlyList<string> FilePatterns,
        Func<DateTime>? Now = null,
        bool Skip = false,                              // "Skip existing" as it starts
        bool Files = false,                             // the items are the files a filter finds: none yet
        string? ZipOnly = null,                         // why a plain copy cannot go there: the items can only be packed into an archive (the dialog starts as one and stays one)
        Func<Entry, string>? PathOf = null);            // where an item is, for what a name asks of the file itself ([DT])

    // What the dialog shows: the text and its selection, the label above, whether anything is suggested (not for the archive's name), the variables of an open "[",
    // the remembered names (shown while no variable list is open) and the line below (what is wrong, else the hint).
    public sealed record Display(string Text, int SelStart, int SelLen, string Label, bool Suggest,
        IReadOnlyList<RenameMask.Var> Vars, int VarSel, IReadOnlyList<string> Rows, int RowSel, string Hint);

    // What OK comes to: the result (Zip set for an archive) or what is wrong, and the names to remember (folders for the parts before the last "\", the name for the last).
    public sealed record Outcome(TransferName.Result? Result, string? Problem, IReadOnlyList<(string Pattern, bool Folder)> Remember);

    public bool AsZip { get; private set; }
    private bool _skip;
    public bool Skip { get => _skip && !AsZip; set => _skip = value; }      // (an archive is new)
    public bool CanSkip => !AsZip;

    private readonly Context _c;
    private IReadOnlyList<Entry> _items;
    public string Root { get; set; }      // (an import can go to another folder)
    private string _start;      // what the field began with
    private const int Looked = 500;      // while typing, that many items are tried; OK tries them all
    private readonly List<string> _folderPats, _filePats;
    private string _text, _otherText = "";      // the text of the mode that is on; what was left in the other one ("" = never used)
    private int _selStart, _selLen;
    private List<RenameMask.Var> _vars = new();
    private List<NamePatterns.Row> _rows = new();
    private int _tok = -1, _varSel = -1, _rowSel = -1;
    private string _rowText = "", _picked = "";      // what picking put in the field; the last name picked (the part after the last "\")
    private readonly Queue<(string Pattern, bool Folder)> _forgotten = new();

    public TransferSession(Context c)
    {
        _c = c; _folderPats = c.FolderPatterns.ToList(); _filePats = c.FilePatterns.ToList();
        _items = c.Items; Root = c.Root; _skip = c.Skip;
        _text = _start = c.Files ? TransferName.Many : TransferName.Default(c.Items);
        (_selStart, _selLen) = c.Files ? (0, _text.Length) : TransferName.Selection(c.Items);
        Recompute();
        if (c.ZipOnly != null) SetZip(true);
    }

    public string Text => _text;

    // The files the filter found.
    public void SetItems(IReadOnlyList<Entry> items) => _items = items;

    // Another filter suggests another name; one the user typed stays.
    public void Start(string text)
    {
        if (_text == _start) { _text = text; (_selStart, _selLen) = (0, text.Length); Recompute(); }
        _start = text;
    }

    public Display View
    {
        get
        {
            if (AsZip) return new(_text, _selStart, _selLen, _c.ZipOnly is { } why ? why + ". Pack the items into a ZIP archive instead:" : ZipQuestion, false, Array.Empty<RenameMask.Var>(), -1, Array.Empty<string>(), -1, "");
            var tried = _items.Count > Looked ? _items.Take(Looked).ToList() : _items;
            TakenDate.Ready(_text, tried, _c.PathOf);
            var (_, problem) = TransferName.Resolve(_text, tried, Root, Now, Skip);
            return new(_text, _selStart, _selLen, _c.Question, true, _vars, _varSel, _rows.Select(r => r.Show).ToList(), _rowSel, problem ?? Hint);
        }
    }

    // the remembered names the user forgot since the last call
    public List<(string Pattern, bool Folder)> TakeForgotten() { var l = _forgotten.ToList(); _forgotten.Clear(); return l; }

    private DateTime? Now => _c.Now?.Invoke();

    // ---- what the user does ----

    // The text, or the caret / selection in it, changed by the user.
    public void Typed(string text, int selStart, int selLen) { _text = text; _selStart = selStart; _selLen = selLen; Recompute(); }

    // Up / Down walk the variables of an open "[", else the remembered names (the picked one goes into the field); Enter takes the highlighted variable;
    // Tab the highlighted one or the first; Forget drops the remembered name that is picked. true = the key was used.
    public bool Key(EditSession.EditKey key)
    {
        if (key == EditSession.EditKey.Tab) { if (_vars.Count == 0) return false; ApplyVar(_varSel >= 0 ? _varSel : 0); return true; }
        if (key == EditSession.EditKey.Enter) { if (_vars.Count == 0 || _varSel < 0) return false; ApplyVar(_varSel); return true; }
        if (key is EditSession.EditKey.Up or EditSession.EditKey.Down)
        {
            bool down = key == EditSession.EditKey.Down;
            if (_vars.Count > 0) { _varSel = NamePatterns.Cycle(_varSel, _vars.Count, down); return true; }
            if (_rows.Count > 0) { PickRow(NamePatterns.Cycle(_rowSel, _rows.Count, down)); return true; }
            return false;
        }
        if (key == EditSession.EditKey.Forget && _rowSel >= 0) { Forget(_rowSel); return true; }
        return false;
    }

    // A click on a variable.
    public void PickVar(int i) => ApplyVar(i);

    // A remembered name replaces the part the caret is in; its [Name] is selected to be typed over.
    public void PickRow(int i)
    {
        if (i < 0 || i >= _rows.Count) return;
        var (s, e, last) = TransferName.Segment(_text, _selStart);
        var row = _rows[i];
        _text = _text[..s] + row.Show + _text[e..];
        _rowSel = i; _rowText = _text; if (last) _picked = row.Show;
        var (st, len) = NamePatterns.Selection(row.Show, false); _selStart = s + st; _selLen = len;
        Recompute();
    }

    // The × of a row, or Shift+Del on it: a remembered name goes from the list; what is typed stays.
    public void Forget(int i)
    {
        if (i < 0 || i >= _rows.Count) return;
        var row = _rows[i]; _rows.RemoveAt(i); _rowSel = -1;
        foreach (var (text, folder) in row.From)
        {
            (folder ? _folderPats : _filePats).RemoveAll(x => x.Equals(text, StringComparison.OrdinalIgnoreCase));
            _forgotten.Enqueue((text, folder));
        }
        Recompute();
    }

    // The choice before confirming: the field then names the archive (nothing is renamed), else it names the items. Each mode keeps its own text.
    public void SetZip(bool on)
    {
        if (on == AsZip || (!on && _c.ZipOnly != null)) return;
        (_text, _otherText) = (_otherText, _text);
        AsZip = on; _vars = new(); _rows = new(); _tok = _varSel = _rowSel = -1;
        if (on)
        {
            if (_text.Length == 0) _text = TransferName.ZipDefault(_items, _c.ZipBase) + ".zip";
            _selStart = 0; _selLen = _text.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? _text.Length - 4 : _text.Length;
        }
        else
        {
            (_selStart, _selLen) = _text == TransferName.Default(_items) ? TransferName.Selection(_items) : (0, 0);
            Recompute();
        }
    }

    // OK: what is typed must lead to names (or to the archive's path); the names with variables are remembered (not for an archive).
    public Outcome Commit()
    {
        var none = Array.Empty<(string, bool)>();
        TakenDate.Ready(_text, AsZip ? _items.Take(1) : _items, _c.PathOf);
        if (AsZip)
        {
            var (path, problem) = TransferName.ResolveZip(_text, _items, Root, _c.ZipBase, Now);
            return path == null ? new(null, problem, none) : new(new TransferName.Result(new(), new()) { Zip = path }, null, none);
        }
        var (res, bad) = TransferName.Resolve(_text, _items, Root, Now, Skip);
        if (res == null) return new(null, bad, none);
        if (_c.Files && _text == _start) return new(res, null, none);      // (the suggested name is always there)
        var parts = _text.Split('\\', '/');
        var remember = new List<(string, bool)>();
        foreach (var d in parts[..^1]) if (NamePatterns.Of(d, null) is { } p) remember.Add((p, true));
        if (NamePatterns.Worth(parts[^1], _picked.Length > 0 ? _picked : null) is { } n) remember.Add((n, false));
        return new(res, null, remember);
    }

    // ---- inside ----

    private void ApplyVar(int i)
    {
        if (i < 0 || i >= _vars.Count || _tok < 0) return;
        (_text, _selStart) = NamePatterns.InsertVar(_text, _selStart, _tok, _vars[i].Token);
        _selLen = 0; _varSel = -1;
        Recompute();
    }

    // The variables of an open "[" and the remembered names for the part the caret is in (folders for the parts before the last "\", names for the last one).
    private void Recompute()
    {
        if (AsZip) return;      // the field names the archive: nothing to suggest
        if (_rowSel >= 0 && _text != _rowText) _rowSel = -1;      // typed over
        var (tok, vars) = NamePatterns.OpenVars(_text, _selStart, RenameMask.Vars);
        _tok = tok;
        if (!vars.SequenceEqual(_vars)) _varSel = -1;
        _vars = vars; if (_varSel >= vars.Count) _varSel = -1;
        bool last = TransferName.Segment(_text, _selStart).Last;      // the name: as when renaming; a folder part: the folders as they are
        _rows = vars.Count > 0 ? new() : NamePatterns.Rows(_folderPats, last ? _filePats : Array.Empty<string>(), last);
        if (_rowSel >= _rows.Count) _rowSel = -1;
    }
}
