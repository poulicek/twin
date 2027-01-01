namespace Twin;

// F1: keyboard shortcuts in aligned columns (key | what it does), grouped in sections. Painted by hand, laid out from the real DPI.
internal sealed class HelpDialog : ThemedForm
{
    internal sealed record Sec(string Title, (string Keys, string What)[] Rows);

    internal static readonly Sec[][] Columns =
    {
        new[]
        {
            new Sec("Navigation", new[]
            {
                (Commands.Key(Cmd.SwitchPanel), "Switch panel"),
                ("Enter", "Open"),
                ("Backspace · Ctrl+PgUp", "Up one folder"),
                ("Ctrl+PgDn", "Enter the folder"),
                ("Ctrl+\\", "Root of the drive"),
                ("Alt+← · Alt+→", "History back / forward"),
                (Commands.Key(Cmd.History), "Recent folders"),
                (Commands.JumpKey(Jump.OtherFolder), "Same folder as the other panel"),
                (Commands.JumpKey(Jump.Home), "Home folder"),
                (Commands.Key(Cmd.OpenInOther), "Open this folder in the other panel"),
                (Commands.AllKeys(Cmd.ChangeDir), "Address bar: path, or text to search"),
                ("Shift+A … Z", "Go to drive"),
                ($"{Commands.Key(Cmd.PlacesLeft)} · {Commands.Key(Cmd.PlacesRight)} · {Commands.Key(Cmd.Places)}", "Places menu"),
                (Commands.JumpKey(Jump.HotGo), "Preset folders (Ctrl+Alt+Shift+n sets one)"),
                (Commands.JumpKey(Jump.Favorite), "Favorite folders"),
                (Commands.Key(Cmd.Favorites), "All favorites as a folder (rename, delete, paste)"),
                (Commands.Key(Cmd.ToggleFavorite), "Selection to favorites / out"),
            }),
            new Sec("Tools", new[]
            {
                (Commands.Key(Cmd.Search), "Search names or contents (a;b = a or b)"),
                (Commands.Key(Cmd.Refresh), "Refresh"),
                (Commands.Key(Cmd.Filter), "Filter"),
                (Commands.Key(Cmd.Compare), "Compare folders"),
                ($"{Commands.Key(Cmd.Compress)} · {Commands.Key(Cmd.Extract)}", "Compress to ZIP · extract ZIP, 7z, RAR"),
                (Commands.Key(Cmd.DirSizes), "Folder sizes"),
                ("Ctrl+T", "Link target"),
                (Commands.Key(Cmd.DriveInfo), "Drive info"),
                (Commands.JumpKey(Jump.Terminal), "Terminal here"),
                (Commands.Key(Cmd.OpenInExplorer), "Open in File Explorer"),
                (Commands.Key(Cmd.Update), "Check for updates"),
            }),
        },
        new[]
        {
            new Sec("Selecting", new[]
            {
                ("Insert · Space", "Select (Space on a folder: its size)"),
                ("Num + · Num − · Num *", "Select · deselect · invert"),
                ("Shift+Num + · −", "Same extension"),
                ("Ctrl+A · Ctrl+Shift+A", "Select all · none"),
                ("Ctrl+W", "Restore selection"),
                (Commands.Key(Cmd.MarkCopies), "Duplicate files: all copies but the oldest"),
                ("Shift+arrows", "Select while moving"),
                ("Type a name", "Quick search (Backspace edits it)"),
            }),
            new Sec("Files", new[]
            {
                (Commands.AllKeys(Cmd.Rename), "Rename, also several marked items at once"),
                ("", "Variables [Name] [C] [D]…, recent names offered"),
                (Commands.Key(Cmd.New), "New folder / file / ZIP of the selection"),
                ("", "Variables [F]…; Shift+Del forgets a name"),
                (Commands.Key(Cmd.NewFile), "New file"),
                (Commands.Key(Cmd.NewPad), "New text in Twinpad, a window of its own"),
                (Commands.Text(TextEditor.PopKey), "In Twinpad: the text back in Twin"),
                ("Ctrl+T", "In Twinpad: as a sticky note, and back"),
                (Commands.Key(Cmd.Edit), "Edit (a text shown by F3: there)"),
                (Commands.Key(Cmd.Copy), "Copy to a folder and name below the other panel"),
                (Commands.Key(Cmd.Move), "Move (the same)"),
                ("", "On “..”: the files a filter finds, e.g. media"),
                ("F4", "There: hides and shows the list of suggestions"),
                (Commands.Key(Cmd.Import), "Import photos and videos: card, camera, phone"),
                (Commands.AllKeys(Cmd.Delete), "Recycle"),
                (Commands.Key(Cmd.DeleteForever), "Delete permanently"),
                ($"{Commands.Key(Cmd.ClipCopy)} · {Commands.Letter(Cmd.Cut)} · {Commands.Letter(Cmd.Paste)}", "Clipboard (paste in place makes a copy)"),
                ($"{Commands.Key(Cmd.CopyPath)} · {Commands.Key(Cmd.CopyName)}", "Copy full name · name"),
                (Commands.Key(Cmd.Share), "Share"),
                (Commands.Key(Cmd.Reveal), "Show the item in File Explorer"),
                (Commands.Key(Cmd.Properties), "Properties"),
            }),
        },
        new[]
        {
            new Sec("The view (F3)", new[]
            {
                (Commands.Key(Cmd.View), "Show the item over the other panel; again closes"),
                ("", "A thumbnail or text, else a button to open it"),
                ("Arrows", "The next item"),
                ("Tab · click", "To the view and back"),
                ("F2", "Edit the text and back"),
                ("", "Editing: the name above it is its title"),
                ("Ctrl+F2 · Ctrl+F3", "Edit · view, tiles enlarged; again ends"),
                ("", "On “..”: the folder's pictures and videos"),
                ("Double-click divider", "Equal widths, enlarged and back"),
                ("Ctrl + wheel", "Zoom"),
                ("Ctrl+0 · Ctrl++ · Ctrl+−", "Back to 100% · larger · smaller"),
                ("Ctrl+1 … 9", "Editing: emoji (in place of a bullet)"),
                ("Ctrl+Alt+1 … 3", "Editing Markdown: headings"),
                ("Alt+Shift+1 … 9 · 0", "Lists: that many levels · all"),
                ("Ctrl + click", "Editing: open the link (reading: a click)"),
                ("Esc", "Back · close"),
            }),
            new Sec("View", new[]
            {
                ("Ctrl+F4 … F6", "Sort by ext · date · size"),
                (Commands.Key(Cmd.TogglePanels), "One / two panels"),
                (Commands.Key(Cmd.SwapPanels), "Swap panels"),
                (Commands.Key(Cmd.Hidden), "Hidden files"),
                (Commands.Key(Cmd.KeyBar), "Show / hide the key bar"),
                (Commands.Key(Cmd.Previews), "Thumbnail previews on / off"),
                (Commands.Key(Cmd.Theme), "Theme: as Windows · dark · light"),
                ("View button", "Tiles of pictures and videos"),
                ("", "Tiles: Ctrl + wheel size · Backspace back"),
                ("Hold Ctrl", "Shortcut card: arrows pick, release runs"),
                ("Right-click", "Quick menu"),
                ("Shift+right-click · Shift+F10", "Full Explorer menu"),
            }),
        },
    };

