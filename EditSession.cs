namespace Twin;

// One use of the panel's inline editor, from the key that opens it until Enter or Esc. It owns the typed text and its selection, what is suggested, what
// is picked, and what Enter means; it knows nothing of the TextBox, the list, the popups or the disk. The panel (PaneView) feeds it what the user did
// (`Typed`, `Moved`, `Key`, `Pick`, `Forget`), draws `View` and carries out the one `Outcome` that `Commit` gives. Tested in tests/EditSessionTests.cs.
internal sealed class EditSession
{
    public enum Kind { NewItem }
    public enum EditKey { Up, Down, Enter, Tab, Forget }

    public const string NewHint = "Type [ for variables:  [Name]   [D] date   [C] number   [F] folder";

    // What a new-item session is given at the start; it creates and asks for nothing else.
    public sealed record NewContext(
        string Folder,                                  // the folder it is made in ([F] is its name)
        bool Online,                                    // OneDrive: a name is taken when the list has it, not the disk
        Func<HashSet<string>> Listed,                   // names in the list (not the item being made), compared without case
        Func<string, bool> OnDisk,                      // is this name taken in the folder on disk (always false online)
        List<NewChoice> Choices,                        // the folder and the file types
        IReadOnlyList<string> FolderPatterns,           // remembered names with variables
        IReadOnlyList<string> FilePatterns,
        Func<DateTime>? Now = null);                    // the clock, read once for each answer

    // What Enter comes to. `Remember` = a name with variables was used: the panel passes it on.
    public abstract record Outcome { public (string Pattern, bool Folder)? Remember { get; init; } }
    public sealed record Nothing : Outcome;                                  // nothing was typed
    public sealed record Refused(string Message) : Outcome;                  // not a name that can be made
    public sealed record MakeItem(string Name, NewChoice Type) : Outcome;    // "a\b" makes the folder "a" on the way

    // What the panel shows: the text, the rows of types and remembered names, the variables of an open "[", and the line below.
    public sealed record Display(string Text, int SelStart, int SelLen, IReadOnlyList<NewChoice> Rows, int RowSel,
        IReadOnlyList<RenameMask.Var> Vars, int VarSel, string Note, bool NoteBad, NewChoice? Shape);

    public Kind Mode { get; }

    private readonly NewContext _ctx;
    private readonly List<NewChoice> _all;
    private List<NewChoice> _pats = new(), _shown = new();
    private NewChoice? _cur, _picked, _shape;      // what the typed name makes; what was suggested or picked; what the new row shows
    private string _text = "", _stem = "New folder", _auto = "";      // _auto: the name that was put there, not typed: a "[D]" in it is text
    private string? _pat;      // the pattern picked last: what is remembered when an own name was typed over its [Name]
    private int _selStart, _selLen;
    private List<RenameMask.Var> _sugg = new();
    private int _sugSel = -1, _sugTok = -1;
    private readonly Queue<(string Pattern, bool Folder)> _forgotten = new();

    private EditSession(NewContext c) { Mode = Kind.NewItem; _ctx = c; _all = c.Choices; }

    public static EditSession NewItem(NewContext c)
    {
        var s = new EditSession(c);
        s._text = s._auto = s.UniqueName("New folder");
        s._selLen = s._text.Length;
        var folder = c.Choices.First(x => x.IsFolder);
        s._pats = c.FolderPatterns.Select(t => new NewChoice { Pattern = t, Label = t, IsFolder = true, Icon = folder.Icon })
            .Concat(c.FilePatterns.Select(t => { var p = s.PatternType(t); return new NewChoice { Pattern = t, Label = t, Ext = p.Ext, Icon = p.Icon }; })).ToList();
        s._shown = s._pats.Concat(c.Choices).ToList(); s._cur = s._picked = folder;
        if (c.Choices.FirstOrDefault(x => x.IsDefault) is { } dc) s.ApplyChoice(dc, true);
        s.Recompute();
        return s;
    }

    public string Text => _text;

    public Display View => new(_text, _selStart, _selLen, _shown, _cur == null ? -1 : _shown.IndexOf(_cur), _sugg, _sugSel, Note(out var bad), bad, _shape);

