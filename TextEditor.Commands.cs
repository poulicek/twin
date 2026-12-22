namespace Twin;

// TextEditor: what the keys and the right-click menu do with the text. The formatting commands are one table (MarkdownEdit does them).
internal sealed partial class TextEditor
{
    // shown in the menu in this order; a line between the groups
    private static readonly (MdCmd Cmd, string Label, Keys Keys, string Shown, int Group)[] Formats =
    {
        (MdCmd.Bold, "Bold", Keys.Control | Keys.B, "Ctrl+B", 0),
        (MdCmd.Italic, "Italic", Keys.Control | Keys.I, "Ctrl+I", 0),
        (MdCmd.Strike, "Strikethrough", Keys.Control | Keys.Shift | Keys.X, "Ctrl+Shift+X", 0),
        (MdCmd.Code, "Code", Keys.Control | Keys.E, "Ctrl+E", 0),
        (MdCmd.Link, "Link", Keys.Control | Keys.K, "Ctrl+K", 0),
        (MdCmd.Heading1, "Heading 1", Keys.Control | Keys.D1, "Ctrl+1", 1),
        (MdCmd.Heading2, "Heading 2", Keys.Control | Keys.D2, "Ctrl+2", 1),
        (MdCmd.Heading3, "Heading 3", Keys.Control | Keys.D3, "Ctrl+3", 1),
        (MdCmd.Bullet, "Bulleted list", Keys.Control | Keys.Shift | Keys.D8, "Ctrl+Shift+8", 1),
        (MdCmd.Number, "Numbered list", Keys.Control | Keys.Shift | Keys.D7, "Ctrl+Shift+7", 1),
        (MdCmd.Quote, "Quote", Keys.Control | Keys.Shift | Keys.D9, "Ctrl+Shift+9", 1),
        (MdCmd.Divider, "Horizontal divider", Keys.Control | Keys.Shift | Keys.H, "Ctrl+Shift+H", 1),
        (MdCmd.Table, "Table", Keys.None, "or Tab after a word", 1),
    };

    internal static Action<DataObject> ToClipboard = data =>
    {
        try { Clipboard.SetDataObject(data, true); }
        catch (System.Runtime.InteropServices.ExternalException) { }      // (another program holds the clipboard)
    };

    private bool Writable => _doc != null && !_box.ReadOnly;

    // true = the text file becomes the Markdown one, false = a Markdown copy is made, null = neither
    internal static Func<IWin32Window?, string, string, bool?> AskConvert = (owner, from, to) =>
        DarkDialog.Ask(owner!, "Format as Markdown", $"Formatting is kept in Markdown.\n\nOverwrite: {from} becomes {to}\nCreate a copy: {to} is formatted, {from} stays as it is", "Overwrite", "Create a copy", false);

    public event Action<string, string>? Converted;      // (the text file, the Markdown file now edited)

    public Task Format(MdCmd cmd)
    {
        if (!Writable) return Task.CompletedTask;
        if (!_markdown) return Convert(cmd);
        if (MarkdownEdit.Apply(_box.Text, _box.SelectionStart, _box.SelectionLength, cmd) is { } c) Make(c);
        return Task.CompletedTask;
    }

    // The first formatting of a plain text: it is made Markdown, then formatted.
    private async Task Convert(MdCmd cmd)
    {
        if (_converting || _doc is not { } doc) return;
        _converting = true;
        try
        {
            var path = _path;
            var to = await Task.Run(() => TextConvert.Target(path));
            if (doc != _doc || AskConvert(FindForm(), Name(path), Name(to)) is not { } overwrite || doc != _doc) return;
            await Save();
            if (doc != _doc || doc.Unsaved) return;      // (the status says why it was not saved)
            // a file of this PC at once, so that no panel sees it half done
            if (OnlinePath.Is(path)) await Task.Run(() => TextConvert.Make(path, to, overwrite)); else TextConvert.Make(path, to, overwrite);
            var (made, why) = await Task.Run(() => TextDocument.Open(TextStores.For(to)));
            if (doc != _doc) return;
            if (made == null) { Say(why); return; }
            (_doc, _path, _markdown) = (made, to, true);
            Converted?.Invoke(path, to);
            _box.Focus();
            Restyle(true);
            var view = MarkdownTable.ToView(_box.Text);
            if (view != _box.Text) Make(MarkdownEdit.Change(_box.Text, view, _box.SelectionStart, _box.SelectionLength));
            await Format(cmd);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OnlineException) { Say("Not converted: " + ex.Message); }
        finally { _converting = false; }
    }

    // Nothing of what is replaced on the way is seen selected, and the places of the change are not taken for places of the cursor (which would be moved
    // out of a list item's unseen beginning).
    private void Make(MdChange c)
    {
        _box.Unseen(() =>
        {
            _making = true;
            Unhide();
            _box.Select(c.Start, c.Length);
            Insert(c.Text);
            _box.Select(c.SelStart, c.SelLength);
            _making = false;
            CursorMoved();
        });
        _stops = "";      // (rows may be new)
        LineUpColumns(Lines());      // (nothing could be measured while the box was kept from showing)
    }

