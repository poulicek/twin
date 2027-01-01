using System.Drawing.Drawing2D;

namespace Twin;

// PaneView: F3 over a file with a thumbnail, or a text or Markdown file: it, large, over the other panel, so the list with the cursor stays in sight; with one panel over this one
// (rules: FullView, the pictures: Thumbnails.Full, the text: PaneView.TextEdit). F3 also makes the view the active panel (PaneView.TextEdit). The cursor is the picture shown; Esc, F3 or the × goes back, the arrows and the other keys of the list go
// from item to item as usual (its zoom: PaneView.Zoom); a folder or a file with nothing to show leaves the view empty. For a thumbnail the file is never opened or downloaded; a text is read, and can be edited (PaneView.TextEdit).
internal sealed partial class PaneView
{
    public Func<PaneView?>? Across;      // the other panel when both are shown (set by the window)
    private PaneView? _viewer;           // the panel that shows the picture under this panel's cursor (the other one, or this one); null = closed
    private PaneView? _of;               // the panel whose picture this one shows; null = none
    private string _viewed = "";         // what the viewer was last asked to draw
    private readonly ViewSession _f3 = new();        // the view of this panel's item (Active), and the enlarging for an edit in the view shown here
    private enum ViewButton { None, Close, Enlarge, More, Created, Edit, Tags, Discard, New, Open, Zoom, Level }
    private Rectangle _rClose, _rEnlarge, _rMore, _rEdit, _rTags, _rCreated;   // the buttons of the view's header (empty = not there)
    public bool ShowsOther => _of != null && _of != this;   // the view of the other panel's item is over this one
    public Func<PaneView, bool>? IsEnlarged;                // this panel is as wide as it can be (set by the window)
    public event Action<PaneView>? EnlargeToggled;
    public event Action? ViewClosed;
    private ViewButton _hoverView;
    private readonly object _fullOwner = new();      // what this view asks Thumbnails for (dropped when it has moved on)

    private FullKind KindOf(Entry? e) => e == null ? FullKind.Empty : FullView.KindOf(e, _loc);
    // F3: opens on every item (one with nothing to show gets the button that opens it), again goes a step back (StepBack). False = the list is empty.
    public bool ToggleFull()
    {
        if (_viewer != null) { StepBack(); return true; }
        if (_gallery is { } tiles) { if (_own == null) EndPair(); else tiles.ViewTile(); return true; }
        if (Current == null) return false;
        if (_lister != null) { ViewTile(); return true; }
        OpenView();
        Selected();
        return true;
    }

    // The user has put the cursor somewhere. The row that offers a new text is edited at once when clicked.
    private void Selected(bool clicked = false)
    {
        if (_viewer is { } v && v != this && !InPair) SetPlain(ViewSession.PlainAfter(WidthCause.Selected, _plain, OneColumn));
        if (_viewer != null && ViewSession.EditsNewAtOnce(Current is { IsAdd: true }, clicked)) NewText();
    }

    private void OpenView()
    {
        var v = Across?.Invoke() ?? this;
        v.CloseFull(); v._of?.CloseFull(); v.CancelEdit(false);
        _viewer = v; v._of = this; _f3.Opened(); _qs = ""; _viewed = "";
        ForgetHover(); v.ForgetHover(); v.PlaceSearchBox(); SyncFwd(); Invalidate(); v.Invalidate();
    }

    // In the panel with the view: the window has shared the width anew by a command, or the panels have their new widths.
    public void Reshared(bool byCommand) => WidthBy(byCommand ? WidthCause.Commanded : WidthCause.Unenlarged);
    public void Resized(bool byCommand) => WidthBy(byCommand ? WidthCause.Commanded : WidthCause.Resized);
    private void WidthBy(WidthCause cause)
    {
        if ((_of ?? _lister) is { _own: null } list) { if (list != this) list.SetPlain(ViewSession.PlainAfter(cause, list._plain, list.OneColumn)); }
        else PairBy(cause);
    }

    // The double click on the divider (the window enlarges): the preview of whatever the cursor is on, or the tiles with the list beside them.
    public void OpenByDivider()
    {
        if (_viewer != null || InPair) return;
        if (CanPair) BeginPair(); else OpenView();
    }

