namespace Twin;

// PaneView: the F3 view of a text or Markdown file is the editor itself (TextEditor, a child control in the picture's place), so activating it moves
// nothing. It is only read until F2 (TextEditor.Reading), the header's button or the key of Cmd.Edit (cursor at the end); F2 or Esc ends that, the next Esc closes the view. Ctrl+F2 also enlarges the view meanwhile. The arrows, in the
// list and in a text only read, lead on to the next file, which finishes this one. Active (ViewSession.Active) is the view after F3, a click in it or Tab; over a picture the keys then still go to the list.
internal sealed partial class PaneView
{
    private TextEditor? _editor;          // in the panel that shows the view (made at the first text)
    private string _editing = "";         // the file shown in it ("" = none)
    private string _stamp = "";           // the version of it that was seen last
    private string _was = "";             // the text file the shown Markdown was made from, until the list moves to it
    private Rectangle _rDiscard;          // "Discard changes" behind the state of an edited text that was changed

    private bool EditorFocused => _editor?.ContainsFocus == true || TitleFocused;
    private bool TextShown => _editor is { Visible: true };
    private void ViewEntered() { if (_of is { } src) { src._f3.Activate(); src.Invalidate(); Invalidate(); } }      // (a click in the text or its title)

    // The editor reaches over the header, where its find bar opens (TextEditor.Head).
    private void PlaceText()
    {
        int top = (_barH - _btn) / 2;
        PlaceViewButtons(true);
        _editor!.Head(_barH - top, new Size(Width - Px(8) - ViewButtonsLeft + Px(6), _btn));
        _editor.Bounds = new(Px(8), top, Math.Max(0, Width - Px(16)), Math.Max(0, Height - _statH - top - Px(4)));
        PlaceTitle();
    }

    // Tab while the view is open goes between it and the list, not to the other panel.
    public bool SwitchView()
    {
        if (_viewer == null) return false;
        if (_f3.TabLeaves(_viewer != this)) LeaveView(); else EnterView();
        return true;
    }

    private void EnterView()
    {
        if (_viewer is not { } v) return;
        _f3.Activate();
        if (ViewedKind == FullKind.Text) { if (!v.Drafting) v.ShowText(PathOf(Current!), StampOf(Current!)); v._editor!.Activate(toEnd: false); }
        else Focus();
        Invalidate(); v.Invalidate();
    }

    // The list has the keys.
    private void LeaveView()
    {
        if (_viewer is { } v && v != this) { _f3.Deactivate(); v.Invalidate(); Invalidate(); }
        Focus();
    }

    // Is there a text that Cmd.Edit edits in the view (or the offer of a new one)?
    public bool ShowsText => _viewer is not null && (KindOf(Current) == FullKind.New || ViewedKind == FullKind.Text);

    // Cmd.Edit. False = the view of this panel's item shows no text (the command then does what it usually does).
    public bool EditText()
    {
        if (NewText()) return true;
        if (_viewer is not { } v || ViewedKind != FullKind.Text) return false;
        if (!v.Drafting) v.ShowText(PathOf(Current!), StampOf(Current!));
        _f3.Activate();
        v._editor!.BeginEdit(toEnd: true);
        return true;
    }

    // Ctrl+F2 over a text: edits it with all the room there is, or ends both. False = no text is shown.
    private bool EditLarge()
    {
        if (_viewer is not { } v || ViewedKind != FullKind.Text) return false;
        EnterView();
        var e = v._editor!;
        var step = v._f3.EditLarge(e.Edits, e.CanEdit, v.ShowsOther, v.IsEnlarged?.Invoke(v) != false);
        if (step == EditStep.End) e.EndEditing();
        if (step == EditStep.EnlargeAndBegin) v.EnlargeToggled?.Invoke(v);
        if (step is EditStep.Begin or EditStep.EnlargeAndBegin) e.BeginEdit();
        return true;
    }

    private void EditingOver()
    {
        if (_f3.EditingOver(ShowsOther, IsEnlarged?.Invoke(this) == true)) EnlargeToggled?.Invoke(this);
    }

    private static string StampOf(Entry e) => e.Time.Ticks + "|" + e.Size;

    private void ShowText(string path, string stamp)
    {
        MakeEditor();
        PlaceText();
        _editor!.Visible = true;
        if (path == _was) return;      // (the list still has the text file that became the one shown)
        _was = "";
        if (_editing != path) { _ = RenameByTitle(); _editing = path; _stamp = stamp; _opening = _editor.Open(path); }
        else if (_stamp != stamp) { _stamp = stamp; _ = _editor.Recheck(); }
        _draft = null;      // (the list shows the file it became, or another one)
    }

    private void MakeEditor()
    {
        if (_editor == null)
        {
            _editor = new TextEditor { Visible = false };
            _editor.StatusChanged += () => { SyncTitle(); Invalidate(); };
            _editor.Enter += (_, _) => ViewEntered();
            _editor.Converted += Converted;
            _editor.LinkOpened += OpenLink;
            _editor.EditLargeAsked += () => _of?.EditLarge();
            _editor.EditingEnded += EditingOver;
            _editor.CtrlWheel += () => base.OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, 0, 0, 0));      // (told as the wheel over this panel)
            _editor.Lost += problem => (_of ?? this).ShowMessage(problem, keep: true);
            Controls.Add(_editor);
        }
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
        _ = RenameByTitle();
        var src = _of; bool focused = EditorFocused;
        _editing = ""; _draft = null;
        var last = _editor.Finish();
        if (focused) (src ?? this).Focus();      // (first: hidden, it would hand the keys to this panel, which would close the view)
        _editor.Visible = false;
        SyncTitle();
        EditingOver();
        var problem = await last;
        if (problem.Length > 0 && !IsDisposed) { (src ?? this).ShowMessage(problem, keep: true); TextSaves.Shared.Told(last); }
        return problem;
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
