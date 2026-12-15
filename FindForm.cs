using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Twin;

// Find files (Alt+F7 / Ctrl+F). Modeless, so it stays open next to the panels:
//   Space on a result = select that file in the active panel (the panel goes to its folder) and mark it here, then step down;
//   Enter / double-click = go to the file in the panel and close.
// Searching runs on a pool thread; hits are queued and shown by a 120 ms timer into a virtual, owner-drawn list.
internal sealed class FindForm : ThemedForm
{
    private sealed class Hit { public Entry E = null!; public string Dir = "", Full = ""; public bool Marked; }

    private readonly FieldBox _name = new(), _text = new();
    private string _lookIn = "";
    private readonly Label _look = new() { AutoSize = false, TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true };
    private readonly ModernCheck _sub = new() { Text = "Subfolders", Checked = true };
    private readonly ModernCheck _case = new() { Text = "Match case" };
    private readonly RoundButton _go = new() { Text = "Find", Primary = true };
    private readonly ListView _list = new BufferedList() { View = View.Details, VirtualMode = true, OwnerDraw = true, FullRowSelect = true, HideSelection = false, MultiSelect = false, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable };
    private readonly Label _status = new() { AutoSize = false };
    private readonly Label[] _labels = { new() { Text = "Search for", AutoSize = true }, new() { Text = "Containing text", AutoSize = true } };
    private readonly List<Hit> _hits = new();
    private readonly ConcurrentQueue<Hit> _queue = new();
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 120 };
    private CancellationTokenSource? _cts;
    private bool _running, _colsScaled;
    private readonly Action<string, bool> _locate;
    private readonly Action<string> _goTo;
    private Font _small = null!;

    public FindForm(string startDir, Action<string, bool> locate, Action<string> goTo, Icon? icon)
    {
        _locate = locate; _goTo = goTo;
        Text = "Find files";
        if (icon != null) Icon = icon;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(Px(820), Px(560));
        ShowInTaskbar = false;

        _name.Text = "*"; SetLookIn(startDir);
        foreach (var l in _labels) Controls.Add(l);
        Controls.AddRange(new Control[] { _name, _text, _look, _sub, _case, _go, _list, _status });
        AcceptButton = _go;

        _go.Click += (_, _) => { if (_running) Stop(); else Start(); };
        _list.BackColor = Theme.P.Back; _list.ForeColor = Theme.P.Text;
        _list.Columns.Add("Name", 230); _list.Columns.Add("Folder", 300); _list.Columns.Add("Size", 90); _list.Columns.Add("Modified", 140);
        _list.RetrieveVirtualItem += (_, e) =>
        {
            var h = _hits[e.ItemIndex];
            e.Item = new ListViewItem(new[] { h.E.Name, h.Dir, h.E.IsDir ? "" : h.E.Size.ToString("N0"), h.E.Time.ToString("d MMM yyyy HH:mm") });
        };
        _list.DrawColumnHeader += DrawHeader;
        _list.DrawSubItem += DrawCell;
        _list.MouseDoubleClick += (_, _) => GoCurrent();
        _list.Resize += (_, _) => FitColumns();
        _status.Text = "Space on a result selects it in the panel · Enter goes to it and closes";
        _tick.Tick += (_, _) => Drain();
        FormClosed += (_, _) => { Stop(); _tick.Dispose(); };
    }

    protected override void OnTheme()
    {
        base.OnTheme();
        _list.BackColor = Theme.P.Back; _list.ForeColor = Theme.P.Text;
        if (IsHandleCreated) SetWindowTheme(_list.Handle, Theme.Dark ? "DarkMode_Explorer" : "Explorer", null);
        _list.Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_go == null || _labels == null) return;
        int w = ClientSize.Width, h = ClientSize.Height, m = Px(16), fx = Px(124);
        _small = Ui.Font(12f * DeviceDpi / 96f);
        int rowH = _name.FitHeight, gap = Px(8), bw = Px(84);
        int y1 = Px(14), y2 = y1 + rowH + gap, y3 = y2 + rowH + Px(10);
        int[] ys = { y1, y2 };
        for (int i = 0; i < 2; i++)
        {
            _labels[i].ForeColor = Theme.P.HeaderText; _labels[i].BackColor = BackColor;
            _labels[i].Location = new Point(m, ys[i] + (rowH - _labels[i].Height) / 2);
        }
        // row 1: name + Find button, row 2: text, row 3: options and the folder being searched
        _go.SetBounds(w - m - bw, y1 + (rowH - Px(28)) / 2, bw, Px(28));
        _name.SetBounds(fx, y1, w - m - fx - bw - gap, rowH);
        _text.SetBounds(fx, y2, w - m - fx, rowH);
        _case.Font = Font; _sub.Font = Font;
        var ss = _sub.Measure(); var cs = _case.Measure();
        _sub.SetBounds(fx, y3, ss.Width, ss.Height);
        _case.SetBounds(_sub.Right + Px(18), y3, cs.Width, cs.Height);
        _look.Font = _small; _look.ForeColor = Theme.P.Dim; _look.BackColor = BackColor;
        int lx = _case.Right + Px(16);
        _look.SetBounds(lx, y3, Math.Max(Px(40), w - m - lx), Math.Max(ss.Height, cs.Height));
        int ly = y3 + Math.Max(ss.Height, cs.Height) + Px(10);
        _list.SetBounds(m, ly, w - 2 * m, Math.Max(Px(60), h - ly - Px(34)));
        _status.Font = _small; _status.ForeColor = Theme.P.Dim; _status.BackColor = BackColor;
        _status.SetBounds(m, h - Px(28), w - 2 * m, Px(20));
        FitColumns();
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); MinimumSize = new Size(Px(640), Px(420)); }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (Owner is { } o)
        {
            // centre over the main window (CenterParent is ignored for a modeless owned form here)
            var b = o.WindowState == FormWindowState.Minimized ? o.RestoreBounds : o.Bounds;
            var wa = Screen.FromRectangle(b).WorkingArea;
            int x = Math.Clamp(b.X + (b.Width - Width) / 2, wa.Left, Math.Max(wa.Left, wa.Right - Width));
            int y = Math.Clamp(b.Y + (b.Height - Height) / 2, wa.Top, Math.Max(wa.Top, wa.Bottom - Height));
            StartPosition = FormStartPosition.Manual;
            Location = new Point(x, y);
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        foreach (ColumnHeader c in _list.Columns) c.Width = c.Width * e.DeviceDpiNew / Math.Max(1, e.DeviceDpiOld);
        base.OnDpiChanged(e);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (!_colsScaled) { foreach (ColumnHeader c in _list.Columns) c.Width = (int)(c.Width * DeviceDpi / 96f); _colsScaled = true; }
        SetWindowTheme(_list.Handle, Theme.Dark ? "DarkMode_Explorer" : "Explorer", null);
        FitColumns();
        _name.Input.Focus(); _name.Input.SelectAll();
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(IntPtr h, string app, string? ids);

    public void SetLookIn(string dir) { _lookIn = dir; _look.Text = dir.Length == 0 ? "Searching all drives" : "in " + dir; }

    // Diagnostics (--shot ... --find <mask>): run a search, mark the first two results as Space would, draw to a PNG.
    public void RunForTest(string mask, string png)
    {
        _name.Text = mask;
        Start();
        var t = new System.Windows.Forms.Timer { Interval = 2500 };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (_hits.Count > 1) { SelectIndex(0); MarkCurrent(); MarkCurrent(); SelectIndex(0); }
            using var bmp = new Bitmap(ClientSize.Width, ClientSize.Height);
            DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
            bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        };
        t.Start();
    }

    private void FitColumns()
    {
        if (_list.Columns.Count < 4) return;
        int others = _list.Columns[0].Width + _list.Columns[2].Width + _list.Columns[3].Width;
        _list.Columns[1].Width = Math.Max(Px(120), _list.ClientSize.Width - others);
    }

    // ---- drawing ------------------------------------------------------------------------------------------------
    private void DrawHeader(object? s, DrawListViewColumnHeaderEventArgs e)
    {
        var p = Theme.P;
        using (var b = new SolidBrush(p.Back)) e.Graphics.FillRectangle(b, e.Bounds);
        Gfx.Line(e.Graphics, p.Stroke, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        var r = Rectangle.Inflate(e.Bounds, -Px(8), 0);
        TextRenderer.DrawText(e.Graphics, e.Header!.Text, _small ?? Font, r, p.HeaderText, Gfx.Cell | (e.ColumnIndex == 2 ? TextFormatFlags.Right : TextFormatFlags.Left));
    }

    private void DrawCell(object? s, DrawListViewSubItemEventArgs e)
    {
        var p = Theme.P;
        var h = _hits[e.ItemIndex];
        bool cur = e.Item!.Selected;
        using (var b = new SolidBrush(p.Back)) e.Graphics.FillRectangle(b, e.Bounds);
        if (cur)
        {
            // one highlight bar across the row (each cell paints its slice, inset 1 px top and bottom)
            using var b = new SolidBrush(p.CursorOn);
            e.Graphics.FillRectangle(b, e.Bounds.X, e.Bounds.Y + 1, e.Bounds.Width, e.Bounds.Height - 2);
        }
        var fg = h.Marked ? p.SelText : (e.ColumnIndex == 0 ? p.Text : p.Dim);
        var r = e.Bounds; r.X += Px(8); r.Width -= Px(14);
        if (e.ColumnIndex == 0)
        {
            int ic = Px(16);
            var bmp = ShellIcons.Get(h.E, h.Full);
            if (bmp != null) e.Graphics.DrawImage(bmp, new Rectangle(r.X, r.Y + (r.Height - ic) / 2, ic, ic));
            r.X += ic + Px(8); r.Width -= ic + Px(8);
        }
        var fl = Gfx.Cell | (e.ColumnIndex == 2 ? TextFormatFlags.Right : e.ColumnIndex == 1 ? TextFormatFlags.PathEllipsis : TextFormatFlags.Left);
        TextRenderer.DrawText(e.Graphics, e.SubItem!.Text, e.ColumnIndex == 0 ? Font : (_small ?? Font), r, fg, fl);
    }

    // ---- results actions ----------------------------------------------------------------------------------------
    private int CurrentIndex => _list.SelectedIndices.Count > 0 ? _list.SelectedIndices[0] : -1;

    private void SelectIndex(int i)
    {
        if (i < 0 || i >= _hits.Count) return;
        _list.SelectedIndices.Clear();
        _list.SelectedIndices.Add(i);
        _list.EnsureVisible(i);
        _list.FocusedItem = _list.Items[i];
    }

    private void MarkCurrent()
    {
        int i = CurrentIndex;
        if (i < 0) return;
        var h = _hits[i];
        h.Marked = !h.Marked;
        _locate(h.Full, h.Marked);
        _list.RedrawItems(i, i, false);
        SelectIndex(i + 1);
    }

    private void GoCurrent()
    {
        int i = CurrentIndex;
        if (i < 0) return;
        _goTo(_hits[i].Full);
        Close();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (ActiveControl == _list)
        {
            if (keyData == Keys.Space) { MarkCurrent(); return true; }
            if (keyData == Keys.Enter) { GoCurrent(); return true; }
        }
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ---- search -------------------------------------------------------------------------------------------------
    private static Regex BuildMask(string mask)
    {
        var parts = mask.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(m =>
        {
            if (m.IndexOfAny(new[] { '*', '?' }) < 0) m = "*" + m + "*";
            return "^" + Regex.Escape(m).Replace("\\*", ".*").Replace("\\?", ".") + "$";
        }).ToList();
        if (parts.Count == 0) parts.Add("^.*$");
        return new Regex(string.Join("|", parts), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
    }

    private void Start()
    {
        var r = Places.Resolve(_lookIn, "");
        if (r == null || (r.Value.Dir.Length > 0 && !Directory.Exists(r.Value.Dir))) { _status.Text = "Look-in folder not found"; return; }
        var roots = r.Value.Dir.Length > 0
            ? new List<string> { r.Value.Dir }
            : DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.Name).ToList();
        var rx = BuildMask(_name.Text);
        string text = _text.Text; bool cs = _case.Checked, sub = _sub.Checked;

        _hits.Clear(); _list.VirtualListSize = 0; _list.SelectedIndices.Clear();
        while (_queue.TryDequeue(out _)) { }
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _running = true; _go.Text = "Stop"; _status.Text = "Searching…";
        _tick.Start();
        Task.Run(() =>
        {
            try { foreach (var root in roots) SearchRoot(root, rx, text, cs, sub, ct); }
            catch (OperationCanceledException) { }
            catch { }
        }, ct).ContinueWith(_ => { if (IsHandleCreated && !IsDisposed) BeginInvoke(Done); });
    }

    private void Stop() { _cts?.Cancel(); }

    private void SearchRoot(string root, Regex rx, string text, bool cs, bool sub, CancellationToken ct)
    {
        var opt = new EnumerationOptions { RecurseSubdirectories = sub, IgnoreInaccessible = true, AttributesToSkip = 0, ReturnSpecialDirectories = false };
        var en = new FileSystemEnumerable<Hit>(root, static (ref FileSystemEntry fe) => Make(ref fe), opt)
        {
            ShouldIncludePredicate = (ref FileSystemEntry fe) => rx.IsMatch(fe.FileName) && (text.Length == 0 || !fe.IsDirectory),
            // do not follow symlinks / junctions (AppData\Local\Application Data loops); cloud placeholders are not links
            ShouldRecursePredicate = (ref FileSystemEntry fe) => (fe.Attributes & FileAttributes.ReparsePoint) == 0 || IsRealDir(fe.ToFullPath()),
        };
        foreach (var h in en)
        {
            ct.ThrowIfCancellationRequested();
            if (text.Length > 0 && !FileContains(h.Full, text, cs, ct)) continue;
            _queue.Enqueue(h);
        }
    }

    private static bool IsRealDir(string path)
    {
        try { return new DirectoryInfo(path).LinkTarget == null; } catch { return false; }
    }

    private static Hit Make(ref FileSystemEntry fe)
    {
        var name = fe.FileName.ToString();
        bool dir = fe.IsDirectory;
        var e = new Entry { Name = name, IsDir = dir, Time = fe.LastWriteTimeUtc.LocalDateTime, Size = dir ? -1 : fe.Length, Stem = name };
        if (!dir) { int i = name.LastIndexOf('.'); if (i > 0 && i < name.Length - 1) { e.Stem = name[..i]; e.Ext = name[(i + 1)..]; } }
        return new Hit { E = e, Dir = fe.Directory.ToString(), Full = fe.ToFullPath() };
    }

    private static bool FileContains(string path, string needle, bool cs, CancellationToken ct)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
            if (fs.Length == 0 || fs.Length > 256L * 1024 * 1024) return false;
            using var sr = new StreamReader(fs, Encoding.UTF8, true, 64 * 1024);
            var cmp = cs ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            const int Block = 65536;
            var buf = new char[Block + needle.Length];
            int keep = 0;
            while (true)
            {
                int n = sr.Read(buf, keep, Block);
                if (n <= 0) return false;
                int len = keep + n;
                if (new ReadOnlySpan<char>(buf, 0, len).IndexOf(needle, cmp) >= 0) return true;
                keep = Math.Min(needle.Length - 1, len);
                Array.Copy(buf, len - keep, buf, 0, keep);
                ct.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { return false; }
    }

    private void Drain()
    {
        int added = 0;
        while (added < 2000 && _queue.TryDequeue(out var h)) { _hits.Add(h); added++; }
        if (added > 0)
        {
            _list.VirtualListSize = _hits.Count;
            if (_list.SelectedIndices.Count == 0 && _hits.Count > 0) SelectIndex(0);
        }
        if (_running) _status.Text = $"Searching… {_hits.Count} found";
    }

    private void Done()
    {
        bool cancelled = _cts?.IsCancellationRequested == true;
        _tick.Stop();
        Drain();
        while (_queue.Count > 0) Drain();
        _running = false; _go.Text = "Find";
        _status.Text = (cancelled ? "Stopped · " : "") + $"{_hits.Count} found" + (_hits.Count > 0 ? " · Space selects in the panel, Enter goes to it" : "");
        if (_hits.Count > 0 && (ActiveControl == _go || ActiveControl == null)) { _list.Focus(); SelectIndex(Math.Max(0, CurrentIndex)); }
    }
}

// ListView that paints without flicker (double buffered, no background erase) so moving the selection or hovering does not flash.
internal sealed class BufferedList : ListView
{
    public BufferedList() { DoubleBuffered = true; }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SendMessage(Handle, 0x1036, (IntPtr)0x10000, (IntPtr)0x10000);        // LVM_SETEXTENDEDLISTVIEWSTYLE, LVS_EX_DOUBLEBUFFER
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x14) { m.Result = (IntPtr)1; return; }                  // WM_ERASEBKGND
        base.WndProc(ref m);
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
}