    // Ctrl+F3: the double click on the divider and enlarged, in one; with the view open already it is enlarged, else a step back (StepBack).
    public void ToggleLarge()
    {
        if (PairTiles is { } t)
        {
            if (t._own != null && t.IsEnlarged?.Invoke(t) == false) t.EnlargeToggled?.Invoke(t); else EndPair();
            return;
        }
        if (CanPair) { PressEnlarge(); return; }
        switch (ViewSession.Large(_viewer != null, _viewer is { ShowsOther: true }, _viewer is { } open && open.IsEnlarged?.Invoke(open) != false))
        {
            case LargeStep.Close: StepBack(); return;
            case LargeStep.Open: OpenByDivider(); break;
        }
        Enlarge();
    }

    // The enlarge button, in the panel with the view or the tiles: as wide as it can be, and back. Tiles that lead have the list beside them only while they are enlarged.
    private void PressEnlarge()
    {
        if (_lister is { _own: not null }) { EndPair(); return; }
        if (CanPair) { BeginPair(); if (IsEnlarged?.Invoke(this) != false) return; }
        EnlargeToggled?.Invoke(this);
    }

    private void Enlarge() { if (_viewer is { ShowsOther: true } v && v.IsEnlarged?.Invoke(v) == false) v.EnlargeToggled?.Invoke(v); }

    // Every way of closing (Esc, F3, Ctrl+F3), asked in the list or in the tiles beside it: a view that is enlarged goes back to the size before, else it closes. It has no × meanwhile.
    private PaneView? Shrinks => (PairTiles ?? _viewer) is { } v && ViewSession.EscShrinks(v.Wide, v.IsEnlarged?.Invoke(v) == true, ToTiles) ? v : null;
    private bool ToTiles => _viewer != null && _gallery != null && (_own != null || _fromTile);      // closing the preview leads back to the tiles
    private void StepBack() { if (Shrinks is { } v) v.PressEnlarge(); else if (_viewer != null) CloseFull(); else EndPair(); }

    // Closes the preview of this panel, whatever the other one shows of it: what was opened on a tile leads back to the tiles.
    public void CloseFull()
    {
        if (_viewer == null && (_gallery == null || _own != null)) return;
        if (ToTiles)
        {
            var seen = Current;
            HideView(); BackToTiles(seen);
            return;
        }
        if (_gallery != null) { EndPair(); return; }
        HideView(); SetPlain(false);
        ViewClosed?.Invoke();
    }

    // The view goes, wherever it is shown; what lay under it is seen again.
    private void HideView()
    {
        _fromTile = false;
        if (_viewer is not { } v) return;
        _ = v.RenameByTitle();
        if (v.EditorFocused) Focus();      // (first: the list gets the keys, not the panel that was covered)
        _viewer = null; v._of = null; _f3.Closed();
        v.ResetPicture();
        Thumbnails.Shared.OnScreen(v._fullOwner, []);
        _ = v.EndEdit();
        v.ForgetHover();
        v.PlaceSearchBox(); v.Invalidate(); SyncFwd(); Invalidate();
    }

    // Over its own panel the view makes way when there is nothing to show or the inline editor wants the place; over the other one it stays until it is closed.
    private bool ViewOver => _viewer == this && (Current == null || _edit.Visible || InBox);

    // Whenever this panel is drawn: the view in the other one follows the cursor, and closes when there is no item under it.
    private void SyncFull()
    {
        if (PreviewStale && IsHandleCreated) BeginInvoke(SyncPreview);      // (after the paint)
        if (_viewer is not { } v) return;
        if (ViewOver) { BeginInvoke(() => { if (ViewOver) CloseFull(); }); return; }      // (closing saves and moves the keys: after the paint)
        string now = Current is { } it ? PathOf(it) + "|" + it.Time.Ticks + "|" + it.Size + "|" + Sought : "-";      // ("-": an empty list)
        if (now == _viewed) { if (v.TextShown) v._editor!.LookAgain(); return; }      // (the listing may have changed: files the text links to)
        _viewed = now;
        v.ResetPicture();
        BeginInvoke(v.Follow);      // (files are opened and saved after the paint, not inside it)
        if (v != this) v.Invalidate();
    }

