namespace Twin;

// A text field whose words an EditSession decides (the inline editor, the title over an edited text): what is typed and where the caret goes is told to
// the session, what the session makes of it is written back without being taken for typing. `show` draws what the session offers. Tests: tests/ViewFocusTests.cs.
internal sealed class SessionField
{
    private readonly TextBox _box; private readonly Action _show;
    private bool _writing;      // its change events are not the user's
    public EditSession? Session { get; private set; }

    public SessionField(TextBox box, Action show)
    {
        _box = box; _show = show;
        box.TextChanged += (_, _) => Tell((s, text, at, length) => s.Typed(text, at, length));
        box.KeyUp += (_, _) => Tell((s, text, at, length) => s.Moved(text, at, length));
        box.MouseUp += (_, _) => Tell((s, text, at, length) => s.Moved(text, at, length));
    }

    private void Tell(Action<EditSession, string, int, int> what)
    {
        if (_writing || Session is not { } s) return;
        what(s, _box.Text, _box.SelectionStart, _box.SelectionLength);
        _show();
    }

    public void Start(EditSession session) => Session = session;
    public void End() => Session = null;

    // caret: also where only the selection differs (else the caret stays where the user has put it).
    public void Write(bool caret)
    {
        if (Session is not { } s) return;
        var v = s.View;
        _writing = true;
        try
        {
            if (_box.Text != v.Text) { _box.Text = v.Text; caret = true; }
            if (caret && (_box.SelectionStart != v.SelStart || _box.SelectionLength != v.SelLen)) _box.Select(v.SelStart, v.SelLen);
        }
        finally { _writing = false; }
    }

    public bool Key(EditSession.EditKey key) { if (Session?.Key(key) != true) return false; _show(); return true; }
    public void PickRow(int i) { if (Session is not { } s) return; s.PickRow(i); _show(); }
    // A line of the RenamePopup: a variable of an open "[", else a remembered name.
    public void PickOffered(int i) { if (Session is not { } s) return; if (s.View.Vars.Count > 0) s.PickVar(i); else s.PickRow(i); _show(); }
    public void Forget(int i) { if (Session is not { } s) return; s.Forget(i); _show(); }
}
