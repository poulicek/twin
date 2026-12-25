namespace Twin;

// One use of the panel's inline editor, from the key that opens it until Enter or Esc: naming a new item, renaming one item, renaming several with one mask, the address of an archive.
// It owns the typed text and its selection, what is suggested, what is picked, and what Enter means; it knows nothing of the TextBox, the list, the popups
// or the disk. The panel (PaneView) feeds it what the user did (`Typed`, `Moved`, `Key`, `PickRow`, `PickVar`, `Forget`), draws `View` and carries out the
// one `Outcome` that `Commit` gives. Tested in tests/EditSessionTests.cs.
internal sealed class EditSession
{
    public enum Kind { NewItem, RenameOne, RenameMany, Address, Title }
    public enum EditKey { Up, Down, Enter, Tab, Forget }

    public const string NewHint = "Type [ for variables:  [Name]   [D] date   [C] number   [F] folder";
    public const string RenameHint = "Type [ for variables:  [Name]   [E] extension   [C] counter   [D] date";
    public const int PreviewRows = 6;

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

    // The same for renaming: one item, or the marked ones with one mask.
    public sealed record RenameContext(
        IReadOnlyList<Entry> Items,
        Func<Entry, string> FolderOf,                   // the folder an item is really in (search results: its own)
        Func<Entry, string> PathOf,
        Func<HashSet<string>?> TakenPaths,              // OneDrive: the paths in the list (renaming checks them); null = the disk is asked
        IReadOnlyList<string> FolderPatterns,
        IReadOnlyList<string> FilePatterns,
        Func<DateTime>? Now = null);

    // The address typed in an archive (a folder shows it as the search box instead): a path to go to, a OneDrive link, or text to search for.
    public sealed record AddressContext(
        string Path,
        Func<string, (string Dir, string? Focus)?> Resolve,      // ~, shell:downloads, %ENV%, relative to the open place ... (Places.Resolve)
        bool CanSearch);                                         // anything that is not a path searches, where the place can be searched

    // What Enter comes to. `Remember` = a name with variables was used: the panel passes it on.
    public abstract record Outcome { public (string Pattern, bool Folder)? Remember { get; init; } }
    public sealed record Nothing : Outcome;                                  // nothing to do: the editor closes
    public sealed record Refused(string Message) : Outcome { public bool KeepOpen { get; init; } }      // said; the editor closes, unless KeepOpen
    public sealed record MakeItem(string Name, NewChoice Type) : Outcome;    // "a\b" makes the folder "a" on the way
    public sealed record RenameOne(Entry Item, string NewName) : Outcome;
    public sealed record GoTo(string Dir, string? Focus) : Outcome;           // navigate there, the cursor on Focus
    public sealed record OpenLink(string Link) : Outcome;                    // a OneDrive sharing link
    public sealed record Search(string Text) : Outcome;
    public sealed record RenameMany(IReadOnlyList<Entry> Items, List<string> Names, List<Renaming.Item> Plan) : Outcome;

    public sealed record Preview(string Old, string New, bool Bad);

    // What the panel shows: the text, the rows of types and remembered names (new item), the variables of an open "[", and the line below.
    // Renaming shows the remembered names (`Pats`, when no variable list is open) and what the names will be (`Preview`).
    public sealed record Display(string Text, int SelStart, int SelLen, IReadOnlyList<NewChoice> Rows, int RowSel,
        IReadOnlyList<RenameMask.Var> Vars, int VarSel, string Note, bool NoteBad, NewChoice? Shape,
        IReadOnlyList<string> Pats, int PatSel, IReadOnlyList<Preview> Preview, int More, string Hint);

    public Kind Mode { get; }

    private readonly NewContext? _ctx;
    private readonly RenameContext? _rc;
    private AddressContext? _addr;
    private readonly List<NewChoice> _all = new();
    private List<NewChoice> _pats = new(), _shown = new();
    private NewChoice? _cur, _picked, _shape;      // what the typed name makes; what was suggested or picked; what the new row shows
    private string _text = "", _stem = "New folder", _auto = "";      // _auto: the name that was put there, not typed: a "[D]" in it is text
    private string? _pat;      // the pattern picked last: what is remembered when an own name was typed over its [Name]
    private int _selStart, _selLen;
    private List<RenameMask.Var> _sugg = new();
    private int _sugSel = -1, _sugTok = -1;
    private readonly Queue<(string Pattern, bool Folder)> _forgotten = new();
    // renaming: the remembered names as they read for renaming (the item keeps its extension), and which one was picked
    private List<NamePatterns.Row> _rpats = new();
    private int _patSel = -1;
    private string _patText = "", _patPick = "";      // what applying the picked one put in the editor; the picked one

