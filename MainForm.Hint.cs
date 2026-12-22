using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Twin;

// The Ctrl card: when it appears, which keys it takes, what it shows.
internal sealed partial class MainForm
{
    // Keys the Ctrl card needs before the panel handles them (Ctrl+arrows would scroll the list otherwise).
    private bool HintKey(Keys keyData)
    {
        var k = keyData & Keys.KeyCode;
        var mods = keyData & (Keys.Control | Keys.Shift | Keys.Alt);
        // favourites: Ctrl+Shift+1..9 (also while the card is up)
        if (k >= Keys.D1 && k <= Keys.D9 && mods == (Keys.Control | Keys.Shift))
        {
            _hintBlocked = true; _hint.Visible = false;
            GoFavorite(k - Keys.D0);
            return true;
        }
        if (!_hint.Visible || mods != Keys.Control) return false;
        if (k is Keys.Up or Keys.Down or Keys.Left or Keys.Right) { _hint.Pick(k); return true; }
        return k == Keys.Enter && _hint.RunSelected();
    }
    // ---- Ctrl held: show where the next key leads ----------------------------------------------------------------
    // Ctrl + mouse (marking, opening the menu) is a use of Ctrl like any other: no card until it is pressed again.
    private void MouseUsed() { if ((ModifierKeys & Keys.Control) == 0) return; _hintBlocked = true; _hint.Visible = false; }

    private bool Typing => _l.Editing || _r.Editing;      // a text box has the keys, in whichever panel

    private void HintTick()
    {
        if (_testHint) return;
        bool ctrl = (GetAsyncKeyState(0x11) & 0x8000) != 0;
        bool overHint = _hint.Visible && _hint.Bounds.Contains(MousePosition);
        bool others = (GetAsyncKeyState(0x10) & 0x8000) != 0 || (GetAsyncKeyState(0x12) & 0x8000) != 0 || (MouseButtons != MouseButtons.None && !overHint);
        if (!ctrl) _hintBlocked = false; else if (MouseButtons != MouseButtons.None && !overHint) _hintBlocked = true;
        if (ctrl && !others && !_hintBlocked && ActiveForm == this && !Typing)
        {
            long now = Environment.TickCount64;
            if (_ctrlSince == 0) _ctrlSince = now;
            else if (!_hint.Visible && now - _ctrlSince > 450) ShowHint();
        }
        else
        {
            _ctrlSince = 0;
            if (_hint.Visible)
            {
                // releasing Ctrl confirms a highlight made with the keyboard; no highlight or the Cancel row = nothing happens
                if (!ctrl && _hint.Kbd) _hint.RunSelected();
                _hint.Visible = false;
            }
        }
    }

    private void ShowHint()
    {
        var left = new List<HintOverlay.Row> { new("\u2013", "Do nothing") };      // first and selected by default: release Ctrl to cancel
        for (int n = 1; n <= 9; n++)
        {
            var p = _saved.Hot(n);
            if (p == null) { left.Add(new(n.ToString(), "not set", null, true)); continue; }
            left.Add(new(n.ToString(), Places.NameOf(p), () => _active.Navigate(p)));
        }
        // favourites have their own keys (Ctrl+Shift+1..9, shown here as Shift+1..9), the digits stay with the preset folders
        var favRows = _saved.Favorites().Take(9).Select(f => new HintOverlay.Row("\u21E7" + f.Number, f.Name, () => OpenFavorite(_active, f.Path), !f.There)).ToList();      // dim = cannot be reached now
        static string L(Cmd c) => Commands.Letter(c);
        var here = At(_active, none: true);
        HintOverlay.Row Row(string key, string text, Cmd c) => new(key, text, () => Do(c), Commands.For(c, here).Can == Can.Never);      // dim = does not work in this place
        var go = new List<HintOverlay.Row>
        {
            new(Commands.JumpKey(Jump.OtherFolder)[^1..], "Other panel’s folder", () => { if (!_maxPane && Other.Path != _active.Path) _active.Navigate(Other.Path); }),
            new(Commands.JumpKey(Jump.Home)[^1..], "Home", () => _active.Navigate(_saved.Home)),
            new("\\", "Root of the drive", _active.GoRoot),
            new(L(Cmd.ChangeDir), "Path or search…", ChangeDir),
            Row(L(Cmd.Search), "Search here", Cmd.Search),
            new("", "This folder"),                                // an empty key = group heading
            new("D", "Favorite on/off", () => ToggleFavorite(_active)),
            new(L(Cmd.Refresh), "Refresh", _active.Reload),
        };
        var files = new List<HintOverlay.Row>
        {
            Row(Commands.Key(Cmd.Compress), "Compress to ZIP", Cmd.Compress),
            Row(Commands.Key(Cmd.Extract), "Extract ZIP", Cmd.Extract),
            new("", "Selection"),
            new("A", "Select all", () => _active.SelectAllItems(true)),
            new("W", "Restore selection", _active.RestoreSelection),
            new("", "Window"),
            new(L(Cmd.SwapPanels), "Swap panels", () => Do(Cmd.SwapPanels)),
            new(L(Cmd.Hidden), "Hidden files", () => Do(Cmd.Hidden)),
            new(L(Cmd.KeyBar), "Key bar on/off", () => Do(Cmd.KeyBar)),
            new(L(Cmd.Previews), "Previews on/off", () => Do(Cmd.Previews)),
            new(L(Cmd.TogglePanels), "One / two panels", TogglePanes),
        };
        _hint.SetContent(new("Go to folder", left), new("Favorites", favRows), new("Navigate", go), new("Archives", files));
        if (!_hint.PlaceIn(RectangleToScreen(ClientRectangle))) { _hint.Visible = false; return; }      // window too small for the card
        _hint.ShowOver(this);
    }
}
