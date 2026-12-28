namespace Twin;

// TextEditor: what the keys and the right-click menu do with the text. The formatting commands are one table (MarkdownEdit does them).
internal sealed partial class TextEditor
{
    // shown in the bar in this order; a gap between the groups
    private static readonly (MdCmd Cmd, string Label, Keys Keys, string Shown, int Group)[] Formats =
    {
        (MdCmd.Bold, "Bold", Keys.Control | Keys.B, "Ctrl+B", 0),
        (MdCmd.Italic, "Italic", Keys.Control | Keys.I, "Ctrl+I", 0),
        (MdCmd.Strike, "Strikethrough", Keys.Control | Keys.Shift | Keys.X, "Ctrl+Shift+X", 0),
        (MdCmd.Code, "Code", Keys.Control | Keys.E, "Ctrl+E", 0),
        (MdCmd.Link, "Link", Keys.Control | Keys.K, "Ctrl+K", 0),
        (MdCmd.Heading1, "Heading 1", Keys.Control | Keys.Alt | Keys.D1, "Ctrl+Alt+1", 1),
        (MdCmd.Heading2, "Heading 2", Keys.Control | Keys.Alt | Keys.D2, "Ctrl+Alt+2", 1),
        (MdCmd.Heading3, "Heading 3", Keys.Control | Keys.Alt | Keys.D3, "Ctrl+Alt+3", 1),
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
        if (!Writable || !_markdown) return Task.CompletedTask;
        if ((EmojiMarks.Command(_box.Text, _box.SelectionStart, _box.SelectionLength, cmd) ?? MarkdownEdit.Apply(_box.Text, _box.SelectionStart, _box.SelectionLength, cmd)) is { } c)
        {
            if (TextFile.IsPlain(_path) && TextConvert.Adds(_box.Text, After(c))) return Convert(c);
            Make(c);
        }
        return Task.CompletedTask;
    }

    private string After(MdChange c) => _box.Text.Remove(c.Start, c.Length).Insert(c.Start, c.Text);

    // A text file gets its first Markdown: it is made a Markdown file, then changed.
    private async Task Convert(MdChange change)
    {
        if (_converting || _moving || _doc is not { } doc) return;
        _converting = true;
        _box.ReadOnly = true;      // (what was typed now would stay in the old text)
        try
        {
            // (a new text without a file is asked about under the name its title gives it)
            var path = _draft is { Path: null } named ? OnlinePath.Join(named.Dir, TextTitle.Draft(named.Title, _ => false)) : _path;
            var asked = path;
            var to = await Task.Run(() => TextConvert.Target(asked));
            if (doc != _doc || AskConvert(FindForm(), TextSaves.Name(path), TextSaves.Name(to)) is not { } overwrite || doc != _doc) return;
            await Save();
            if (doc != _doc || doc.Unsaved) return;      // (the status says why it was not saved)
            // a new text that is still empty gets its file now, to be converted
            if (_draft is { } draft)
            {
                await Task.Run(() => draft.Create([]));
                if (doc != _doc) return;
                Adopt();
            }
            path = _path;
            // the save has made the file of a new text: its .md goes by the name it got
            if (path != asked) { var file = path; to = await Task.Run(() => TextConvert.Target(file)); if (doc != _doc) return; }
            // a file of this PC at once, so that no panel sees it half done
            if (OnlinePath.Is(path)) await Task.Run(() => TextConvert.Make(path, to, overwrite)); else TextConvert.Make(path, to, overwrite);
            var (made, why) = await Task.Run(() => TextDocument.Open(TextStores.For(to)));
            if (doc != _doc) return;
            if (made == null) { Say(why); return; }
            (_doc, _path) = (made, to);
            ChangesFromHere();      // (the file made starts from the text as it is now)
            Lock();
            Converted?.Invoke(path, to);
            _box.Focus();
            Make(change);      // (the box was locked: its text is the one the change was made for)
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OnlineException) { Say("Not converted: " + ex.Message); }
        finally
        {
            _converting = false;
            if (doc == _doc) Lock();      // (not converted: the same text goes on)
        }
    }

