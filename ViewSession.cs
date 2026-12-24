namespace Twin;

// The F3 view (GLOSSARY: View, Notes) of one panel's item: its state and every rule about it: what the view button does, what the keys do while it is open, when it is
// Notes, how Ctrl+F2 and Ctrl+F3 enlarge it. Pure; the panel (PaneView.Full / TextEdit / Tiles) carries it out. What is shown of an item: FullView.
// Tests: tests/ViewSessionTests.cs.

// What the button right of the address bar does: it switches the panel to another view and back. Tiles: pictures and videos as a gallery. Notes: the editable
// texts, one of them enlarged beside the list. Nothing = there is no button; Choose = both fit here and a menu asks. A view that is on is left first.
internal enum ViewAction { Nothing, Tiles, LeaveTiles, Notes, CloseNotes, Choose }

// The view a panel is in, as a favorite remembers it.
internal enum PanelView { List, Tiles, Notes }

// What a key is to the list while the view is open. NotMine = the list's own key; Swallow = nothing happens.
internal enum ViewKey { NotMine, Swallow, NewText, EditLarge, Close, Previous, Next, PageUp, PageDown, Top, Bottom }

// Ctrl+F3.
internal enum LargeStep { Open, Enlarge, Close }

// Ctrl+F2 over a text. Stay = it can only be read.
internal enum EditStep { End, Stay, Begin, EnlargeAndBegin }

internal sealed class ViewSession
{
    public bool Active { get; private set; }      // the view is the active one, not the list
    public bool Notes { get; private set; }       // the view is open as the notes
    private bool _enlargedForEdit;                // (of the panel that shows the view) Ctrl+F2 enlarged it: the end of the editing takes that back

    public void Opened() => Active = true;
    public void Activate() => Active = true;
    public void Deactivate() => Active = false;
    public void ShowNotes() => Notes = true;
    public void HideNotes() => Notes = false;
    public void Closed() { Active = false; Notes = false; }

    // preview: this panel's view is open; notes: as the notes. canNotes: the list holds a text that can be edited. cursor and media (a picture or video)
    // say what the cursor is on: where both views fit, the button goes straight to its one.
    public static ViewAction Button(bool tiles, bool preview, bool canTiles, bool canNotes, bool notes = false, FullKind cursor = FullKind.Empty, bool media = false)
    {
        bool text = cursor == FullKind.Text;
        if (preview && canNotes) return notes ? ViewAction.CloseNotes : text ? ViewAction.Notes : media && canTiles ? ViewAction.Tiles : ViewAction.CloseNotes;
        if (tiles) return ViewAction.LeaveTiles;
        if (canTiles) return !canNotes ? ViewAction.Tiles : text ? ViewAction.Notes : media ? ViewAction.Tiles : ViewAction.Choose;
        return canNotes ? ViewAction.Notes : ViewAction.Nothing;
    }

    // Tab: true = from the view to the list, false = into the view (with one panel the view covers the list: always into it).
    public bool TabLeaves(bool overOther) => Active && overOther;

    // Notes opens on the cursor item if it is a text, else on the first one. stayOnUp: the user's cursor on ".." stays there (a new note is offered).
    public static bool NotesMoves(FullKind cursor, bool stayOnUp) => !(cursor == FullKind.Text || stayOnUp && cursor == FullKind.New);

    // The double click on the divider: where there are notes and the cursor item has nothing to show, it goes to the first of them; what it then shows is Notes.
    public static bool DividerMoves(bool canNotes, FullKind cursor) => canNotes && !FullView.Opens(cursor);
    // Only a text (or the offer of a new one) is enlarged, by a button or the double click; enlarged so, the view is the notes. So it is where the list beside the
    // view of a text has room for the names only.
    public static bool CanEnlarge(FullKind cursor) => cursor is FullKind.Text or FullKind.New;

    public static LargeStep Large(bool open, bool overOther, bool enlarged) =>
        !open ? LargeStep.Open : overOther && !enlarged ? LargeStep.Enlarge : LargeStep.Close;

    public EditStep EditLarge(bool editing, bool canEdit, bool overOther, bool enlarged)
    {
        if (editing) { _enlargedForEdit = true; return EditStep.End; }
        if (!canEdit) return EditStep.Stay;
        if (!overOther || enlarged) return EditStep.Begin;
        _enlargedForEdit = true;
        return EditStep.EnlargeAndBegin;
    }

    // The editing has ended: true = the enlarging is taken back.
    public bool EditingOver(bool overOther, bool enlarged)
    {
        bool back = _enlargedForEdit && overOther && enlarged;
        _enlargedForEdit = false;
        return back;
    }

    public void EnlargedByHand() => _enlargedForEdit = false;

    // While the view is over the other panel the keys of the list work as usual (Shift + arrows mark, too); over this panel only the arrows move the hidden cursor.
    // textShown: the view shows the editor. cursor: what the item under the cursor shows.
    public ViewKey Key(Keys keyData, FullKind cursor, bool overSelf, bool textShown)
    {
        if (cursor == FullKind.New && (keyData is Keys.F2 or (Keys.Control | Keys.F2) || keyData == Keys.Enter && Active)) return ViewKey.NewText;      // (in the list Enter goes up)
        if (keyData == (Keys.Control | Keys.F2)) return cursor == FullKind.Text ? ViewKey.EditLarge : ViewKey.NotMine;
        if ((keyData & (Keys.Control | Keys.Alt)) != 0) return ViewKey.NotMine;
        bool shift = (keyData & Keys.Shift) != 0;
        var key = keyData & Keys.KeyCode;
        if (shift && !overSelf && key is Keys.Up or Keys.Down) return ViewKey.NotMine;
        var own = overSelf ? ViewKey.Swallow : ViewKey.NotMine;
        switch (key)
        {
            case Keys.Escape: return shift ? ViewKey.NotMine : ViewKey.Close;
            case Keys.Up: case Keys.Left: return ViewKey.Previous;
            case Keys.Down: case Keys.Right: return ViewKey.Next;
            // A shown text is scrolled by the page keys; Home and End only where the list they would move in is covered.
            case Keys.PageUp: return textShown ? ViewKey.PageUp : own;
            case Keys.PageDown: return textShown ? ViewKey.PageDown : own;
            case Keys.Home: return overSelf && textShown ? ViewKey.Top : own;
            case Keys.End: return overSelf && textShown ? ViewKey.Bottom : own;
            case Keys.Insert: case Keys.Space: return own;
            default: return ViewKey.NotMine;
        }
    }
}