    private EditSession(Kind mode, NewContext? c, RenameContext? r) { Mode = mode; _ctx = c; _rc = r; if (c != null) _all = c.Choices; }

    public static EditSession NewItem(NewContext c)
    {
        var s = new EditSession(Kind.NewItem, c, null);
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

    // F2 on one item: its name, the part before the extension selected.
    public static EditSession RenameOneItem(RenameContext c)
    {
        var e = c.Items[0];
        var s = new EditSession(Kind.RenameOne, null, c) { _text = e.Name, _selLen = e.IsDir ? e.Name.Length : e.Stem.Length };
        s._rpats = s.RnPatterns(); s.Recompute();
        return s;
    }

    // The title over an edited text (TextTitle): a name without its ending. It only offers, previews and forgets; the panel renames.
    public static EditSession TitleItem(RenameContext c, string title)
    {
        var s = new EditSession(Kind.Title, null, c) { _text = title, _selLen = title.Length };
        s._rpats = s.RnPatterns().Select(p => p with { Show = NamePatterns.Strip(p.Show) }).Where(p => p.Show.Length > 0).DistinctBy(p => p.Show, StringComparer.OrdinalIgnoreCase).ToList();
        s.Recompute();
        return s;
    }

    // the remembered name that was picked ("" = none)
    public string PickedPattern => _patPick;

    // F2 with several marked items: one mask for all.
    public static EditSession RenameManyItems(RenameContext c)
    {
        var s = new EditSession(Kind.RenameMany, null, c) { _text = "[Name].[E]" };
        s._selLen = s._text.Length; s._rpats = s.RnPatterns(); s.Recompute();
        return s;
    }

    // The address of an archive, all of it selected.
    public static EditSession AddressItem(AddressContext c)
    {
        var s = new EditSession(Kind.Address, null, null) { _text = c.Path, _addr = c };
        s._selLen = s._text.Length;
        return s;
    }

    public string Text => _text;

    public Display View
    {
        get
        {
            if (Mode == Kind.Address) return new(_text, _selStart, _selLen, Array.Empty<NewChoice>(), -1, _sugg, -1, "", false, null, Array.Empty<string>(), -1, Array.Empty<Preview>(), 0, "");
            if (Mode == Kind.NewItem) return new(_text, _selStart, _selLen, _shown, _cur == null ? -1 : _shown.IndexOf(_cur), _sugg, _sugSel, Note(out var bad), bad, _shape, Array.Empty<string>(), -1, Array.Empty<Preview>(), 0, "");
            var prev = RenamePreview(out int more, out string hint);
            bool pats = _sugg.Count == 0;
            return new(_text, _selStart, _selLen, Array.Empty<NewChoice>(), -1, _sugg, _sugSel, "", false, null,
                pats ? _rpats.Select(p => p.Show).ToList() : new(), pats ? _patSel : -1, prev, more, hint);
        }
    }

    // the remembered names the user forgot since the last call
    public List<(string Pattern, bool Folder)> TakeForgotten() { var l = _forgotten.ToList(); _forgotten.Clear(); return l; }

    // ---- what the user does ----

    // The text changed by typing (or pasting, or deleting).
    public void Typed(string text, int selStart, int selLen)
    {
        _text = text; _selStart = selStart; _selLen = selLen;
        if (Mode == Kind.NewItem) Retype();
        Recompute();
    }

    // The caret or the selection moved (the variables offered depend on where the caret is).
    public void Moved(string text, int selStart, int selLen) { _text = text; _selStart = selStart; _selLen = selLen; Recompute(); }

    // Up / Down walk the variables of an open "[", else the rows or the remembered names; Enter takes the highlighted variable; Tab the highlighted or the first;
    // Forget drops the remembered name that is picked. true = the key was used.
    public bool Key(EditKey key)
    {
        if (key == EditKey.Tab) { if (_sugg.Count == 0) return false; ApplySugg(_sugSel >= 0 ? _sugSel : 0); return true; }
        if (Mode != Kind.NewItem && _sugg.Count == 0 && _rpats.Count > 0)      // the remembered names are shown
        {
            int n = _rpats.Count;
            if (key is EditKey.Up or EditKey.Down) { ApplyPat(NamePatterns.Cycle(_patSel, n, key == EditKey.Down)); return true; }
            if (key == EditKey.Forget && _patSel >= 0) { ForgetPat(_patSel); return true; }
        }
        if (_sugg.Count > 0 && key is EditKey.Up or EditKey.Down)
        {
            int n = _sugg.Count;
            _sugSel = NamePatterns.Cycle(_sugSel, n, key == EditKey.Down);
            return true;
        }
        if (_sugg.Count > 0 && key == EditKey.Enter && _sugSel >= 0) { ApplySugg(_sugSel); return true; }
        if (Mode != Kind.NewItem) return false;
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

    // A click on a row (a type or remembered name of a new item, a remembered name when renaming).
    public void PickRow(int i)
    {
        if (Mode != Kind.NewItem) { ApplyPat(i); return; }
        if (i < 0 || i >= _shown.Count) return;
        Pick(_shown[i]); Recompute();
    }

    // A click on a variable.
    public void PickVar(int i) { ApplySugg(i); }

    // The × of a row, or Shift+Del on it: a remembered name goes from the list; what is typed stays.
    public void Forget(int i)
    {
        if (Mode != Kind.NewItem) { ForgetPat(i); return; }
        if (i < 0 || i >= _shown.Count || _shown[i] is not { Pattern: { } text } row) return;
        _pats.Remove(row); _shown.Remove(row);
        if (_cur == row) _cur = ResolveNew(_text).Choice;
        _forgotten.Enqueue((text, row.IsFolder));
        Recompute();
    }

    // Enter.
    public Outcome Commit() => Mode switch { Kind.NewItem => CommitNew(), Kind.RenameOne => CommitOne(), Kind.Address => CommitAddress(), _ => CommitMany() };

    // ---- a new item ----

    private DateTime Clock => (_ctx?.Now ?? _rc?.Now ?? (() => DateTime.Now))();

    private Outcome CommitNew()
    {
        string raw = _text.Trim();
        var (nc, name) = ResolveNew(raw, true);
        string? pattern = raw != _auto && NamePatterns.Of(_text, _pat) is { } typed && !NamePatterns.IsName(typed) ? typed : null;      // as typed, spaces too
        if (pattern != null && !nc.IsFolder) pattern = NamePatterns.ForFile(pattern, nc, _all);
        if (raw.Length == 0) return new Nothing();
        if (NewName.Problem(raw, name) is { } problem) return new Refused(problem);
        return new MakeItem(name, nc) { Remember = pattern == null ? null : (pattern, nc.IsFolder) };
    }

    private bool NewVars(string text) => text.Trim() != _auto && RenameMask.HasVars(text);

    // What Enter would make of the typed name, with the variables filled in (`commit`: also names taken on disk count).
    private (NewChoice Choice, string Name) ResolveNew(string text, bool commit = false)
    {
        if (!NewVars(text)) return NewName.Decide(text, _picked!, _all);
        var names = _ctx!.Listed();
        return NewName.Resolve(text, _picked!, _all, SuggestedStem(_picked!), _ctx.Folder, n => names.Contains(n) || commit && _ctx.OnDisk(n), Clock);
    }

    private static string SuggestedStem(NewChoice c) => c.IsFolder ? "New folder" : c.DefaultStem ?? "New " + c.Label;

    private string UniqueName(string name)
    {
        string stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name);
        string n = name;
        var listed = _ctx!.Online ? _ctx.Listed() : null;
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

    // The line under the list: a hint, or the name the variables give.
    private string Note(out bool bad)
    {
        string note = NewHint; bad = false;
        if (NewVars(_text)) { var n = ResolveNew(_text).Name; bad = NewName.Problem(_text, n) != null; note = "\u2192  " + (n.Length == 0 ? "(empty)" : n); }
        if (_sugg.Count > 0 && note == NewHint) note = "";
        return note;
    }

    // ---- renaming ----

    private IReadOnlyList<Entry> Items => _rc!.Items;
    private static bool Bad(string name) => name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0;

    // The remembered names as they read for renaming: the item keeps its extension ("[Name] [D].[E]"); the same one for folders and files is one row.
    private List<NamePatterns.Row> RnPatterns() => NamePatterns.Rows(_rc!.FolderPatterns, _rc.FilePatterns, true);

    // Up / Down walk the remembered names (when no "[" list is open); the name is put in the editor with its [Name] selected.
    private void ApplyPat(int i)
    {
        if (i < 0 || i >= _rpats.Count) return;
        var row = _rpats[i]; _patSel = i; _patPick = _patText = row.Show;
        _text = row.Show;
        (_selStart, _selLen) = NamePatterns.Selection(row.Show, Mode == Kind.Title);      // (a title has no ending)
        Recompute();
    }

    private void ForgetPat(int i)
    {
        if (i < 0 || i >= _rpats.Count) return;
        var row = _rpats[i]; _rpats.RemoveAt(i); _patSel = -1;
        foreach (var f in row.From) _forgotten.Enqueue(f);
        Recompute();
    }

    private List<string> Names(string mask)
    {
        var now = Clock; var l = new List<string>(Items.Count);
        for (int i = 0; i < Items.Count; i++) l.Add(RenameMask.Expand(mask, Items[i], _rc!.FolderOf(Items[i]), i, now).Trim());
        return l;
    }

    // What was typed for renaming, as a pattern to remember (null = nothing); without the extension, which is the item's own.
    private (string Pattern, bool Folder)? Remembered(string typed, bool folder) =>
        NamePatterns.Worth(typed, _patPick.Length > 0 ? _patPick : null) is { } s ? (s, folder) : null;

    private Outcome CommitOne()
    {
        var cur = Items[0]; string text = _text.Trim();
        if (text == cur.Name) return new Nothing();      // before the variables: a name may contain "[D]"
        if (RenameMask.HasVars(text)) text = RenameMask.Expand(text, cur, _rc!.FolderOf(cur), 0, Clock).Trim();
        if (text.Length == 0 || text == cur.Name) return new Nothing();
        if (text.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return new Refused("Invalid characters in name");
        return new RenameOne(cur, text) { Remember = Remembered(_text, cur.IsDir) };
    }

    // All of them or, when one is in use, none: the plan is checked as a whole.
    private Outcome CommitMany()
    {
        var names = Names(_text);
        var plan = Items.Select((e, i) => new Renaming.Item(_rc!.PathOf(e), e.IsDir, names[i])).ToList();
        var taken = _rc!.TakenPaths();
        if (Renaming.Problem(plan, taken == null ? null : p => taken.Contains(p)) is { } problem) return new Refused(problem) { KeepOpen = true };
        return new RenameMany(Items, names, plan) { Remember = Remembered(_text, Items.All(t => t.IsDir)) };
    }

    // What the new names will be: all of them for several items (the first few shown), the one name for one, or a hint.
    private List<Preview> RenamePreview(out int more, out string hint)
    {
        var prev = new List<Preview>(); more = 0; hint = "";
        if (Mode == Kind.RenameMany)
        {
            var names = Names(_text);
            string Full(int i) => _rc!.FolderOf(Items[i]) + "\\" + names[i];
            var dup = names.Select((_, i) => Full(i)).GroupBy(x => x, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            int shown = Math.Min(PreviewRows, names.Count);
            for (int i = 0; i < shown; i++) prev.Add(new(Items[i].Name, names[i], Bad(names[i]) || dup.Contains(Full(i))));
            more = names.Count - shown;
        }
        else if (Mode == Kind.Title)
        {
            var name = Items[0].Name;
            if (RenameMask.HasVars(_text) && _text != TextTitle.Of(name))
            {
                var n = TextTitle.Name(TextTitle.Expand(_text, name, _rc!.FolderOf(Items[0]), Clock), name) ?? name;
                // as the title will read; an ending that changes is shown with both
                bool same = Path.GetExtension(n).Equals(Path.GetExtension(name), StringComparison.OrdinalIgnoreCase);
                prev.Add(new(same ? TextTitle.Of(name) : name, same ? TextTitle.Of(n) : n, Bad(n)));
            }
            else hint = RenameHint;
        }
        else if (Items[0] is var cur && _text.Trim() != cur.Name && RenameMask.HasVars(_text))
        {
            var n = RenameMask.Expand(_text, cur, _rc!.FolderOf(cur), 0, Clock).Trim();
            prev.Add(new(cur.Name, n, Bad(n)));
        }
        else hint = RenameHint;
        return prev;
    }

    // ---- an address ----

    // like a browser's address bar: a path goes there, anything else is a search in the folder that was shown
    private Outcome CommitAddress()
    {
        var text = _text.Trim();
        if (OnlinePath.IsLink(text)) return new OpenLink(text.Trim('"'));
        if (_addr!.Resolve(text) is { } r) return new GoTo(r.Dir, r.Focus);
        if (AddressText.IsPath(text) || !_addr.CanSearch) return new Refused("Path not found: " + text);
        return new Search(text);
    }

    // ---- both ----

    private void ApplySugg(int i)
    {
        if (i < 0 || i >= _sugg.Count || _sugTok < 0) return;
        (_text, _selStart) = NamePatterns.InsertVar(_text, _selStart, _sugTok, _sugg[i].Token);
        _selLen = 0;
        if (Mode == Kind.NewItem) Retype();
        _sugSel = -1;
        Recompute();
    }

    // The variables offered: the caret sits in an open "[..."
    private void Recompute()
    {
        if (Mode == Kind.Address) return;      // no variables in an address
        if (_patSel >= 0 && _text != _patText) _patSel = -1;      // typed over
        var (tok, sugg) = NamePatterns.OpenVars(_text, _selStart, Mode == Kind.NewItem ? RenameMask.NewVars : RenameMask.Vars);
        _sugTok = tok;
        if (!sugg.SequenceEqual(_sugg)) _sugSel = -1;
        _sugg = sugg;
        if (_sugSel >= sugg.Count) _sugSel = -1;
    }
}
