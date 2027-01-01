using System.Runtime.InteropServices;

namespace Twin;

// TextEditor: a text is read until it is asked to be edited (F2, the host's button), and again after F2 or Esc. While it is read the box is locked, shows no
// cursor, no marks and no wavy lines, and the keys are those of ReadKeys.
internal sealed partial class TextEditor
{
    private bool _edits;

    public event Action? EditLargeAsked;      // Ctrl+F2: the host gives the text more room and edits it, or takes both back
    public event Action? EditingEnded;        // in whatever way

    public bool AlwaysEdits { get; init; }      // the host has no reading: what can be edited is edited
    private bool _onlyRead;
    public event Action? EditAsked;      // while it is only read: the host may end that
    public bool Edits => _edits && CanEdit;
    public bool CanEdit => _doc != null || _loading;       // (while it opens nobody knows yet)
    public bool Typing => ContainsFocus && (_edits && !_box.ReadOnly || Finding);      // the keys are text

    // Work with the file that is under way, one at a time. Converting and storing files lock the text they are for: the change that comes last was made for the
    // text as it is. A renaming lets the typing go on.
    private enum Work { Converting, Storing, Moving }
    private sealed record Job(Work What, TextDocument? Of);
    private Job? _job;

    private bool Busy => _job != null;
    private bool Locked => _job is { What: not Work.Moving, Of: { } of } && of == _doc;      // (another text opened meanwhile is not)

    private Job Begin(Work what, TextDocument? of)
    {
        _job = new(what, of);
        if (Locked) Lock();
        return _job;
    }

    private void End(Job job)
    {
        if (_job == job) _job = null;      // (else a later renaming goes on)
        if (!IsDisposed && !_loading) Lock();
    }

    private void Lock() => _box.ReadOnly = _doc == null || !_edits || Locked;

    // Edits the text and takes the keys. A selection stays, with the bar over it. The cursor stays where it was (out of sight: it goes to what is seen), or goes `toEnd`. A text that cannot be edited only takes the keys.
    public void BeginEdit(bool toEnd = false)
    {
        if (!CanEdit) { Activate(false); return; }
        if (_onlyRead) EditAsked?.Invoke();
        if (_onlyRead) return;
        bool was = Edits;
        _edits = true;
        if (!_loading) Lock();
        if (!was && !toEnd && !_loading) CursorInSight();
        Activate(toEnd);
        ModeChanged();
    }

    // Back to reading; what was typed is saved and accepted: nothing is marked and nothing left to discard.
    public void EndEditing()
    {
        if (!_edits || Locked || AlwaysEdits) return;
        _box.Focus();      // (first: the replacing row goes)
        _edits = false;
        if (!_loading) Lock();
        SaveAndAccept();
        ModeChanged();
        MoveChanges();
        EditingEnded?.Invoke();
    }

    // What is there now is the text from here on.
    private void SaveAndAccept()
    {
        _ = Save();
        _doc?.Accept();
        ChangesFromHere();
    }

    // The host shows the text for a while only to be read, and gives it back to be edited (else it always is: AlwaysEdits). Unlike the end of the editing this accepts nothing:
    // undo, the marks of changes and "Discard changes" are there again afterwards.
    public void OnlyRead(bool on)
    {
        if (on == _onlyRead) return;
        _onlyRead = on;
        CloseFind();
        _edits = !on;
        if (!_loading) Lock();
        if (on) _ = Save();
        ModeChanged();
        MoveChanges();
    }

    private void ModeChanged()
    {
        _worked = Edits;
        CloseSuggestions();
        if (_find != null) _find.CanReplace = Writable;
        Relook(Anew.Look | Anew.Rules | Anew.Bar | Anew.Spelling | Anew.Hits);
        StatusChanged?.Invoke();
    }

    private void CursorInSight()
    {
        if (!_box.IsHandleCreated || _box.SelectionLength > 0) return;
        int y = _box.GetPositionFromCharIndex(_box.SelectionStart).Y;
        if (y >= 0 && y < _box.ClientSize.Height) return;
        int at = _box.InSight().From;
        if (_box.GetPositionFromCharIndex(at).Y < 0 && _box.GetFirstCharIndexFromLine(_box.GetLineFromCharIndex(at) + 1) is var next && next > at) at = next;      // (the first whole row)
        var top = _box.ScrollAt;
        _box.Select(at, 0);
        _box.ScrollAt = top;
    }

    // The keys that start and end the editing, wherever in this control the cursor is.
    private bool SwitchKey(Keys keyData)
    {
        if (keyData == PopKey && PopAsked is { } pop) { pop(); return true; }
        if (Untitled && keyData == (Keys.Control | Keys.S)) { SaveAsked?.Invoke(); return true; }
        if (keyData == Keys.F2) { if (Edits) EndEditing(); else BeginEdit(); return true; }
        if (keyData != (Keys.Control | Keys.F2)) return false;
        EditLargeAsked?.Invoke();
        return true;
    }

    // False = the key is not for this control, null = the box does with it what it does.
    private bool? Read(Keys keyData)
    {
        switch (ReadKeys.Of(keyData, _finds))
        {
            case ReadKey.Host: return false;
            case ReadKey.Box: return null;
            case ReadKey.PageUp: Page(-1); break;
            case ReadKey.PageDown: Page(1); break;
            case ReadKey.Top: ScrollToEnd(false); break;
            case ReadKey.End: ScrollToEnd(true); break;
            case ReadKey.Find: OpenFind(false); break;
            case ReadKey.Replace: BeginEdit(); OpenFind(true); break;
            case ReadKey.CloseFind: CloseFind(); break;
            case ReadKey.Next: FindNext(false); break;
            case ReadKey.Previous: FindNext(true); break;
            case ReadKey.Copy: Copy(); break;
            case ReadKey.CopySource: Copy(asSource: true); break;
            case ReadKey.SelectAll: _box.SelectAll(); break;
        }
        return true;
    }

    // The box shows its cursor in a locked text, too: it is hidden there, each time the box shows it.
    private sealed partial class Box
    {
        private bool _caretHid;

        protected override void OnReadOnlyChanged(EventArgs e) { base.OnReadOnlyChanged(e); Caret(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); _caretHid = false; }      // (it is gone)

        private void Caret()
        {
            if (!IsHandleCreated || !Focused) return;
            if (!ReadOnly) { if (_caretHid) ShowCaret(Handle); _caretHid = false; return; }
            var i = new ThreadInfo { Size = Marshal.SizeOf<ThreadInfo>() };
            if (GetGUIThreadInfo(GetCurrentThreadId(), ref i) && i.Caret == Handle && (i.Flags & 1 /* GUI_CARETBLINKING */) != 0 && HideCaret(Handle)) _caretHid = true;
        }

        [StructLayout(LayoutKind.Sequential)] private struct ThreadInfo { public int Size, Flags; public IntPtr Active, Focus, Capture, Menu, Move, Caret; public int L, T, R, B; }
        [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref ThreadInfo info);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    }
}
