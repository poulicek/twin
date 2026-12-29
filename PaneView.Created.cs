namespace Twin;

// PaneView: the day the shown text was made, in the header of the view left of its buttons; while the text is edited a click changes it by the calendar (rules: CreatedDate). Of a new text without a file it is the day the file will get (TextDraft.Day). Tests: tests/ViewFocusTests.cs.
internal sealed partial class PaneView
{
    private string _createdText = "";
    private const TextFormatFlags CreatedFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;

    // In the viewer: the file whose date the header says; null = none (a new text, a date nobody knows).
    private Entry? Dated => _of is { } src && !Drafting && src.Current is { IsNew: false } it && it.Created != default && src.KindOf(it) == FullKind.Text ? it : null;
    private bool CreatedCan(Entry it) => _editor?.CanEdit == true && !_of!.InZip && CreatedDate.CanSet(_of.PathOf(it));
    private bool CreatedSets(Entry it) => _editor?.Edits == true && CreatedCan(it);

    // The day shown: that of the file, or the one a new text will get (today until another is picked).
    private DateTime? DayShown => Drafting ? CreatedDate.CanSet(_text.Draft!.Key) ? _text.Draft.Day ?? DateTime.Now : null : Dated?.Created;
    private bool DaySets => Drafting ? _editor?.Edits == true : Dated is { } it && CreatedSets(it);

    private string CreatedTip => Drafting ? DayShown is { } day ? $"The file will be created with the date {CreatedDate.Day(day)}" + (DaySets ? " (click to change the day)" : "") : "" : Dated is { } it ? $"Created {it.Created:d MMM yyyy, HH:mm}" + (CreatedSets(it) ? " (click to change the day)" : CreatedCan(it) ? " (can be changed while editing)" : "") : "";

    // Right of it the buttons begin at `x`. The title keeps the room of some words; the find bar takes all there is.
    private void PlaceCreated(bool text, int x, int top)
    {
        _rCreated = Rectangle.Empty;
        if (!text || _editor?.Finds == true || DayShown is not { } made) return;
        foreach (var s in new[] { CreatedDate.Long(made), CreatedDate.Day(made) })
        {
            int w = TextRenderer.MeasureText(s, _small, Size.Empty, CreatedFlags).Width + Px(16);
            if (x - w - Px(4) < Px(16) + Px(140)) continue;
            (_createdText, _rCreated) = (s, new(x - w - Px(4), top, w, _btn));
            return;
        }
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
        Control keys = TitleFocused ? _title!.Input : _editor!;      // (a new text: its title is often still being typed)
        HoldLit(ViewButton.Created, true);
        TextEditor.ShowCalendar(keys, PointToScreen(new Point(_rCreated.Left, _rCreated.Bottom + Px(2))), was, day =>
        {
            keys.Focus();
            if (draft != null) { draft.Day = CreatedDate.On(day, was); SetDraftDay(src, draft); Invalidate(); }
            else if (Dated is { } now && now.Created == was && CreatedDate.On(day, was) is var made && made != was) _ = SetCreated(_of!, _of!.PathOf(now), made);      // (the same text; its title may have renamed it meanwhile)
        }, () => HoldLit(ViewButton.Created, false));
    }

    // The file of a new text is there already and has another date than the one picked.
    private void SetDraftDay(PaneView src, TextDraft draft) { if (draft.DayLeft() is { } day) _ = SetCreated(src, draft.Path!, day); }

    private async Task SetCreated(PaneView src, string path, DateTime made)
    {
        var now = DateTime.Now;
        try
        {
            using var busy = OnlinePath.Is(path) ? src.Busy("Changing the date…") : null;
            await TextSaves.Shared.After(path);
            await Task.Run(() => CreatedDate.Set(path, made, now));
        }
        catch (Exception ex) { if (!src.IsDisposed) src.ShowMessage("Date not changed: " + ex.Message); return; }
        if (IsDisposed || src.IsDisposed) return;
        foreach (var e in src._items.Where(e => !e.IsUp && src.PathOf(e) == path)) (e.Created, e.Time) = (made, now);      // (the list may have been read again)
        if (src._list.NotesList) src._list.Sort();
        src.Invalidate(); Invalidate();
    }
}
