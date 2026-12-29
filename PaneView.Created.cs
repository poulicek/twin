namespace Twin;

// PaneView: the day the shown text was made, in the header of the view left of its buttons; while the text is edited a click changes it by the calendar (rules: CreatedDate). Tests: tests/ViewFocusTests.cs.
internal sealed partial class PaneView
{
    private string _createdText = "";
    private bool _createdOpen;      // its calendar is open
    private const TextFormatFlags CreatedFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;

    // In the viewer: the file whose date the header says; null = none (nothing made yet, a date nobody knows).
    private Entry? Dated => _of is { } src && !Drafting && src.Current is { IsNew: false } it && it.Created != default && src.KindOf(it) == FullKind.Text ? it : null;
    private bool CreatedCan(Entry it) => _editor?.CanEdit == true && !_of!.InZip && CreatedDate.CanSet(_of.PathOf(it));
    private bool CreatedSets(Entry it) => _editor?.Edits == true && CreatedCan(it);

    private string CreatedTip => Dated is { } it ? $"Created {it.Created:d MMM yyyy, HH:mm}" + (CreatedSets(it) ? " (click to change the day)" : CreatedCan(it) ? " (can be changed while editing)" : "") : "";

    // Right of it the buttons begin at `x`. The title keeps the room of some words; the find bar takes all there is.
    private void PlaceCreated(bool text, int x, int top)
    {
        _rCreated = Rectangle.Empty;
        if (!text || _editor?.Finds == true || Dated is not { } it) return;
        foreach (var s in new[] { CreatedDate.Long(it.Created), CreatedDate.Day(it.Created) })
        {
            int w = TextRenderer.MeasureText(s, _small, Size.Empty, CreatedFlags).Width + Px(16);
            if (x - w - Px(4) < Px(16) + Px(140)) continue;
            (_createdText, _rCreated) = (s, new(x - w - Px(4), top, w, _btn));
            return;
        }
    }

    // Drawn as active: under the mouse, and as long as its calendar is open, wherever the mouse is.
    internal bool CreatedLit => (_createdOpen || _hoverView == ViewButton.Created) && Dated is { } it && CreatedSets(it);

    private void DrawCreated(Graphics g, Palette p)
    {
        if (_rCreated.IsEmpty || Dated is null) return;
        bool hot = CreatedLit;
        if (hot) Gfx.FillRound(g, p.Hover, _rCreated, Px(5));
        TextRenderer.DrawText(g, _createdText, _small, _rCreated, hot ? p.Text : p.Dim, CreatedFlags);
    }

    private void PickCreated()
    {
        if (Dated is not { } it || !CreatedSets(it)) return;
        var was = it.Created;
        _createdOpen = true; Invalidate();
        TextEditor.ShowCalendar(_editor!, PointToScreen(new Point(_rCreated.Left, _rCreated.Bottom + Px(2))), was, day =>
        {
            _editor!.Focus();
            if (Dated is { } now && now.Created == was) _ = SetCreated(_of!, now, CreatedDate.On(day, was));      // (the same text; its title may have renamed it meanwhile)
        }, () => { _createdOpen = false; Invalidate(); });
    }

    private async Task SetCreated(PaneView src, Entry it, DateTime made)
    {
        if (made == it.Created) return;
        var path = src.PathOf(it); var now = DateTime.Now;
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