    // the remembered names the user forgot since the last call
    public List<(string Pattern, bool Folder)> TakeForgotten() { var l = _forgotten.ToList(); _forgotten.Clear(); return l; }

    // ---- what the user does ----

    // The text changed by typing (or pasting, or deleting).
    public void Typed(string text, int selStart, int selLen)
    {
        _text = text; _selStart = selStart; _selLen = selLen;
        Retype(); Recompute();
    }

    // The caret or the selection moved (the variables offered depend on where the caret is).
    public void Moved(string text, int selStart, int selLen) { _text = text; _selStart = selStart; _selLen = selLen; Recompute(); }

    // Up / Down walk the variables of an open "[", else the rows; Enter takes the highlighted variable; Tab the highlighted or the first;
    // Forget drops the remembered name that is picked. true = the key was used.
    public bool Key(EditKey key)
    {
        if (key == EditKey.Tab) { if (_sugg.Count == 0) return false; ApplySugg(_sugSel >= 0 ? _sugSel : 0); return true; }
        if (_sugg.Count > 0 && key is EditKey.Up or EditKey.Down)
        {
            int n = _sugg.Count;
            _sugSel = key == EditKey.Down ? (_sugSel + 1) % n : (_sugSel <= 0 ? n - 1 : _sugSel - 1);
            return true;
        }
        if (_sugg.Count > 0 && key == EditKey.Enter && _sugSel >= 0) { ApplySugg(_sugSel); return true; }
        if (key == EditKey.Forget) { if (_cur?.Pattern == null) return false; Forget(_shown.IndexOf(_cur)); return true; }
        if (key is EditKey.Up or EditKey.Down)
        {
            int i = _shown.IndexOf(_cur!) + (key == EditKey.Down ? 1 : -1);
            i = (i + _shown.Count) % _shown.Count;
            Pick(_shown[i]); Recompute();
            return true;
        }
        return false;
    }

    // A click on a row.
    public void PickRow(int i) { if (i < 0 || i >= _shown.Count) return; Pick(_shown[i]); Recompute(); }

    // A click on a variable.
    public void PickVar(int i) { ApplySugg(i); }

    // The × of a row, or Shift+Del on it: a remembered name goes from the list; what is typed stays.
    public void Forget(int i)
    {
        if (i < 0 || i >= _shown.Count || _shown[i] is not { Pattern: { } text } row) return;
        _pats.Remove(row); _shown.Remove(row);
        if (_cur == row) _cur = ResolveNew(_text).Choice;
        _forgotten.Enqueue((text, row.IsFolder));
        Recompute();
    }

    // Enter.
    public Outcome Commit()
    {
        string raw = _text.Trim();
        var (nc, name) = ResolveNew(raw, true);
        string? pattern = raw != _auto ? NamePatterns.Of(_text, _pat) : null;      // as typed, spaces too
        if (pattern != null && !nc.IsFolder) pattern = NamePatterns.ForFile(pattern, nc, _all);
        if (raw.Length == 0) return new Nothing();
        if (NewName.Problem(raw, name) is { } problem) return new Refused(problem);
        return new MakeItem(name, nc) { Remember = pattern == null ? null : (pattern, nc.IsFolder) };
    }

    // ---- inside ----

    private bool NewVars(string text) => text.Trim() != _auto && RenameMask.HasVars(text);

    // What Enter would make of the typed name, with the variables filled in (`commit`: also names taken on disk count).
    private (NewChoice Choice, string Name) ResolveNew(string text, bool commit = false)
    {
        if (!NewVars(text)) return NewName.Decide(text, _picked!, _all);
        var names = _ctx.Listed();
        return NewName.Resolve(text, _picked!, _all, SuggestedStem(_picked!), _ctx.Folder, n => names.Contains(n) || commit && _ctx.OnDisk(n), (_ctx.Now ?? (() => DateTime.Now))());
    }

    private static string SuggestedStem(NewChoice c) => c.IsFolder ? "New folder" : c.DefaultStem ?? "New " + c.Label;

