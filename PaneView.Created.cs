namespace Twin;

// PaneView: the day the shown file was made, in the header of the view left of its buttons; a click changes it by the calendar, of a text while it is edited, of a picture or anything else shown after a question (rules: CreatedDate). Of a new text without a file it is the day the file will get (TextDraft.Day). Tests: tests/ViewFocusTests.cs.
internal sealed partial class PaneView
{
    private string _createdText = "";
    private const TextFormatFlags CreatedFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;

    // In the viewer: the file whose date the header says; null = none (a new text, a date nobody knows).
    private Entry? Dated => _of is { } src && !Drafting && src.Current is { IsNew: false } it && (it.Created != default || it.Taken != default) && TakenDate.Settled(it) && src.KindOf(it) is FullKind.Text or FullKind.Picture ? it : null;
    private bool IsText(Entry it) => _of!.KindOf(it) == FullKind.Text;
    private bool CreatedCan(Entry it) => (!IsText(it) || _editor?.CanEdit == true) && !_of!.InZip && !(it.Taken != default && OnlinePath.Is(_of.PathOf(it))) && CreatedDate.CanSet(_of.PathOf(it));
    private bool CreatedSets(Entry it) => (!IsText(it) || _editor?.Edits == true) && CreatedCan(it);

    // The day shown: that of the file, or the one a new text will get (today until another is picked).
    private DateTime? DayShown => Drafting ? CreatedDate.CanSet(_text.Draft!.Key) ? _text.Draft.Day ?? DateTime.Now : null : Dated is { } it ? TakenDate.Made(it) : null;
    private bool DayIsTaken => !Drafting && Dated?.Taken is { } t && t != default;
    private bool DaySets => Drafting ? _editor?.Edits == true : Dated is { } it && CreatedSets(it);

    private string CreatedTip => DayShown is { } day ? CreatedDate.Tip(day, Drafting, DaySets ? CreatedDate.Click : Dated is { } it && CreatedCan(it) ? "can be changed while editing" : "", DayIsTaken) : "";

    // Right of it the buttons begin at `x`. The title keeps the room of some words; the find bar takes all there is.
    private void PlaceCreated(bool text, int x, int top)
    {
        _rCreated = Rectangle.Empty;
        if (_of is { Current: { IsNew: false } it } && !Drafting) _of.NeedTaken([it]);      // (said a moment later)
        if (text && _editor?.Finds == true || DayShown is not { } made) return;
        if (CreatedDate.Fit(made, x - Px(4) - Px(16) - Px(140), s => TextRenderer.MeasureText(s, _small, Size.Empty, CreatedFlags).Width + Px(16), DayIsTaken) is var (said, w))
            (_createdText, _rCreated) = (said, new(x - w - Px(4), top, w, _btn));
    }

    private void DrawCreated(Graphics g, Palette p)
    {
        if (_rCreated.IsEmpty || DayShown == null) return;
        bool hot = Lit(ViewButton.Created) && DaySets;
        if (hot) Gfx.FillRound(g, p.Hover, _rCreated, Px(5));
        TextRenderer.DrawText(g, _createdText, _small, _rCreated, hot ? p.Text : p.Dim, CreatedFlags);
    }

    private void PickCreated()
    {
        if (!DaySets || DayShown is not { } was) return;
        var (src, draft) = (_of!, Drafting ? _text.Draft : null);
        bool asks = Dated is { } it && !IsText(it);      // (there is no editing that says the file is to be changed)
        string path = Dated is { } shown ? src.PathOf(shown) : "";
        Control keys = asks ? src : TitleFocused ? _title!.Input : _editor!;      // (a new text: its title is often still being typed)
        HoldLit(ViewButton.Created, true);
        TextEditor.ShowCalendar(keys, PointToScreen(new Point(_rCreated.Left, _rCreated.Bottom + Px(2))), was, day =>
        {
            keys.Focus();
            if (draft != null) { draft.Day = CreatedDate.On(day, was); SetDraftDay(src, draft); if (_text.Draft == draft) _ = _editor!.MakeFile(); Invalidate(); }
            else if (asks) BeginInvoke(() => AskCreated(src, path, was, CreatedDate.On(day, was)));      // (the calendar closes first)
            else if (Dated is { } now && TakenDate.Made(now) == was && CreatedDate.On(day, was) is var made && made != was) _ = SetCreated(_of!, _of!.PathOf(now), made, DateTime.Now);      // (the same text; its title may have renamed it meanwhile)
        }, () => HoldLit(ViewButton.Created, false));
    }

    // The file of a new text is there already and has another date than the one picked.
    private void SetDraftDay(PaneView src, TextDraft draft) { if (draft.DayLeft() is { } day) _ = SetCreated(src, draft.Path!, day, DateTime.Now); }

    internal static Func<IWin32Window?, string, DateTime, DateTime, bool, bool> AskDay = (owner, name, was, made, taken) =>
        DarkDialog.Confirm(owner!, taken ? "Date taken" : "Date created", $"Change the date {(taken ? "taken and the date of creation" : "of creation")} of \u201C{name}\u201D from {CreatedDate.Day(was)} to {CreatedDate.Day(made)}?", "Change");

    // The day a picture was taken and its date of creation are changed (the latter alone where the file says no other): that of its last change says something about it, too.
    private void AskCreated(PaneView src, string path, DateTime was, DateTime made)
    {
        if (made == was || IsDisposed || Dated is not { } it || src.PathOf(it) != path || TakenDate.Made(it) != was) return;
        if (AskDay(FindForm(), it.Name, was, made, it.Taken != default)) _ = SetCreated(src, path, made, it.Time, it.Taken != default);
    }

    // changed: the date of its last change from here on.
    private async Task SetCreated(PaneView src, string path, DateTime made, DateTime changed, bool taken = false)
    {
        try
        {
            using var busy = OnlinePath.Is(path) ? src.Busy("Changing the date…") : null;
            await CreatedDate.Change(path, made, changed, taken);
        }
        catch (Exception ex) { if (!src.IsDisposed) src.ShowMessage("Date not changed: " + ex.Message); return; }
        if (IsDisposed || src.IsDisposed) return;
        foreach (var pane in new[] { src, this }.Distinct())      // (the other panel may list the same folder)
        {
            foreach (var e in pane._items.Where(e => e.IsItem && pane.PathOf(e) == path)) { (e.Created, e.Time) = (made, changed); if (taken) (e.Taken, e.TakenKnown) = (made, true); }      // (the list may have been read again)
            pane.Resort(); pane.Invalidate();
        }
    }
}
