namespace Twin;

// PaneView: the keys of the list (HandleKey), quick find, link following.
internal sealed partial class PaneView
{
    // ---- keyboard -----------------------------------------------------------------------------------------------
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (TitleFocused) return TitleKey(keyData) || base.ProcessCmdKey(ref msg, keyData);
        if (_edit.Visible && keyData is Keys.Tab or (Keys.Shift | Keys.Tab)) { _field.Key(EditSession.EditKey.Tab); return true; }      // Tab confirms the suggestion, it does not leave the editor
        if (Editing) return base.ProcessCmdKey(ref msg, keyData);
        if (Intercept?.Invoke(keyData) == true) return true;
        if (_of is { } src && src != this) return src.HandleKey(keyData) || base.ProcessCmdKey(ref msg, keyData);      // (a text that is read has the focus: the files are the list's)
        if (_viewer is { PictureActive: true } v && v.PictureKey(keyData)) return true;
        if (HandleKey(keyData)) return true;
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private bool HandleKey(Keys keyData)
    {
        var was = Current;
        if (!ListKey(keyData)) return false;
        if (ViewSession.KeySelects(keyData, Current != was)) Selected();
        return true;
    }

    private bool ListKey(Keys keyData)
    {
        var k = keyData & Keys.KeyCode;
        bool ctrl = (keyData & Keys.Control) != 0, shift = (keyData & Keys.Shift) != 0, alt = (keyData & Keys.Alt) != 0;
        if (_viewer != null && FullKey(keyData)) return true;
        if (k == Keys.Escape && !ctrl && !alt && !shift && StopDownloads()) return true;      // before anything else Esc does here
        if (k == Keys.Escape && !ctrl && !alt && !shift && _qs.Length == 0 && _items.Any(x => x.Sel)) { ClearSelection(); return true; }      // Esc: deselect first
        if (_search)
        {
            if (k == Keys.Escape && !ctrl && !alt) { EndSearch(true); return true; }
            if (k == Keys.Enter && !alt && !shift) { if (ctrl) RevealCurrent(); else Open(Current); return true; }
            if (k == Keys.Back && !ctrl && !alt && !shift)
            {
                EndSearch(true);      // Backspace on the list: back to the folder that was searched (the box is for typing)
                return true;
            }
        }
        if (k == Keys.Escape && _qs.Length > 0) { _qs = ""; Invalidate(); return true; }
        if (k == Keys.Escape && !ctrl && !alt && !shift && InPair) { EndPair(); return true; }
        // type-ahead that found nothing + Enter: carry the phrase over to a real search in this folder
        if (k == Keys.Enter && !ctrl && !alt && !shift && _qs.Length > 0 && !InZip && !InFavorites && !_search
            && !_items.Any(x => !x.IsUp && x.Name.StartsWith(_qs, Search.Same)))
        { var q = _qs; _qs = ""; var at = _lister ?? this; at.BeginSearch(q); at.Focus(); return true; }      // the keys stay with the list
        if (k == Keys.Back && _qs.Length > 0 && !ctrl && !alt && !shift) { _qs = _qs[..^1]; QuickFind(); return true; }
        if (k == Keys.Space && _qs.Length > 0 && !ctrl && !alt) return false;   // goes to KeyPress
        if (Tiles && !ctrl && !alt && TileKey(k, shift)) return true;

        if (!ctrl && !alt)
        {
            switch (k)
            {
                case Keys.Up: if (shift) ShiftMove(_cursor - 1, false); else MoveTo(_cursor - 1); return true;
                case Keys.Down: if (shift) ShiftMove(_cursor + 1, false); else MoveTo(_cursor + 1); return true;
                case Keys.PageUp: if (shift) ShiftMove(Paged(1 - VisRows), false); else MoveTo(Paged(1 - VisRows)); return true;
                case Keys.PageDown: if (shift) ShiftMove(Paged(VisRows - 1), false); else MoveTo(Paged(VisRows - 1)); return true;
                case Keys.Home: if (shift) ShiftMove(0, true); else MoveTo(0); return true;
                case Keys.End: if (shift) ShiftMove(_items.Count - 1, true); else MoveTo(_items.Count - 1); return true;
                case Keys.Left: case Keys.Right: return true;
                case Keys.Enter: if (!shift) { Open(Current); return true; } break;
                case Keys.Back: if (shift) GoRoot(); else GoUp(); return true;
                case Keys.Insert: if (!shift && Current is { } c) { Toggle(c); MoveTo(_cursor + 1); return true; } break;
                case Keys.Space:
                    if (!shift && Current is { } s) { if (s.IsDir && Selectable(s)) CalcDirSize(s); Toggle(s); MoveTo(_cursor + 1); return true; }
                    break;
                case Keys.Add: if (shift) SelectSame(true, false); else SelectByMask(true); return true;
                case Keys.Subtract: if (shift) SelectSame(false, false); else SelectByMask(false); return true;
                case Keys.Multiply: if (!shift) { _list.InvertFiles(); Invalidate(); return true; } break;
                case Keys.Apps: ContextOnItem = true; ContextRequested?.Invoke(this, ContextAnchor(), ContextKind.Quick); return true;
            }
            if (shift && k == Keys.F10) { ContextOnItem = true; ContextRequested?.Invoke(this, ContextAnchor(), ContextKind.Full); return true; }
            // Shift+A..Z = change drive (only while no quick search is running, so capitals still work in the search)
            if (shift && _qs.Length == 0 && k >= Keys.A && k <= Keys.Z)
            {
                var root = ((char)k) + ":\\";
                if (Environment.GetLogicalDrives().Contains(root, StringComparer.OrdinalIgnoreCase)) { Navigate(root); return true; }
            }
        }
        if (ctrl && !alt && !shift && (MapVirtualKey((uint)k, 2) & 0x7FFF) == '\\') { GoRoot(); return true; }   // Ctrl+\ on any layout
        if (ctrl && !alt && shift && k == Keys.A) { ClearSelection(); return true; }
        if (ctrl && !alt && !shift)
        {
            switch (k)
            {
                case Keys.PageUp: GoUp(); return true;
                case Keys.PageDown: if (Current is { IsDir: true, IsUp: false } d) Open(d); return true;
                case Keys.Back: GoRoot(); return true;
                case Keys.A: SelectAllItems(true); return true;
                case Keys.W: RestoreSelection(); return true;
                case Keys.F3: ToggleLarge(); return true;
                case Keys.F4: SetSort("ext", true); return true;
                case Keys.F5: SetSort("date", true); return true;
                case Keys.F6: SetSort("size", true); return true;
                case Keys.Home: { int i = _items.FindIndex(x => !x.IsDir); if (i >= 0) MoveTo(i); return true; }
                case Keys.Up: Scroll(-1); return true;
                case Keys.Down: Scroll(1); return true;
                case Keys.Oemplus: SelectByMask(true); return true;
                case Keys.OemMinus: SelectByMask(false); return true;
                case Keys.Add: SelectAllItems(true); return true;
                case Keys.Subtract: SelectAllItems(false); return true;
                case Keys.Multiply: InvertAll(); return true;
                case Keys.T: FollowLink(); return true;
            }
        }
        if (ctrl && shift && !alt)
        {
            switch (k)
            {
                case Keys.Add: SelectSame(true, true); return true;
                case Keys.Subtract: SelectSame(false, true); return true;
            }
        }
        if (alt && !ctrl)
        {
            switch (k)
            {
                case Keys.Left: if (!shift) { GoBack(); return true; } break;
                case Keys.Right: if (!shift) { GoForward(); return true; } break;
                case Keys.Up: GoSelected(-1, false); return true;
                case Keys.Down: GoSelected(1, false); return true;
                case Keys.Home: GoSelected(-1, true); return true;
                case Keys.End: GoSelected(1, true); return true;
                case Keys.F10: if (shift) { ContextRequested?.Invoke(this, ContextAnchor(), ContextKind.Directory); return true; } break;
            }
        }
        if (ctrl && alt && k == Keys.Insert) { if (_path.Length > 0) CopyPath(); return true; }
        return false;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);