    // Nothing of what is replaced on the way is seen selected, and the places of the change are not taken for places of the cursor (which would be moved
    // out of a list item's unseen beginning).
    private void Make(MdChange c)
    {
        if (!Allowed(c.Start, c.Length, c.Text)) return;
        // rows come or go: a "+" at or under them is off until it has its new place, not left standing on the new row
        if (c.Text.Contains('\n') || _box.Text.AsSpan(c.Start, c.Length).Contains('\n'))
        {
            int y = _box.PlaceOf(c.Start).Y;
            foreach (var plus in _pluses) if (plus.Bottom > y) plus.Visible = false;
        }
        _box.Unseen(() =>
        {
            During(Own.Making, () =>
            {
                Unhide();      // (before the selection: the box moves one that ends beside hidden text)
                _box.Select(c.Start, c.Length);
                Insert(c.Text);
                _box.Select(c.SelStart, c.SelLength);
                if (ShowPlace(c.SelStart)) { Restyle(); _box.Select(c.SelStart, c.SelLength); }      // (the box had put it beside what was hidden)
            });
            CursorMoved();
        });
        Relook(Anew.Rows);      // (rows may be new)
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
        if (!_filling && !Allowed(_box.SelectionStart, _box.SelectionLength, text)) return;
        Unhide();
        _box.Replace(text);
        Restyle(true);
    }

    private const string OwnFormat = "Twin.Markdown";      // the source, for a paste in Twin

    // Markdown goes out formatted (HTML for Word and the like, the words for a plain box) or as its source; plain text as it is. For Twin itself the source
    // is always with it. Where a link's definition is seen and selected, or a part of it, that is what is copied.
    public void Copy(bool asSource = false)
    {
        int at = _box.SelectionStart, length = _box.SelectionLength;
        if (length == 0) return;
        var data = new DataObject();
        var source = _markdown ? Copied(at, length) : "";
        if (_markdown) data.SetData(OwnFormat, source);
        if (_markdown && !asSource && SeesDefinition(at, length)) data.SetData(DataFormats.UnicodeText, source);
        else if (!_markdown || asSource) data.SetData(DataFormats.UnicodeText, Source(_box.Text.Substring(at, length)).Replace("\t|", " |").Replace("\n", "\r\n"));      // (rows copied without their table)
        else
        {
            var (html, plain) = MarkdownHtml.Of(_box.Text, at, length);
            data.SetData(DataFormats.UnicodeText, plain.Replace("\n", "\r\n"));
            data.SetData(DataFormats.Html, new MemoryStream(MarkdownHtml.Clip(html)));
        }
        ToClipboard(data);
    }

    // The selection as source. Marks that are seen are taken as they are selected; of hidden ones both or none, so that no half of a link is left.
    private string Copied(int at, int length)
    {
        Lines();
        var text = MarkdownHtml.Source(_box.Text, at, length, n => n == _revealed && _lines[n].Block != MdBlock.Table, (n, h) => n == _revealed && _opened >= 0 && _lines[n].Hrefs[_opened] == h);
        return Source(text).Replace("\t|", " |").Replace("\n", "\r\n");
    }

    // Inside of one link that shows its definition, more than its words: all of it, or its address.
    private bool SeesDefinition(int at, int length)
    {
        if (_revealed < 0 || !InStep || _revealed >= _lines.Count) return false;
        var l = _lines[_revealed];
        int a = at - l.Start, b = a + length;
        if (a < 0 || b > l.Text.Length) return false;
        return l.Hrefs.Where((_, i) => l.Block != MdBlock.Table || i == _opened).Any(h => a >= h.Start && b <= h.End && (a < h.Words || b > h.Words + h.WordsLength));
    }

    private void Cut() { if (!Writable || _box.SelectionLength == 0) return; Copy(); if (!ClearCells()) Insert(""); }

