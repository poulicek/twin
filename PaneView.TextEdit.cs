namespace Twin;

// PaneView: editing the text the F3 view shows (TextEditor, a child control in the view's place). Activating the view (a click in it, Tab, the key of
// Cmd.Edit) starts it, the cursor at the end; Esc goes back to the view and the list. It ends, saving, when the view moves to another file or closes.
internal sealed partial class PaneView
{
    private TextEditor? _editor;          // in the panel that shows the view (made at the first edit)
    private string _editing = "";         // the file edited here ("" = none)
    private Rectangle _rDiscard;          // the button under an edited text that was changed

    private bool EditorFocused => _editor?.ContainsFocus == true;

    // Tab while the view is open: it, not the other panel. A view with no text cannot be activated, and Tab does nothing.
    public bool ActivateView()
    {
        if (_viewer == null) return false;
        EditText();
        return true;
    }

    // Cmd.Edit. False = the view of this panel's item shows no text (the command then does what it usually does).
    public bool EditText()
    {
        if (_viewer is not { } v || KindOf(Current) != FullKind.Text) return false;
        v.StartEdit(PathOf(Current!));
        return true;
    }

    private void StartEdit(string path)
    {
        if (_editor == null)
        {
            _editor = new TextEditor { Visible = false };
            _editor.StatusChanged += Invalidate;
            _editor.Done += () => _ = EndEdit();
            Controls.Add(_editor);
        }
        bool open = _editing != path;
        if (open) { _editing = path; if (_text != null) _editor.Bounds = _text.Bounds; }
        if (_text != null) _text.Visible = false;
        _editor.Visible = true; _editor.Focus();
        if (!open) _editor.ToEnd();
        Invalidate();
        if (open) Load(path);
    }

    // A file that cannot be edited goes back to the view, with the reason.
    private async void Load(string path)
    {
        var src = _of ?? this;
        var why = await _editor!.Open(path);
        if (why.Length == 0 || IsDisposed || _editing != path) return;
        _ = EndEdit(); src.ShowMessage(why);
    }

    // The task ends with the last save: "" or what has to be told (it is shown here, too).
    public async Task<string> EndEdit()
    {
        if (_editing.Length == 0 || _editor == null) return "";
        var src = _of; bool focused = EditorFocused;
        _editing = "";
        var last = _editor.Finish();
        _editor.Visible = false; _text?.Clear();      // (the view reads the file anew)
        if (focused) (src ?? this).Focus();
        Invalidate();
        var problem = await last;
        if (IsDisposed) return problem;
        if (_editing.Length == 0) { _text?.Clear(); Invalidate(); }      // (again: an upload may have ended only now)
        if (problem.Length > 0) (src ?? this).ShowMessage(problem, keep: true);
        return problem;
    }

    // Under the text: the state of the file and the button.
    private void DrawTextFoot(Graphics g, Palette p, Rectangle room, string caption, string action)
    {
        int w = action.Length == 0 ? 0 : TextRenderer.MeasureText(g, action, _small).Width + Px(16);
        _rDiscard = w == 0 ? Rectangle.Empty : new Rectangle(Width - Px(10) - w, room.Y + Px(3), w, room.Height - Px(6));
        TextRenderer.DrawText(g, caption, _small, new Rectangle(Px(12), room.Y, Width - Px(28) - w, room.Height), p.Dim, Gfx.Cell | TextFormatFlags.HorizontalCenter);
        if (w == 0) return;
        Gfx.FillRound(g, Theme.Blend(p.Dialog, p.Text, 0.06), _rDiscard, Px(5));
        Gfx.StrokeRound(g, Theme.Blend(p.Stroke, p.Text, 0.14), _rDiscard, Px(5));
        TextRenderer.DrawText(g, action, _small, _rDiscard, p.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}