    private readonly RoundButton _ok = new() { Text = "OK", Primary = true, DialogResult = DialogResult.OK };
    private Font _f = null!, _keys = null!, _title = null!;
    private int[] _colW = Array.Empty<int>(), _keyW = Array.Empty<int>();

    public HelpDialog()
    {
        var v = typeof(HelpDialog).Assembly.GetName().Version;
        Text = $"Keyboard shortcuts  ·  Twin {v?.Major}.{v?.Minor}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Controls.Add(_ok); AcceptButton = _ok; CancelButton = _ok;
        ApplyLayout();
    }

    private float _s = 1;      // the display's scale, smaller when the whole table would not fit the screen
    private int Z(int px) => (int)Math.Round(px * _s);
    private int RowH => Z(22);

    private void ApplyLayout()
    {
        if (_ok == null) return;
        var wa = Screen.FromControl(this).WorkingArea;
        var room = new Size(wa.Width - Px(40), wa.Height - Px(60));
        _s = DeviceDpi / 96f;
        var want = Measure();
        // (text does not shrink exactly in step: asked again until it fits)
        for (int i = 0; i < 4 && (want.Width > room.Width || want.Height > room.Height); i++)
        {
            _s = Fit(_s, want, room);
            want = Measure();
        }
        want = new(Math.Min(want.Width, room.Width), Math.Min(want.Height, room.Height));
        _ok.SetBounds(want.Width - Z(24) - Z(84), want.Height - Z(24) - Z(28) + Z(2), Z(84), Z(28));
        if (ClientSize != want) ClientSize = want;
    }