    // The box takes hidden characters beside a change with it, so nothing is hidden while the text is changed.
    private void Unhide()
    {
        if (_markdown) _box.Quietly(() => { _box.SelectAll(); _box.ShowAll(); });
        _looks = new();
    }

    // The selection replaced, as one step of undo. All lines are styled again: what comes in takes the look of its surroundings.
    private void Insert(string text)
    {
        _box.Replace(text);
        Restyle(true);
    }

    // Markdown goes out formatted (HTML for Word and the like, the words for a plain box) or as its source; plain text as it is.
    public void Copy(bool asSource = false)
    {
        int at = _box.SelectionStart, length = _box.SelectionLength;
        if (length == 0) return;
        var data = new DataObject();
        if (!_markdown || asSource) data.SetData(DataFormats.UnicodeText, Source(_box.Text.Substring(at, length)).Replace("\t|", " |").Replace("\n", "\r\n"));      // (rows copied without their table)
        else
        {
            var (html, plain) = MarkdownHtml.Of(_box.Text, at, length);
            data.SetData(DataFormats.UnicodeText, plain.Replace("\n", "\r\n"));
            data.SetData(DataFormats.Html, new MemoryStream(MarkdownHtml.Clip(html)));
        }
        ToClipboard(data);
    }

    private void Cut() { if (!Writable || _box.SelectionLength == 0) return; Copy(); if (!ClearCells()) Insert(""); }

    // A selection reaching into a table loses only its words. False: no table there.
    private bool ClearCells()
    {
        if (!_markdown || !Writable || _box.SelectionLength == 0 || MarkdownTable.Clear(_box.Text, _box.SelectionStart, _box.SelectionLength) is not { } c) return false;
        Make(c);
        return true;
    }