    private string UniqueName(string name)
    {
        string stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name);
        string n = name;
        var listed = _ctx.Online ? _ctx.Listed() : null;
        bool Taken(string x) => listed != null ? listed.Contains(x) : _ctx.OnDisk(x);
        for (int i = 2; Taken(n); i++) n = $"{stem} ({i}){ext}";
        return n;
    }

    // The type a file pattern makes: the one of its ending, else the file type picked, else the first one.
    private NewChoice PatternType(string text)
    {
        var ext = text.LastIndexOf('.') is var d and > 0 ? text[(d + 1)..] : "";
        return _all.FirstOrDefault(c => !c.IsFolder && c.Ext.Equals(ext, StringComparison.OrdinalIgnoreCase))
            ?? (_picked is { IsFolder: false } p ? p : _all.FirstOrDefault(c => !c.IsFolder && c.Pack == null) ?? _all[0]);
    }

    private void Pick(NewChoice row) { if (row.Pattern != null) ApplyPattern(row); else ApplyChoice(row, true); }

    // A remembered pattern: its text, with [Name] selected to be typed over.
    private void ApplyPattern(NewChoice row)
    {
        var text = row.Pattern!;
        _picked = row.IsFolder ? _all.First(c => c.IsFolder) : PatternType(text);
        _pat = text; _auto = "";
        _text = text;
        ApplyChoice(ResolveNew(text).Choice, false);
        _cur = row;
        (_selStart, _selLen) = NamePatterns.Selection(text, row.IsFolder);
    }

    private void ApplyChoice(NewChoice c, bool setText)
    {
        var prev = _cur; _cur = c; _shape = c;
        if (!setText) return;
        _picked = c;
        string full = NewName.As(c, _text, prev ?? c), t = c.IsFolder ? full : full[..^(c.Ext.Length + 1)];
        string def = SuggestedStem(c);
        bool untouched = string.Equals(t, _stem, StringComparison.OrdinalIgnoreCase) || string.Equals(t, UniqueName(_stem), StringComparison.OrdinalIgnoreCase);
        string stem = untouched ? def : t;
        if (untouched) _stem = def;
        string name = c.IsFolder ? stem : stem + "." + c.Ext;
        if (untouched) name = UniqueName(name);
        _auto = untouched ? name : "";
        _text = name;
        _selStart = 0; _selLen = c.IsFolder ? name.Length : Math.Max(0, name.Length - c.Ext.Length - 1);
    }

    // What the typed text makes: an ending that is a known type decides the type, and narrows the suggestions.
    private void Retype()
    {
        var (now, name) = ResolveNew(_text);
        if (now != _cur) ApplyChoice(now, false);
        _shown = _pats.Concat(NewName.Suggest(NewVars(_text) ? name : _text, now, _all)).ToList();
    }

    private void ApplySugg(int i)
    {
        if (i < 0 || i >= _sugg.Count || _sugTok < 0) return;
        int caret = Math.Clamp(_selStart, 0, _text.Length);
        string tok = _sugg[i].Token; int at = _sugTok;
        _text = _text[..at] + tok + _text[caret..];
        _selStart = at + tok.Length; _selLen = 0;
        Retype();
        _sugSel = -1;
        Recompute();
    }

    // The variables offered: the caret sits in an open "[..."
    private void Recompute()
    {
        int caret = Math.Clamp(_selStart, 0, _text.Length);
        var sugg = new List<RenameMask.Var>();
        _sugTok = -1;
        int lb = caret > 0 ? _text.LastIndexOf('[', caret - 1) : -1;
        if (lb >= 0 && !_text.AsSpan(lb, caret - lb).Contains(']'))
        {
            _sugTok = lb;
            string typed = _text.Substring(lb, caret - lb);
            sugg = RenameMask.NewVars.Where(v => v.Token.StartsWith(typed, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        if (!sugg.SequenceEqual(_sugg)) _sugSel = -1;
        _sugg = sugg;
        if (_sugSel >= sugg.Count) _sugSel = -1;
    }

    // The line under the list: a hint, or the name the variables give.
    private string Note(out bool bad)
    {
        string note = NewHint; bad = false;
        if (NewVars(_text)) { var n = ResolveNew(_text).Name; bad = NewName.Problem(_text, n) != null; note = "\u2192  " + (n.Length == 0 ? "(empty)" : n); }
        if (_sugg.Count > 0 && note == NewHint) note = "";
        return note;
    }
}
