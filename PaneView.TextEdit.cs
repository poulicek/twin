namespace Twin;

// PaneView: the F3 view of a text or Markdown file is the editor itself (TextEditor, a child control in the picture's place), so activating it moves
// nothing. A click in it starts where it was clicked, the key of Cmd.Edit at the end, Tab only gives it the keys; Esc saves and goes back to the list. The arrows in the list
// lead on to the next file, which finishes this one.
internal sealed partial class PaneView
{
    private TextEditor? _editor;          // in the panel that shows the view (made at the first text)
    private string _editing = "";         // the file shown in it ("" = none)
    private string _stamp = "";           // the version of it that was seen last
    private string _was = "";             // the text file the shown Markdown was made from, until the list moves to it
    private Rectangle _rDiscard;          // the button under an edited text that was changed

    private bool EditorFocused => _editor?.ContainsFocus == true;
    private bool TextShown => _editor is { Visible: true };
    private Rectangle TextBounds => new(Px(8), Px(8), Math.Max(0, Width - Px(16)), Math.Max(0, Height - _statH - Px(12)));

    // Tab while the view is open: it, not the other panel. A picture cannot be activated, and Tab does nothing.
    public bool ActivateView()
    {
        if (_viewer == null) return false;
        EditText(toEnd: false);
        return true;
    }

    // Cmd.Edit. False = the view of this panel's item shows no text (the command then does what it usually does).
    public bool EditText(bool toEnd = true)
    {
        if (_viewer is not { } v || KindOf(Current) != FullKind.Text) return false;
        v.ShowText(PathOf(Current!), StampOf(Current!));
        v._editor!.Activate(toEnd);
        return true;
    }

    private static string StampOf(Entry e) => e.Time.Ticks + "|" + e.Size;

    private void ShowText(string path, string stamp)
    {
        if (_editor == null)
        {
            _editor = new TextEditor { Visible = false };
            _editor.StatusChanged += Invalidate;
            _editor.Done += () => { _ = _editor.Save(); (_of ?? this).Focus(); };
            _editor.Converted += Converted;
            _editor.Lost += problem => (_of ?? this).ShowMessage(problem, keep: true);
            Controls.Add(_editor);
        }
        _editor.Bounds = TextBounds;
        _editor.Visible = true;
        if (path == _was) return;      // (the list still has the text file that became the one shown)
        _was = "";
        if (_editing != path) { _editing = path; _stamp = stamp; _ = _editor.Open(path); }
        else if (_stamp != stamp) { _stamp = stamp; _ = _editor.Recheck(); }
    }

    // A plain text became Markdown: the view stays on it, and the list moves its cursor there.
    private void Converted(string from, string to)
    {
        (_editing, _was) = (to, from);
        (_of ?? this).Arrived(to);
        Invalidate();
    }

    // The view moves on: the file is saved. The task ends with "" or what has to be told (it is shown here, too).
    public async Task<string> EndEdit()
    {
        if (_editing.Length == 0 || _editor == null) return "";
        var src = _of; bool focused = EditorFocused;
        _editing = "";
        var last = _editor.Finish();
        _editor.Visible = false;
        if (focused) (src ?? this).Focus();
        var problem = await last;
        if (problem.Length > 0 && !IsDisposed) (src ?? this).ShowMessage(problem, keep: true);
        return problem;
    }

    // Under a text: the state of the file, left of the × the button that goes back.
    private void DrawTextFoot(Graphics g, Palette p, Rectangle room, string caption, string action)
    {
        int right = _rClose.Left - Px(6);
        int w = action.Length == 0 ? 0 : TextRenderer.MeasureText(g, action, _small).Width + Px(16);
        _rDiscard = w == 0 ? Rectangle.Empty : new Rectangle(right - w, _rClose.Y, w, _rClose.Height);
        TextRenderer.DrawText(g, caption, _small, new Rectangle(Px(12), room.Y, Math.Max(0, right - w - Px(18)), room.Height), p.Dim, Gfx.Cell);
        if (w == 0) return;
        Gfx.FillRound(g, Theme.Blend(p.Dialog, p.Text, 0.06), _rDiscard, Px(5));
        Gfx.StrokeRound(g, Theme.Blend(p.Stroke, p.Text, 0.14), _rDiscard, Px(5));
        TextRenderer.DrawText(g, action, _small, _rDiscard, p.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}