    public void ShowProps()
    {
        var items = _list.Inspected();
        var paths = items.Count > 0 ? items.Select(PathOf).ToList() : _path.Length > 0 ? new List<string> { _path } : new();
        if (paths.Count > 0 && !Native.Properties(FindForm()!.Handle, paths)) ShowMessage("Properties cannot be shown: something is no longer there");
    }

    public void CopyNames(bool full)
    {
        var t = Targets();
        CopyText(string.Join("\r\n", t.Select(e => full ? PathOf(e) : e.Name)), "Copied " + (full ? "full names" : "names"));
    }

    // Text onto the clipboard, saying so; another program may be holding it.
    public void CopyText(string text, string done) => ShowMessage(Clip.SetText(text) ? done : "The clipboard is in use by another program");

    private void FollowLink()
    {
        if (InOnline || Current is not { IsDir: false } c || !c.Ext.Equals("lnk", StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell")!;
            dynamic sh = Activator.CreateInstance(t)!;
            string target = sh.CreateShortcut(PathOf(c)).TargetPath;
            if (Directory.Exists(target)) Navigate(target);
            else if (File.Exists(target)) Locate(target);
            else ShowMessage("Link target not found");
        }
        catch (Exception ex) { ShowMessage(ex); }
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (PictureActive && _of != this) { _of!.OnKeyPress(e); return; }      // (quick search in the list)
        if (_of == this || _edit.Visible || char.IsControl(e.KeyChar)) return;      // (no quick search behind the picture)
        if (_search) { FocusBox(); _sbox.AppendText(e.KeyChar.ToString()); _sbox.SelectionStart = _sbox.Text.Length; e.Handled = true; return; }
        _qs += e.KeyChar;
        QuickFind();
        e.Handled = true;
    }

    private void QuickFind()
    {
        if (_qs.Length > 0)
        {
            int i = _items.FindIndex(x => !x.IsUp && x.Name.StartsWith(_qs, Search.Same));
            if (i >= 0)
            {
                bool moved = i != _cursor;
                _cursor = i; EnsureVisible();
                if (moved) Selected();
            }
        }
        Invalidate();
    }

    private Point ContextAnchor()
    {
        if (Tiles) { var t = TileRect(_cursor); return PointToScreen(new Point(t.X + t.Width / 2, Math.Clamp(t.Bottom, RowsTop, Height))); }
        int y = RowY(_cursor) + _rowH;
        return PointToScreen(new Point(Px(60), Math.Clamp(y, RowsTop, Height)));
    }

}
