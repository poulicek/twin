namespace Twin;

// The F3 view (GLOSSARY: View) of one panel's item: its state and every rule about it: what the view button does, what the keys do while it is open, when the list
// beside it is plain, how Ctrl+F2 and Ctrl+F3 enlarge it and Esc takes that back. Pure; the panel (PaneView.Full / TextEdit / Tiles / Pair) carries it out. What is shown of an item: FullView.
// Tests: tests/ViewSessionTests.cs.

// What the button right of the address bar does: pictures and videos as tiles, and back. Nothing = there is no button.
internal enum ViewAction { Nothing, Tiles, LeaveTiles }

// The view a panel is in, as a favorite remembers it.
internal enum PanelView { List, Tiles }

// What a key is to the list while the view is open. NotMine = the list's own key; Swallow = nothing happens.
internal enum ViewKey { NotMine, Swallow, NewText, EditLarge, Close, Previous, Next, PageUp, PageDown, Top, Bottom }

// Why the list beside a view may become plain or ordinary. Commanded = the view was enlarged by a button, a key or the double click; Unenlarged = the width was shared anew without that;
// Resized = the panels have a new width otherwise (the divider dragged, the window resized, a glide ended); Selected = the user has put the cursor on an item (or opened the view).
internal enum WidthCause { Commanded, Unenlarged, Resized, Selected }

// Ctrl+F3.
internal enum LargeStep { Open, Enlarge, Close }

// Ctrl+F2 over a text. Stay = it can only be read.
internal enum EditStep { End, Stay, Begin, EnlargeAndBegin }

internal sealed class ViewSession
{
    public bool Active { get; private set; }      // the view is the active one, not the list
    private bool _enlargedForEdit;                // (of the panel that shows the view) Ctrl+F2 enlarged it: the end of the editing takes that back

    public void Opened() => Active = true;
    public void Activate() => Active = true;
    public void Deactivate() => Active = false;
    public void Closed() => Active = false;

    // plain: the list beside an enlarged view has no tiles of its own (they are what ".." shows).
    public static ViewAction Button(bool tiles, bool canTiles, bool plain) => plain ? ViewAction.Nothing : tiles ? ViewAction.LeaveTiles : canTiles ? ViewAction.Tiles : ViewAction.Nothing;

    // Tab: true = from the view to the list, false = into the view (with one panel the view covers the list: always into it).
    public bool TabLeaves(bool overOther) => Active && overOther;

    // The list beside a view is plain (names only) while the view is enlarged by a command or the list has room for no more. oneColumn: it has not.
    public static bool PlainAfter(WidthCause cause, bool plain, bool oneColumn) => cause switch
    {
        WidthCause.Commanded => true,
        WidthCause.Unenlarged => false,
        WidthCause.Resized => oneColumn,
        _ => plain || oneColumn,
    };

    // Which cursor moves select an item (and may make a narrow list plain, or begin a new text): by a key, a click or a typed name. Marking (Shift, Insert, Space) passes over items
    // and selects none.
    public static bool KeySelects(Keys key, bool moved) => moved && (key & Keys.Shift) == 0 && (key & Keys.KeyCode) is not (Keys.Insert or Keys.Space);
    public static bool ClickSelects(bool moved, bool onNewRow, bool marking) => !marking && (moved || onNewRow);      // (the row of a new text, clicked again, is edited again)
    // The row of a new text: a click on it starts the text at once; the cursor moved there otherwise (keys, a typed name) only shows the button that does.
    public static bool EditsNewAtOnce(bool onNewRow, bool clicked) => onNewRow && clicked;
    // Up in the title of a new text: with nothing typed the last row does not hold the cursor.
    public static bool UpLeavesDraft(bool onNewRow, bool untitled, bool titleEmpty) => onNewRow && untitled && titleEmpty;

    public static LargeStep Large(bool open, bool overOther, bool enlarged) =>
        !open ? LargeStep.Open : overOther && !enlarged ? LargeStep.Enlarge : LargeStep.Close;

    // Esc goes one step back: true = an enlarged view gets the size before and stays open, false = it closes. toTiles: closing it leads back to the tiles it was opened on, which
    // are as large; that step comes first.
    public static bool EscShrinks(bool overOther, bool enlarged, bool toTiles) => overOther && enlarged && !toTiles;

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

    // While the view is over the other panel the keys of the list work as usual (Shift + arrows mark, too); over this panel only the arrows move the hidden cursor.
    // textShown: the view shows the editor. cursor: what the item under the cursor shows.
    public ViewKey Key(Keys keyData, FullKind cursor, bool overSelf, bool textShown)
    {
        if (cursor == FullKind.New && (keyData is Keys.F2 or (Keys.Control | Keys.F2) || keyData == Keys.Enter && Active)) return ViewKey.NewText;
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