    // The viewer takes on the item under the cursor of the panel it shows: a text goes into the editor, anything else ends the one there.
    private void Follow()
    {
        if (_of is not { } src) return;
        if (Drafting) { Invalidate(); return; }
        if (src.Current is not { } it || src.KindOf(it) != FullKind.Text) _ = EndEdit();
        else
        {
            ShowText(src.PathOf(it), StampOf(it));
            _editor!.Seek(src.Sought);
            if (src._f3.Active && src.Focused) _editor!.Activate(toEnd: false);      // (the view is the active one: a text takes the keys itself)
        }
        Invalidate();
    }

    // The covered panel does not take the keys (a menu of it was open): they go back to the list whose item is shown.
    private bool HandBack()
    {
        if (_of is not { } src || src == this) return false;
        BeginInvoke(() => { if (_of == src && Focused) src.Focus(); });
        return true;
    }

    // Hiding a panel ends the view shown on it and its own.
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (!Visible) { EndPair(); _of?.CloseFull(); CloseFull(); } }

    private void StepFull(int by)
    {
        int was = _cursor;
        MoveTo(_cursor + by);
        if (_cursor != was && _viewer != this) LeaveView();      // (the list is in sight: it is browsed from here on)
        if (KindOf(Current) == FullKind.Picture) Thumbnails.Shared.Urgent(Current!, PathOf(Current!));
    }

    // What a key is to the open view is ViewSession.Key's rule; here it is done.
    private bool FullKey(Keys keyData)
    {
        var v = _viewer!;
        switch (_f3.Key(keyData, ViewedKind, v == this, v.TextShown))
        {
            case ViewKey.NewText: return NewText();
            case ViewKey.EditLarge: return EditLarge();
            case ViewKey.Close: if (!(v.TextShown && v._editor!.ClearFilter())) StepBack(); return true;
            case ViewKey.Previous: StepFull(-1); return true;
            case ViewKey.Next: StepFull(1); return true;
            case ViewKey.PageUp: v._editor!.Page(-1); return true;
            case ViewKey.PageDown: v._editor!.Page(1); return true;
            case ViewKey.Top: _editor!.ScrollToEnd(false); return true;
            case ViewKey.Bottom: _editor!.ScrollToEnd(true); return true;
            case ViewKey.Swallow: return true;
            default: return false;
        }
    }

    // Draws the picture of the panel `_of` instead of this panel; false = there is none to draw.
    private bool DrawFull(Graphics g, Palette p)
    {
        if (_of is not { } src) return false;
        var it = src.Current;      // (null: an empty list, the view is empty too)
        string path = it == null ? "" : src.PathOf(it);
        var area = new Rectangle(Px(8), _barH + Px(8), Width - Px(16), Height - _barH - _statH - Px(16));
        var room = new Rectangle(0, Height - _statH, Width, _statH);
        Gfx.Line(g, p.Stroke, Px(8), room.Y, Width - Px(8), room.Y);
        var kind = src.ViewedKind;
        _rNew = _rOpen = Rectangle.Empty;
        DrawViewHead(g, p, Drafting ? _text.Draft!.Name : it == null ? "" : it.IsAdd ? it.Stem : it.IsUp ? PaneLocation.TitleOf(src._path) : it.Name, kind == FullKind.Text);
        if (kind == FullKind.Text)
        {
            Thumbnails.Shared.OnScreen(_fullOwner, []);
            if (_editor != null) PlaceText();
            DrawState(g, p, DrawLevels(g, p, DrawZoom(g, p, room)));
            return true;
        }
        State.Clear(); ZoomButtons.Clear(); Levels.Clear();
        bool local = !OnlinePath.Is(path), media = it != null && Media.Is(it), sized = local && media && it!.Width > 0;      // (a document has no size in pixels)
        if (sized) TextRenderer.DrawText(g, $"{it!.Width} × {it.Height}", _small, Rectangle.FromLTRB(Px(16), room.Y, Width - Px(12), room.Bottom), p.Dim, Gfx.Cell);
        _picFit = Size.Empty;
        if (area.Width <= 0 || area.Height <= 0) return true;
        if (kind == FullKind.New)
        {
            Thumbnails.Shared.OnScreen(_fullOwner, []);
            DrawNew(g, p, area);
            return true;
        }
        if (kind == FullKind.Empty)      // (nothing is asked for: the file may be one that reading would fetch)
        {
            Thumbnails.Shared.OnScreen(_fullOwner, []);
            if (!src.TilesWanted || src == this) DrawOpen(g, p, area, it);      // (else the tiles are on their way)
            return true;
        }

        if (it == null) return true;      // (never: nothing to show is FullKind.Empty)
        var near = new List<(Entry E, string Path)>();
        foreach (int n in new[] { src._cursor + 1, src._cursor - 1 }) if (n >= 0 && n < src._items.Count) near.Add((src._items[n], src.PathOf(src._items[n])));
        near.RemoveAll(t => src.InZip || src.KindOf(t.E) != FullKind.Picture);      // (only a picture is to be had ready; an archive is not unpacked ahead)
        // A local picture's own size and orientation are read before its thumbnail is asked for, the neighbours' too: a thumbnail that arrives first
        // would pass for the picture's size.
        var unread = local ? near.Prepend((E: it, Path: path)).Where(t => t.E.Width == 0 && Media.Is(t.E)).ToList() : new();
        if (unread.Count > 0) _ = Thumbnails.Shared.ReadShapes(unread);
        near.RemoveAll(t => unread.Contains(t));
        int px = Math.Max(area.Width, area.Height) * _picZoom / 100;      // (enlarged, a larger thumbnail is asked for, up to the largest there is)
        if (_picZoom != ViewZoom.Normal) near.Clear();
        var pic = local && media && it.Width == 0 ? null : Thumbnails.Shared.Full(_fullOwner, it, path, px, near);
        if (pic == null)
        {
            if (Thumbnails.Shared.Missing(it, path, px)) DrawOpen(g, p, area, it);
            else Gfx.Glyph(g, "\uE91B", _iconsBig, area, p.Dim);
            return true;
        }

        double k = Math.Min((double)area.Width / pic.Width, (double)area.Height / pic.Height);
        if (sized) k = Math.Min(k, Math.Max(1.0, (double)it.Width / pic.Width));      // (a small picture is not blown up beyond its own size)
        (_picFit, _picView) = (new(Math.Max(1, (int)(pic.Width * k)), Math.Max(1, (int)(pic.Height * k))), area);
        DrawZoom(g, p, room);
        var clip = g.Save();
        g.SetClip(area, CombineMode.Intersect);
        var old = g.InterpolationMode; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        DrawPicture(g, pic, ViewZoom.Place(area, _picFit, _picZoom, _picAt));
        g.InterpolationMode = old;
        g.Restore(clip);
        return true;
    }

    // The button in the middle of a view that has nothing to show: a file has Open (as Enter in the list), the row of a new text "New text file"; a folder, none.
    private Rectangle _rNew, _rOpen;

    private void DrawOpen(Graphics g, Palette p, Rectangle area, Entry? it)
    {
        if (it == null) return;
        if (it.IsDir || it.IsDrive) { TextRenderer.DrawText(g, "No preview", _font, area, p.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding); return; }
        const string text = "Open";
        _rOpen = Middle(area, ButtonWidth(g, text));
        DrawButton(g, p, _rOpen, ViewButton.Open, "\uE8E5", text);
    }

    private void DrawNew(Graphics g, Palette p, Rectangle area)
    {
        var fresh = TextTitle.Of(TextTitle.New);
        _rNew = Middle(area, ButtonWidth(g, fresh));
        DrawButton(g, p, _rNew, ViewButton.New, "\uE710", fresh);
    }

    private int ButtonWidth(Graphics g, string text) => TextRenderer.MeasureText(g, text, _font, Size.Empty, TextFormatFlags.NoPadding).Width + Px(48);

    // The place of a button of this width in the middle; empty where there is no room for it.
    private Rectangle Middle(Rectangle area, int w)
    {
        int h = Px(34);
        return w <= area.Width && h <= area.Height ? new(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h) : Rectangle.Empty;
    }

    private void DrawButton(Graphics g, Palette p, Rectangle r, ViewButton button, string glyph, string text)
    {
        if (r.IsEmpty) return;
        Gfx.FillRound(g, _hoverView == button ? p.Hover : p.Field, r, Px(5));
        Gfx.StrokeRound(g, ListKeysView ? p.Accent : p.Stroke, r, Px(5));
        Gfx.Glyph(g, glyph, _icons, new(r.X + Px(10), r.Y, Px(20), r.Height), p.AccentText);
        TextRenderer.DrawText(g, text, _font, new Rectangle(r.X + Px(36), r.Y, r.Width - Px(36), r.Height), p.Text, Gfx.Cell);
    }

    private string EnlargeGlyph => IsEnlarged?.Invoke(this) == true ? "\uE73F" : "\uE740";

    // From the right: the × (not over an enlarged preview), enlarge, over a text that has a file the menu with the rest of what can be done with it and, where it can be edited, edit.
    private void PlaceViewButtons(bool text)
    {
        int x = Width - Px(8) + Px(2), top = (_barH - _btn) / 2;
        Rectangle Next(bool there) => there ? new(x -= _btn + Px(2), top, _btn, _btn) : Rectangle.Empty;
        _rClose = Next(_of?.Shrinks != this);
        _rEnlarge = Next(Wide);
        bool filed = !(Drafting && _text.Draft!.Path == null);      // (a new text without a file has no menu and no edit button)
        _rMore = Next(text && filed);
        _rEdit = Next(text && filed && _editor?.CanEdit == true);
        // (wider while filtered: the number of chosen tags stands beside the mark)
        int chosen = _editor?.FilterTags.Count ?? 0, wide = chosen > 0 ? _btn + Px(14) : _btn;
        _rTags = text && _editor?.TagNames.Count > 0 ? new(x -= wide + Px(2), top, wide, _btn) : Rectangle.Empty;
        PlaceCreated(text, x, top);
    }
    private int ViewButtonsLeft => new[] { _rClose, _rEnlarge, _rMore, _rEdit, _rTags, _rCreated }.Where(r => !r.IsEmpty).Min(r => r.Left);

    // The header, in the place of the list's address row: the item's name, of a text its title in bold (over one that is edited the field of its title, PaneView.Title; the find bar lies over it while it is open) the day the file was made (PaneView.Created) and the buttons.
    private void DrawViewHead(Graphics g, Palette p, string name, bool text)
    {
        PlaceViewButtons(text);
        int top = (_barH - _btn) / 2, left = Px(16), right = ViewButtonsLeft - Px(6);
        if (right > left && _title is not { Visible: true }) TextRenderer.DrawText(g, text ? TextTitle.Of(name) : name, text ? _bold : _font, Rectangle.FromLTRB(left, top, right, top + _btn), p.Text, Gfx.Cell);
        Gfx.Line(g, p.Stroke, Px(8), _barH - 1, Width - Px(8), _barH - 1);
        void Button(Rectangle r, ViewButton b, string glyph, Font font, bool on = false, Rectangle? glyphAt = null)
        {
            if (r.IsEmpty) return;
            Gfx.Toggle(g, r, Px(5), on, Lit(b) || _hover.Part == (b == ViewButton.Close ? Part.ClosePair : b == ViewButton.Enlarge ? Part.Enlarge : Part.Scrollbar));
            if (b == ViewButton.More) Gfx.Dots(g, r, Px(2), p.Text); else Gfx.Glyph(g, glyph, font, glyphAt ?? r, on ? p.AccentText : p.Text);
        }
        DrawCreated(g, p);
        if (!_rTags.IsEmpty && _editor!.FilterTags.Count is var chosen)
        {
            var mark = _rTags with { Width = _btn };
            Button(_rTags, ViewButton.Tags, "\uE8EC", _icons, chosen > 0, mark);
            if (chosen > 0)
                TextRenderer.DrawText(g, chosen.ToString(), _small, Rectangle.FromLTRB(mark.Right - Px(4), _rTags.Top, _rTags.Right, _rTags.Bottom), p.AccentText, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        Button(_rEdit, ViewButton.Edit, "\uE70F", _icons, _editor?.Edits == true);
        Button(_rMore, ViewButton.More, "", _icons);
        Button(_rEnlarge, ViewButton.Enlarge, EnlargeGlyph, _icons);
        Button(_rClose, ViewButton.Close, "\uE8BB", _iconsSmall);
    }

    private ViewButton ViewButtonAt(Point at) => _rClose.Contains(at) ? ViewButton.Close : _rEnlarge.Contains(at) ? ViewButton.Enlarge : _rMore.Contains(at) ? ViewButton.More : _rEdit.Contains(at) ? ViewButton.Edit : _rTags.Contains(at) ? ViewButton.Tags : _rCreated.Contains(at) ? ViewButton.Created : State.Over(at) ? ViewButton.Discard : _rNew.Contains(at) ? ViewButton.New : _rOpen.Contains(at) ? ViewButton.Open : Levels.Over(at) ? ViewButton.Level : ZoomButtons.Press(at) != null ? ViewButton.Zoom : ViewButton.None;

    // What the menu button over a text offers.
    private List<(string Text, string Glyph, Action Do)> MoreItems()
    {
        var items = new List<(string, string, Action)>();
        if (_editor is not { } e || _of is not { } src) return items;
        items.Add((e.Finds ? "Close find\tEsc" : "Find\tCtrl+F", "\uE721", e.ToggleFind));
        if (e.CanSavePdf) items.Add(("Save as PDF…", "\uEA90", () => _ = e.SavePdf()));
        if (CanPop) items.Add(("Open in Twinpad", TwinWindows.OutGlyph, src.PopOut));
        return items;
    }

    private void ShowMore()
    {
        using var menu = new NativeMenu();
        foreach (var (text, glyph, act) in MoreItems()) menu.Add(text, act, icon: NativeMenu.Glyph(glyph, DeviceDpi));
        menu.Show(FindForm()?.Handle ?? Handle, PointToScreen(new Point(_rMore.Left, _rMore.Bottom + Px(2))));
    }

    // A click on a button of the view; false = there is none.
    private bool ClickView(Point at)
    {
        var b = ViewButtonAt(at);
        if (b != ViewButton.None) _tip.Hide(this);
        switch (b)
        {
            case ViewButton.Close: _of!.CloseFull(); return true;
            case ViewButton.New: _of!.NewText(); return true;
            case ViewButton.Enlarge: PressEnlarge(); HoverView(PointToClient(MousePosition)); return true;
            case ViewButton.More: Opens(b, ShowMore); return true;
            case ViewButton.Edit: if (_editor?.Edits == true) _editor.EndEditing(); else _editor?.BeginEdit(); return true;
            case ViewButton.Tags: Opens(b, () => _editor?.ShowTagMenu(PointToScreen(new Point(_rTags.Left, _rTags.Bottom + Px(2))))); return true;
            case ViewButton.Created: PickCreated(); return true;
            case ViewButton.Discard: State.Press(at); return true;
            case ViewButton.Open: _of!.Open(_of.Current); return true;
            case ViewButton.Zoom: ClickZoom(at); break;
            case ViewButton.Level: ClickLevel(at); break;
            default: return false;
        }
        HoverView(at);      // (at an end, or at 100%, it is no button any more)
        return true;
    }

    // Esc is named at the button that does the same.
    private bool EscShrinks => (_of ?? this).Shrinks != null;
    private string CloseTip => EscShrinks ? "Close preview" : "Close preview (Esc)";
    private string ShrinkTip => EscShrinks ? "Back to the size before (Esc)" : "Back to the size before";

    // The mouse over a panel that shows a view.
    private void HoverView(Point at)
    {
        var on = ViewButtonAt(at);
        SayTip(on switch
        {
            ViewButton.Close => _editor?.Typing == true ? "Close preview" : CloseTip,      // (there Esc ends the editing first)
            ViewButton.Enlarge => IsEnlarged?.Invoke(this) == true ? _editor?.Typing == true ? "Back to the size before" : ShrinkTip : "Enlarge preview (Ctrl+F3)",
            ViewButton.More => "More",
            ViewButton.Edit => _editor?.Edits == true ? "Stop editing (F2, Esc)" : "Edit (F2, enlarged Ctrl+F2)",
            ViewButton.Tags => _editor?.TagTip ?? "",
            ViewButton.Created => CreatedTip,
            ViewButton.Discard => StateLine.Tip,
            ViewButton.New => _of is { _f3.Active: true } ? "New text file in this folder (Enter, F2)" : "New text file in this folder (F2)",
            ViewButton.Open => _of is { _f3.Active: true } && _of.Current != null ? "Open (Enter)" : "Open",
            ViewButton.Zoom => ZoomButtons.Tip(at, ViewActive),      // (in the list the keys have other meanings)
            ViewButton.Level => Levels.Tip(at),
            _ => "",
        });      // (also where the mouse stays: what the button does may have changed)
        if (!HoverFoot(at) & on == _hoverView) return;
        _hoverView = on;
        Invalidate();
    }
}
