using System.Runtime.InteropServices;

namespace Twin;

// PadForm: the pad as a sticky note (PadNote), switched on and off by the user. The note itself is not on top of other windows; a tool that pins windows there switches it on, unpinning switches
// it off: Windows is asked after every change of the window's place. The note has no title bar: its header is part of the client area and moves the window; the frame, its shadow and round corners stay Windows'.
internal sealed partial class PadForm
{
    public const Keys NoteKey = Keys.Control | Keys.T;

    private bool _note, _turning, _onTop;      // _onTop: as last followed
    private (Rectangle Pad, Rectangle Start, bool Maximized, int Zoom, int Dpi) _before;      // the pad as it was, and where the note began
    private int _noteZoom = PadNote.Zoom;

    internal bool IsNote => _note;
    private bool OnTop => (GetWindowLong(Handle, -20 /* GWL_EXSTYLE */) & 0x8 /* WS_EX_TOPMOST */) != 0;

    private bool CanTurn => _open && !_busy && !_turning && !IsDisposed && IsHandleCreated && WindowState != FormWindowState.Minimized;

    // The pad again is not left on top, whoever put it there.
    internal void AsNote(bool on)
    {
        if (!CanTurn || on == _note) return;
        if (!on && OnTop) SetWindowPos(Handle, -2 /* HWND_NOTOPMOST */, 0, 0, 0, 0, 0x1 | 0x2 | 0x10 /* no size, no move, not activated */);
        _onTop = OnTop;
        Turn(on);
    }

    private void FollowPin()
    {
        if (!CanTurn || OnTop == _onTop) return;
        _onTop = OnTop;
        if (_onTop != _note) Turn(_onTop);
    }

    private void Turn(bool note)
    {
        _turning = true;
        try { if (note) ToNote(); else ToPad(); }
        finally { _turning = false; }
        Refit();
    }

    private void ToNote()
    {
        bool max = WindowState == FormWindowState.Maximized;
        if (max) WindowState = FormWindowState.Normal;
        var pad = Bounds;
        var start = PadNote.Start(pad, new(Px(_s.StickyWidth), Px(_s.StickyHeight)), Screen.FromControl(this).WorkingArea);
        _before = (pad, start, max, _editor.Zoom, DeviceDpi);
        _note = true;
        _editor.OnlyRead(true);
        MinimumSize = new(Px(PadNote.Least.Width), Px(PadNote.Least.Height));
        MaximizeBox = false;
        Theme.Note = true;
        Reframe();
        Bounds = start;
        _editor.Sizes(PadNote.Zoom, PadNote.LeastZoom);
        _editor.ZoomTo(_noteZoom);
    }

    private void ToPad()
    {
        var back = PadBounds();
        KeepNoteSize();
        _noteZoom = _editor.Zoom;
        _note = false;
        MaximizeBox = true;
        Theme.Note = false;
        Reframe();
        Bounds = back;
        MinimumSize = PadLeast;
        if (_before.Maximized) WindowState = FormWindowState.Maximized;
        _editor.Sizes(ViewZoom.Normal, ViewZoom.Least);
        _editor.ZoomTo(_before.Zoom);
        _editor.OnlyRead(false);
    }

    private Size PadLeast => new(Px(380), Px(260));

    // Where the pad goes back to from the note.
    private Rectangle PadBounds()
    {
        var pad = _before.Pad;
        if (DeviceDpi != _before.Dpi) pad.Size = new(pad.Width * DeviceDpi / _before.Dpi, pad.Height * DeviceDpi / _before.Dpi);      // (it was moved to a monitor of another scale)
        var now = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        return PadNote.Back(pad, _before.Start, now, Screen.FromRectangle(now).WorkingArea);
    }

    private void KeepNoteSize()
    {
        var size = WindowState == FormWindowState.Normal ? Size : RestoreBounds.Size;
        int w = size.Width * 96 / DeviceDpi, h = size.Height * 96 / DeviceDpi;
        _s.Change(s => (s.StickyWidth, s.StickyHeight) = (w, h));
    }

    private void Reframe()
    {
        Theme.EdgeOf(Handle, _note ? PadNote.Edge(Theme.Dark) : null);
        SetWindowPos(Handle, 0, 0, 0, 0, 0, 0x1 | 0x2 | 0x4 | 0x10 | 0x20 /* SWP_FRAMECHANGED */);
    }

    // What the note answers instead of Windows. True: the message is dealt with.
    private bool NoteFrame(ref Message m)
    {
        if (!_note || WindowState == FormWindowState.Minimized) return false;
        switch (m.Msg)
        {
            case 0x83 /* WM_NCCALCSIZE */ when m.WParam != 0:      // no title bar: the client area goes up to the window's edge
                int top = Marshal.ReadInt32(m.LParam, 4);
                base.WndProc(ref m);
                Marshal.WriteInt32(m.LParam, 4, top);
                return true;
            case 0x84 /* WM_NCHITTEST */:
                base.WndProc(ref m);
                if (m.Result != 1 /* HTCLIENT */) return true;
                long l = m.LParam;
                var at = PointToClient(new((short)l, (short)(l >> 16)));
                if (_buttons.Any(b => b.At.Contains(at))) return true;
                if (at.Y < Px(5)) m.Result = at.X < Px(10) ? 13 : at.X >= ClientSize.Width - Px(10) ? 14 : 12;      // HTTOPLEFT, HTTOPRIGHT, HTTOP
                else if (at.Y < Bar) m.Result = 2 /* HTCAPTION */;
                return true;
        }
        return false;
    }

    private void FitNote()
    {
        int size = Px(24), top = (Bar - size) / 2, x = ClientSize.Width - Px(4);
        _buttons = [];
        void Head(string glyph, string tip, Action run) => _buttons.Add(new(new(x -= size + Px(2), top, size, size), glyph, tip, (_, _) => run()));
        Head("\uE740", "Back to full size and editing (Ctrl+T)", () => AsNote(false));
        _rName = Rectangle.FromLTRB(Px(12), top, Math.Max(Px(12), x - Px(6)), top + size);
        _editor.Head(Bar - top, new(ClientSize.Width - Px(4) - x + Px(4), size));
        _editor.Bounds = new(Px(4), top, Math.Max(0, ClientSize.Width - Px(8)), Math.Max(0, ClientSize.Height - top));
    }

    internal void DrawNote(Graphics g)
    {
        var p = Theme.P;
        bool active = ContainsFocus;
        g.Clear(p.Back);
        using (var strip = new SolidBrush(PadNote.Strip(Theme.Dark))) g.FillRectangle(strip, 0, 0, ClientSize.Width, Bar);
        using (var band = new SolidBrush(PadNote.Band)) g.FillRectangle(band, 0, 0, ClientSize.Width, Px(PadNote.BandHeight));
        // (there is no foot: only that the text is not in its file is said)
        var name = TextTitle.Of(Called) + (_editor.HasUnsaved ? "  ·  " + _editor.Status : "");
        TextRenderer.DrawText(g, name, _small, _rName, active ? p.Text : p.Dim, Gfx.Cell);
        for (int i = 0; i < _buttons.Count; i++)
        {
            if (i == _hot) Gfx.FillRound(g, p.Hover, _buttons[i].At, Px(4));
            Gfx.Glyph(g, _buttons[i].Face, _marks!, _buttons[i].At, active || i == _hot ? p.Text : p.Dim);
        }
    }

    // What the foot says of the pad; the note has none.
    private void Tell(string what) { if (_note) DarkDialog.Info(this, "Twinpad", what); else _editor.Say(what); }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
}