    // The scale at which a table of this size fits the room.
    internal static float Fit(float scale, Size needed, Size room) => scale * Math.Min(1f, Math.Min((float)room.Width / needed.Width, (float)room.Height / needed.Height)) * 0.99f;

    // The fonts and columns at the scale, and the size the whole table takes.
    private Size Measure()
    {
        _f = Ui.Font(13f * _s); _keys = Ui.Font(12.5f * _s, FontStyle.Bold); _title = Ui.Font(13f * _s, FontStyle.Bold);
        const TextFormatFlags m = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        _colW = new int[Columns.Length]; _keyW = new int[Columns.Length];
        for (int c = 0; c < Columns.Length; c++)
        {
            int kw = 0, dw = 0;
            foreach (var sec in Columns[c]) foreach (var (k, d) in sec.Rows)
            {
                kw = Math.Max(kw, TextRenderer.MeasureText(k, _keys, Size.Empty, m).Width);
                dw = Math.Max(dw, TextRenderer.MeasureText(d, _f, Size.Empty, m).Width);
            }
            _keyW[c] = kw; _colW[c] = kw + Z(14) + dw;
        }
        int rows = Columns.Max(col => col.Sum(sec => sec.Rows.Length + 2));
        return new(2 * Z(24) + _colW.Sum() + Z(32) * (Columns.Length - 1), Z(24) + rows * RowH + Z(14) + Z(28) + Z(24));
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); ApplyLayout(); }
    protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); if (IsHandleCreated) BeginInvoke(ApplyLayout); }
    protected override void OnLoad(EventArgs e) { base.OnLoad(e); ApplyLayout(); if (Owner != null) CenterToParent(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics; var p = Theme.P;
        const TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        int pad = Z(24), gap = Z(32), x = pad;
        for (int c = 0; c < Columns.Length; c++)
        {
            int y = pad;
            foreach (var sec in Columns[c])
            {
                TextRenderer.DrawText(g, sec.Title, _title, new Rectangle(x, y, _colW[c], RowH), p.HeaderText, f);
                y += RowH;
                Gfx.Line(g, p.Stroke, x, y - Z(2), x + _colW[c], y - Z(2));
                foreach (var (k, d) in sec.Rows)
                {
                    TextRenderer.DrawText(g, k, _keys, new Rectangle(x, y, _keyW[c] + Z(4), RowH), p.AccentText, f);
                    int dx = x + _keyW[c] + Z(14);
                    TextRenderer.DrawText(g, d, _f, new Rectangle(dx, y, Math.Max(0, x + _colW[c] - dx), RowH), p.Text, f);
                    y += RowH;
                }
                y += RowH;
            }
            x += _colW[c] + gap;
        }
    }
}