    // A selection reaching into a table loses only its words. False: no table there.
    private bool ClearCells()
    {
        if (!_markdown || !Writable || _box.SelectionLength == 0 || MarkdownTable.Clear(_box.Text, _box.SelectionStart, _box.SelectionLength) is not { } c) return false;
        Make(c);
        return true;
    }

    internal bool TakesKey(Keys key) { var m = new Message(); return ProcessCmdKey(ref m, key); }      // (for tests)

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_drag != null) { if (keyData == Keys.Escape) CancelItemDrag(); return true; }      // (nothing changes the text under a dragged item)
        StopGlide();
        if (SwitchKey(keyData)) return true;
        if (ZoomKey(keyData)) return true;
        if (LevelKey(keyData)) return true;
        if (Finding) return FindKey(keyData) || base.ProcessCmdKey(ref msg, keyData);
        if (SuggestKey(keyData)) return true;
        if (keyData == Keys.Escape && ClearFilter()) return true;
        if (!Edits) return Read(keyData) is { } done ? done || base.ProcessCmdKey(ref msg, keyData) : false;
        _wentLeft = keyData == Keys.Left;
        _keyed = true;
        if (keyData == Keys.Down && MenuByDown() || keyData == (Keys.Control | Keys.OemPeriod) && MenuByKey() || keyData == (Keys.Control | Keys.Down) && MenuByCtrlDown()) return true;
        if (FoldKey(keyData) || FilterKey(keyData)) return true;
        if (keyData == (Keys.Control | Keys.Down) && ToNextItem()) return true;
        // in Markdown the keys mean rows, cells and items first (MarkdownKeys)
        if (_markdown && Writable && MarkdownKeys.TryPress(_box.Text, _box.SelectionStart, _box.SelectionLength, keyData, AltGr, out var change))
        {
            if (change is { } made) { if (TextFile.IsPlain(_path) && TextConvert.AddsTable(_box.Text, After(made))) _ = Convert(made); else Make(made); }
            return true;
        }
        switch (keyData)
        {
            case Keys.Back or Keys.Delete or Keys.Enter or (Keys.Control | Keys.Enter) when ClearCells(): return true;
            case Keys.Shift | Keys.Enter when Writable: Insert("\n"); return true;      // (plain text: a line end like any other)
            case Keys.Escape: EndEditing(); return true;
            case Keys.Control | Keys.S: _ = Save(); return true;
            case Keys.Control | Keys.F: OpenFind(false); return true;
            case Keys.Control | Keys.H: OpenFind(true); return true;
            case Keys.F3 or (Keys.Shift | Keys.F3): FindNext(keyData != Keys.F3); return true;
            case Keys.Control | Keys.Shift | Keys.Z: Discard(); return true;
            case Keys.Control | Keys.C: case Keys.Control | Keys.Insert: Copy(); return true;
            case Keys.Control | Keys.Shift | Keys.C: Copy(asSource: true); return true;
            case Keys.Control | Keys.X: case Keys.Shift | Keys.Delete when _box.SelectionLength > 0: Cut(); return true;
            case Keys.Control | Keys.V: case Keys.Shift | Keys.Insert: Paste(); return true;
            case Keys.Control | Keys.Z or (Keys.Alt | Keys.Back) when _markdown: UndoRedo(_box.Undo); return true;
            case Keys.Control | Keys.Y when _markdown: UndoRedo(_box.Redo); return true;
        }
        if (EmojiMarks.Of(keyData) is var mark and >= 0) { PutEmoji(mark); return true; }
        foreach (var f in Formats)
            if (f.Keys == keyData && !((keyData & Keys.Alt) != 0 && AltGr)) { _ = Format(f.Cmd); return true; }
        switch (keyData)      // the box's own keys for a look of the text: the look is the file's
        {
            case Keys.Control | Keys.U: case Keys.Control | Keys.L: case Keys.Control | Keys.R: case Keys.Control | Keys.J: case Keys.Control | Keys.D5:
            case Keys.Control | Keys.Shift | Keys.L: case Keys.Control | Keys.Shift | Keys.A: case Keys.Control | Keys.Shift | Keys.V: return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // Ctrl+Down onto a list item: to where its words begin, behind the bullet or the emoji that stands for one (the box would stop before them).
    private bool ToNextItem()
    {
        if (!_markdown || _box.SelectionLength > 0) return false;
        var lines = Lines();
        int n = LineAt(lines, _box.SelectionStart) + 1;
        while (n < lines.Count && Hidden(n)) n++;
        if (n >= lines.Count || !lines[n].IsItem) return false;
        _box.Select(lines[n].Start + MarkdownLayout.WordsAt(lines[n]), 0);
        _box.BringInSight(far: false);
        return true;
    }

    private bool InTable() => Lines() is var lines && lines.Count > 0 && lines[LineAt(lines, _box.SelectionStart)] is { InTable: true };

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
        try { change(); }
        finally { _undoing = false; }
        Restyle(true);
    }

    // Undo and redo. The box leaves what came back selected: the cursor stays at its words instead (MarkdownEdit.CursorAfter), and nothing of it is seen on the way.
    private void UndoRedo(Action step)
    {
        var old = _box.Text;
        int at = _box.SelectionStart + _box.SelectionLength;
        AtOnce(() => AsItWas(() =>
        {
            step();
            if (_box.Text is var now && now != old) _box.Select(MarkdownEdit.CursorAfter(old, now, at), 0);
        }), Anew.Rows, Keep.Scroll);
        _box.BringInSight();
    }

    // After typing in a table its columns are lined up again (once the box is done with the key).
    private void LineUp()
    {
        if (!Writable || !_markdown || _box.SelectionLength > 0) return;
        if (MarkdownTable.Align(_box.Text, _box.SelectionStart) is { } c) Make(c);
    }

    private void ShowMenu(Point screen)
    {
        Point? click = null;
        if (screen.X == -1 && screen.Y == -1) screen = _box.PointToScreen(_box.GetPositionFromCharIndex(_box.SelectionStart));      // (the Menu key)
        else
        {
            // a right click beside the selection moves the cursor there first
            click = _box.PointToClient(screen);
            int at = _box.GetCharIndexFromPosition(click.Value);
            if (at < _box.SelectionStart || at > _box.SelectionStart + _box.SelectionLength) _box.Select(at, 0);
        }
        _box.Focus();
        using var m = new NativeMenu();
        if (!AddSpelling(m, click)) { AddLink(m, click); AddEditing(m); }
        m.Show(FindForm()?.Handle ?? Handle, screen);
    }

    // Formatting is not here: the bar over a selection and the keys have it.
    private void AddEditing(NativeMenu m)
    {
        bool some = _box.SelectionLength > 0;
        if (!Edits && CanEdit) { m.Add("Edit\tF2", () => BeginEdit()); m.AddSeparator(); }
        m.Add("Cut\tCtrl+X", Cut, some && Writable);
        m.Add(_markdown ? "Copy formatted\tCtrl+C" : "Copy\tCtrl+C", () => Copy(), some);
        if (_markdown) m.Add("Copy as Markdown\tCtrl+Shift+C", () => Copy(asSource: true), some);
        m.Add("Paste\tCtrl+V", Paste, Writable);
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
        AddFolding(m);
        m.AddSeparator();
        m.Add("Find\tCtrl+F", () => OpenFind(false));
        if (Writable) m.Add("Replace\tCtrl+H", () => OpenFind(true));
        m.Add("Select all\tCtrl+A", _box.SelectAll);
        if (Writable) m.Add("Check spelling", SwitchSpelling, isChecked: CheckSpelling);
        m.Add("Save as PDF…", () => _ = SavePdf(), CanSavePdf && !_savingPdf);
        if (CanDiscard) m.Add("Discard changes\tCtrl+Shift+Z", Discard);
    }
}
