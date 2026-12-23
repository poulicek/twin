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
    private Rectangle _rDiscard;          // "Discard changes" behind the state of an edited text that was changed
    private Rectangle _rZoomOut, _rZoom, _rZoomIn;      // at the right end of the same line: smaller, the size (a click: 100%), larger

    private bool EditorFocused => _editor?.ContainsFocus == true;
    private bool TextShown => _editor is { Visible: true };
    // The editor reaches over the header, where its find bar opens (TextEditor.Head).
    private void PlaceText()
    {
        int top = (_barH - _btn) / 2;
        _editor!.Head(_barH - top, new Size(2 * _btn + Px(8), _btn));
        _editor.Bounds = new(Px(8), top, Math.Max(0, Width - Px(16)), Math.Max(0, Height - _statH - top - Px(4)));
    }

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
        PlaceText();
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

    private ViewButton ZoomButtonAt(Point at)
    {
        int now = _editor?.Zoom ?? TextZoom.Normal;
        return _rZoomOut.Contains(at) && now > TextZoom.Least ? ViewButton.ZoomOut : _rZoomIn.Contains(at) && now < TextZoom.Most ? ViewButton.ZoomIn
            : _rZoom.Contains(at) && now != TextZoom.Normal ? ViewButton.ZoomReset : ViewButton.None;
    }

    // The size of the text at the right end of the status line. Returns the room left for the rest.
    private Rectangle DrawZoom(Graphics g, Palette p, Rectangle room)
    {
        const TextFormatFlags middle = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
        int now = _editor?.Zoom ?? TextZoom.Normal;
        int top = room.Y + Px(3), h = room.Height - Px(6), wide = TextRenderer.MeasureText(g, $"{TextZoom.Most}%", _small, Size.Empty, TextFormatFlags.NoPadding).Width + 2 * Px(6);
        _rZoomIn = new(room.Right - Px(8) - h, top, h, h);
        _rZoom = new(_rZoomIn.X - wide, top, wide, h);
        _rZoomOut = new(_rZoom.X - h, top, h, h);
        Color Of(ViewButton b, Rectangle r, bool can, Color idle)
        {
            if (!can) return p.Dim;
            if (_hoverView != b) return idle;
            Gfx.FillRound(g, p.Hover, r, Px(4));
            return p.Text;
        }
        Gfx.Glyph(g, "\uE738", _iconsSmall, _rZoomOut, Of(ViewButton.ZoomOut, _rZoomOut, now > TextZoom.Least, p.Text));
        TextRenderer.DrawText(g, $"{now}%", _small, _rZoom, Of(ViewButton.ZoomReset, _rZoom, now != TextZoom.Normal, p.AccentText), middle);
        Gfx.Glyph(g, "\uE710", _iconsSmall, _rZoomIn, Of(ViewButton.ZoomIn, _rZoomIn, now < TextZoom.Most, p.Text));
        return Rectangle.FromLTRB(room.X, room.Y, _rZoomOut.X, room.Bottom);
    }

    // Under a text: the state of the file, and behind it what takes the changes back.
    private void DrawTextFoot(Graphics g, Palette p, Rectangle room, string state, bool changed)
    {
        const string action = "Discard changes", dot = "   ·   ";
        int Wide(string s) => TextRenderer.MeasureText(g, s, _small, Size.Empty, TextFormatFlags.NoPadding).Width;
        int left = Px(16), right = Width - Px(12), pad = Px(6), w = changed ? Wide(action) + 2 * pad : 0, between = changed ? Wide(dot) : 0;
        int wide = Math.Max(0, Math.Min(Wide(state) + Px(2), right - left - w - between));      // (a long reason is cut, the button stays)
        TextRenderer.DrawText(g, state, _small, new Rectangle(left, room.Y, wide, room.Height), p.Dim, Gfx.Cell);
        _rDiscard = changed ? new Rectangle(left + wide + between - pad, room.Y + Px(3), w, room.Height - Px(6)) : Rectangle.Empty;
        if (!changed) return;
        TextRenderer.DrawText(g, dot, _small, new Rectangle(left + wide, room.Y, between, room.Height), p.Dim, Gfx.Cell);
        if (_hoverView == ViewButton.Discard) Gfx.FillRound(g, p.Hover, _rDiscard, Px(4));
        TextRenderer.DrawText(g, action, _small, _rDiscard, _hoverView == ViewButton.Discard ? p.Text : p.AccentText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}