    // text is pasted as text, never with a look of its own
    private void Paste()
    {
        if (!Writable || !Clipboard.ContainsText()) return;
        var text = Clipboard.GetText().Replace("\r\n", "\n");
        ClearCells();
        if (_markdown && InTable()) { Insert(text.TrimEnd('\n').Replace("\n", " ").Replace("\t", " ").Replace("|", "\\|")); return; }      // (into one cell)
        Insert(_markdown ? MarkdownTable.ToView(text) : text);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        _wentLeft = keyData == Keys.Left;
        _keyed = true;
        switch (keyData)
        {
            // a table first (as in OneNote): these keys mean rows and cells there
            case Keys.Tab or (Keys.Shift | Keys.Tab) when Plain && MarkdownTable.Tab(_box.Text, _box.SelectionStart, keyData != Keys.Tab) is { } cell:
                Make(cell); return true;
            case Keys.Back or Keys.Delete or Keys.Enter or (Keys.Shift | Keys.Enter) or (Keys.Control | Keys.Enter) when ClearCells():
                return true;
            // (a cell has one line: Shift+Enter is a new row too)
            case Keys.Enter or (Keys.Shift | Keys.Enter) or (Keys.Control | Keys.Enter) when Plain && MarkdownTable.Enter(_box.Text, _box.SelectionStart, keyData != Keys.Enter) is { } row:
                Make(row); return true;
            case Keys.Back or Keys.Delete when Plain && MarkdownTable.Erase(_box.Text, _box.SelectionStart, keyData == Keys.Back) is { } kept:
                Make(kept); return true;
            case Keys.Delete when Plain && MarkdownEdit.Delete(_box.Text, _box.SelectionStart) is { } up:
                Make(up); return true;
            case Keys.Control | Keys.Alt | Keys.R or (Keys.Control | Keys.Alt | Keys.E) when Plain && !AltGr:      // (AltGr is typing: € is AltGr+E)
                Table((keyData & Keys.KeyCode) == Keys.R ? TableCmd.ColumnRight : TableCmd.ColumnLeft); return true;
            case Keys.Enter when _markdown && Writable && _box.SelectionLength == 0 && MarkdownEdit.Enter(_box.Text, _box.SelectionStart) is { } next:
                Make(next); return true;
            case Keys.Shift | Keys.Enter when Writable:      // (the box would put a line break of its own kind)
                if (_markdown && _box.SelectionLength == 0) Make(MarkdownEdit.NewLine(_box.Text, _box.SelectionStart)); else Insert("\n");
                return true;
            case Keys.Escape: Done?.Invoke(); return true;
            case Keys.Control | Keys.S: _ = Save(); return true;
            case Keys.Control | Keys.Shift | Keys.Z: Discard(); return true;
            case Keys.Control | Keys.C: case Keys.Control | Keys.Insert: Copy(); return true;
            case Keys.Control | Keys.Shift | Keys.C: Copy(asSource: true); return true;
            case Keys.Control | Keys.X: case Keys.Shift | Keys.Delete when _box.SelectionLength > 0: Cut(); return true;
            case Keys.Control | Keys.V: case Keys.Shift | Keys.Insert: Paste(); return true;
            case Keys.Control | Keys.Z when _markdown: AsItWas(() => _box.Undo()); return true;
            case Keys.Control | Keys.Y when _markdown: AsItWas(() => _box.Redo()); return true;
            case Keys.Tab or (Keys.Shift | Keys.Tab) when _markdown && Writable && OnItem():
                _ = Format(keyData == Keys.Tab ? MdCmd.Indent : MdCmd.Outdent); return true;
            // (held down it ends here; the box itself would step back onto the line above)
            case Keys.Shift | Keys.Tab when _markdown && Writable:
                if (Plain) Make(MarkdownEdit.Home(_box.Text, _box.SelectionStart));
                return true;
            case Keys.Back when _markdown && Writable && _box.SelectionLength == 0 && MarkdownEdit.Backspace(_box.Text, _box.SelectionStart) is { } c:
                Make(c); return true;
        }
        foreach (var f in Formats)
            if (f.Keys == keyData) { _ = Format(f.Cmd); return true; }
        switch (keyData)      // the box's own keys for a look of the text: the look is the file's
        {
            case Keys.Control | Keys.U: case Keys.Control | Keys.L: case Keys.Control | Keys.R: case Keys.Control | Keys.J: case Keys.Control | Keys.D5:
            case Keys.Control | Keys.Shift | Keys.L: case Keys.Control | Keys.Shift | Keys.A: case Keys.Control | Keys.Shift | Keys.V: return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private bool OnItem() => TouchesItem();
    private bool InTable() => Lines() is var lines && lines.Count > 0 && lines[LineAt(lines, _box.SelectionStart)] is { Block: MdBlock.Table, Depth: > 0 };

    private bool Plain => _markdown && Writable && _box.SelectionLength == 0;      // (no selection in Markdown)
    private static bool AltGr => (GetAsyncKeyState((int)Keys.RMenu) & 0x8000) != 0;
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    public void Table(TableCmd cmd)
    {
        if (_markdown && Writable && MarkdownTable.Apply(_box.Text, _box.SelectionStart, cmd) is { } c) Make(c);
    }

    // A number typed where bullets are (or the other way round) starts a sub-list.
    private void NestList()
    {
        if (Plain && MarkdownEdit.Nest(_box.Text, _box.SelectionStart) is { } c) Make(c);
    }

    // Undo, redo, discard: what comes back is not lined up again.
    private void AsItWas(Action change)
    {
        _undoing = true;
        change();
        _undoing = false;
        Restyle(true);
    }

    // After typing in a table its columns are lined up again (once the box is done with the key).
    private void LineUp()
    {
        if (!Writable || !_markdown || _box.SelectionLength > 0) return;
        if (MarkdownTable.Align(_box.Text, _box.SelectionStart) is { } c) Make(c);
    }

    private void ShowMenu(Point screen)
    {
        if (screen.X == -1 && screen.Y == -1) screen = _box.PointToScreen(_box.GetPositionFromCharIndex(_box.SelectionStart));      // (the Menu key)
        else
        {
            // a right click beside the selection moves the cursor there first
            int at = _box.GetCharIndexFromPosition(_box.PointToClient(screen));
            if (at < _box.SelectionStart || at > _box.SelectionStart + _box.SelectionLength) _box.Select(at, 0);
        }
        _box.Focus();
        bool some = _box.SelectionLength > 0;
        using var m = new NativeMenu();
        m.Add("Cut\tCtrl+X", Cut, some && Writable);
        m.Add(_markdown ? "Copy formatted\tCtrl+C" : "Copy\tCtrl+C", () => Copy(), some);
        if (_markdown) m.Add("Copy as Markdown\tCtrl+Shift+C", () => Copy(asSource: true), some);
        m.Add("Paste\tCtrl+V", Paste, Writable);
        if (Writable)
        {
            int group = -1;
            foreach (var f in Formats)
            {
                if (f.Group != group) { m.AddSeparator(); group = f.Group; }
                var cmd = f.Cmd;
                m.Add($"{f.Label}\t{f.Shown}", () => _ = Format(cmd));
            }
        }
        m.AddSeparator();
        if (_markdown && Writable && InTable())
        {
            var t = m.AddSubmenu("Table");
            t.Add("Insert column left\tCtrl+Alt+E", () => Table(TableCmd.ColumnLeft));
            t.Add("Insert column right\tCtrl+Alt+R", () => Table(TableCmd.ColumnRight));
            t.Add("Insert row above", () => Table(TableCmd.RowAbove));
            t.Add("Insert row below\tCtrl+Enter", () => Table(TableCmd.RowBelow));
            t.AddSeparator();
            t.Add("Delete column", () => Table(TableCmd.DeleteColumn));
            t.Add("Delete row", () => Table(TableCmd.DeleteRow));
            t.Add("Delete table", () => Table(TableCmd.DeleteTable));
        }
        m.AddSeparator();
        m.Add("Select all\tCtrl+A", _box.SelectAll);
        if (Changed) m.Add("Discard changes\tCtrl+Shift+Z", Discard);
        m.Show(FindForm()?.Handle ?? Handle, screen);
    }
}
