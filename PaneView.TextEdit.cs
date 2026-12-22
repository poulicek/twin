namespace Twin;

// PaneView: editing the text the F3 view shows (TextEditor, a child control in the view's place). A click in the text, the Edit button under it or the key
// of Cmd.Edit starts it; Esc goes back to the view and the list. It ends, saving, when the view moves to another file or closes.
internal sealed partial class PaneView
{
    private TextEditor? _editor;          // in the panel that shows the view (made at the first edit)
    private string _editing = "";         // the file edited here ("" = none)
    private Rectangle _rAction;           // the button under the text: Edit, or Discard changes
    private bool _actionDiscards;

    private bool EditorFocused => _editor?.ContainsFocus == true;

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
        _actionDiscards = action.StartsWith("Discard", StringComparison.Ordinal);
        int w = action.Length == 0 ? 0 : TextRenderer.MeasureText(g, action, _small).Width + Px(16);
        _rAction = w == 0 ? Rectangle.Empty : new Rectangle(Width - Px(10) - w, room.Y + Px(3), w, room.Height - Px(6));
        TextRenderer.DrawText(g, caption, _small, new Rectangle(Px(12), room.Y, Width - Px(28) - w, room.Height), p.Dim, Gfx.Cell | TextFormatFlags.HorizontalCenter);
        if (w == 0) return;
        Gfx.FillRound(g, Theme.Blend(p.Dialog, p.Text, 0.06), _rAction, Px(5));
        Gfx.StrokeRound(g, Theme.Blend(p.Stroke, p.Text, 0.14), _rAction, Px(5));
        TextRenderer.DrawText(g, action, _small, _rAction, p.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    private void ClickAction()
    {
        if (_actionDiscards) { _editor?.Discard(); _editor?.Focus(); }
        else _of?.EditText();
    }
}
