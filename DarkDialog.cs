namespace Twin;

// Themed dialogs: a one-line prompt, a confirmation and an info box. Laid out by hand from the real DPI.
internal sealed class DarkDialog : ThemedForm
{
    private readonly Label _label = new() { AutoSize = false, UseMnemonic = false };
    private readonly FieldBox? _box, _box2;      // _box2: a second field (Client)
    private readonly Label? _cap1, _cap2;         // what the fields are for, above them
    private readonly RoundButton _ok = new() { Primary = true };
    private readonly RoundButton? _cancel, _other;      // _other: a second answer between the two
    private readonly int _wDesign;

    private DarkDialog(string title, string message, string? input, string ok, bool danger, bool cancel, int width = 460, string? other = null, string no = "Cancel", string? cap1 = null, string? cap2 = null, string? input2 = null)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        _wDesign = width;
        _label.Text = message;
        Controls.Add(_label);
        if (input != null) { _box = new FieldBox { Text = input }; Controls.Add(_box); }
        if (cap1 != null) { _cap1 = new Label { AutoSize = false, UseMnemonic = false, Text = cap1 }; Controls.Add(_cap1); }
        if (input2 != null) { _box2 = new FieldBox { Text = input2 }; Controls.Add(_box2); _cap2 = new Label { AutoSize = false, UseMnemonic = false, Text = cap2 ?? "" }; Controls.Add(_cap2); }
        _ok.Text = ok; _ok.Danger = danger; _ok.DialogResult = DialogResult.OK;
        Controls.Add(_ok); AcceptButton = _ok;
        if (other != null) { _other = new RoundButton { Text = other, DialogResult = DialogResult.Ignore }; Controls.Add(_other); }
        if (cancel)
        {
            _cancel = new RoundButton { Text = no, DialogResult = DialogResult.Cancel };
            Controls.Add(_cancel); CancelButton = _cancel;
        }
        ApplyLayout();
    }

    protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); ApplyLayout(); }

    // Moving to a monitor with another DPI: WinForms resizes the window to the scaled old size AFTER OnDpiChanged, which can leave the
    // client area shorter than the content (bottom of the buttons cropped). Re-fit after every resize and once more after the DPI change.
    protected override void OnResize(EventArgs e) { base.OnResize(e); ApplyLayout(); }
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (IsHandleCreated) BeginInvoke(ApplyLayout);
    }

    protected override void OnTheme() { base.OnTheme(); if (IsHandleCreated) ApplyLayout(); }      // (the text has colours of its own)

    private void ApplyLayout()
    {
        if (_ok == null) return;
        int w = Px(_wDesign), pad = Px(20), tw = w - 2 * pad;
        _label.Font = Font;
        _label.ForeColor = Theme.P.Text; _label.BackColor = BackColor;
        var sz = TextRenderer.MeasureText(_label.Text, _label.Font, new Size(tw, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        _label.SetBounds(pad, pad, tw, sz.Height + Px(4));
        int y = _label.Bottom + Px(12);
        if (_box != null)
        {
            y = Field(_cap1, _box, pad, tw, y, _box2 == null ? 18 : 10);
            if (_box2 != null) y = Field(_cap2, _box2, pad, tw, y, 18);
        }
        else y += Px(6);
        int bh = Px(28), gap = Px(8), right = w - pad;
        foreach (var b in new[] { _cancel, _other, _ok })      // from the right; a long answer gets a wider button
        {
            if (b == null) continue;
            int bw = Math.Max(Px(84), TextRenderer.MeasureText(b.Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width + Px(24));
            b.SetBounds(right - bw, y, bw, bh); right -= bw + gap;
        }
        var want = new Size(w, y + bh + pad + Px(2));
        if (ClientSize != want) ClientSize = want;
    }

    // a field with its caption above it; returns where the next thing starts
    private int Field(Label? caption, FieldBox box, int pad, int tw, int y, int after)
    {
        if (caption != null)
        {
            caption.Font = Font; caption.ForeColor = Theme.P.Text; caption.BackColor = BackColor;
            int h = TextRenderer.MeasureText(caption.Text, caption.Font, new Size(tw, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Height;
            caption.SetBounds(pad, y, tw, h + Px(2)); y = caption.Bottom + Px(4);
        }
        box.Font = Font;
        box.SetBounds(pad, y, tw, box.FitHeight);
        return box.Bottom + Px(after);
    }

    protected override void OnLoad(EventArgs e) { base.OnLoad(e); ApplyLayout(); if (Owner != null || Parent != null) CenterToParent(); }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_box != null) _box.Input.Focus();
    }

    // Prompt with the first selLen characters selected (-1 = all).
    public static string? Prompt(IWin32Window owner, string title, string label, string initial, int selLen = -1)
    {
        using var d = new DarkDialog(title, label, initial, "OK", false, true);
        d.Shown += (_, _) => { d._box!.Input.SelectionStart = 0; d._box.Input.SelectionLength = selLen < 0 ? initial.Length : selLen; };
        return d.ShowDialog(owner) == DialogResult.OK ? d._box!.Text : null;
    }

    // Two named fields and a button that does something on the side (help); the typed text stays while it does. `check` returns what is wrong with the answer, or null.
    public static (string, string)? Fields(IWin32Window owner, string title, string message, string cap1, string cap2, string ok, string help, Action openHelp, Func<string, string, string?> check)
    {
        string a = "", b = "";
        while (true)
        {
            using var d = new DarkDialog(title, message, a, ok, false, true, 540, help, cap1: cap1, cap2: cap2, input2: b);
            var r = d.ShowDialog(owner); a = d._box!.Text.Trim(); b = d._box2!.Text.Trim();
            if (r == DialogResult.Ignore) { openHelp(); continue; }
            if (r != DialogResult.OK) return null;
            if (check(a, b) is { } problem) { Info(owner, title, problem); continue; }
            return (a, b);
        }
    }

    public static bool Confirm(IWin32Window owner, string title, string message, string ok = "OK", bool danger = false, string no = "Cancel")
    {
        using var d = new DarkDialog(title, message, null, ok, danger, true, no: no);
        return d.ShowDialog(owner) == DialogResult.OK;
    }

    // true = ok, false = the other answer, null = cancelled
    public static bool? Ask(IWin32Window owner, string title, string message, string ok, string other, bool danger)
    {
        using var d = new DarkDialog(title, message, null, ok, danger, true, other: other);
        return d.ShowDialog(owner) switch { DialogResult.OK => true, DialogResult.Ignore => false, _ => null };
    }

    // Diagnostics: render a sample confirm dialog to a PNG (non-modal, then closed).
    public static void Snapshot(Form owner, string png)
    {
        using var d = new DarkDialog("Delete", "Move this item to the Recycle Bin?\n\n▸ Example folder", null, "Recycle", true, true);
        Save(d, owner, png);
        using var q = new DarkDialog("Copy", "2 files already exist there:\n\n   report.docx\n   docs\\notes.txt", null, "Overwrite", true, true, other: "Skip these");
        Save(q, owner, png + ".ask.png");
    }

    private static void Save(DarkDialog d, Form owner, string png)
    {
        d.Show(owner); Application.DoEvents();
        File.WriteAllText(png + ".txt", $"ok={d._ok.Bounds} client={d.ClientSize} okclient={d._ok.ClientSize} dpi={d.DeviceDpi}");
        using var bmp = new Bitmap(d.Width, d.Height);
        d.DrawToBitmap(bmp, new Rectangle(0, 0, d.Width, d.Height));
        bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        d.Close();
    }

    public static void Info(IWin32Window owner, string title, string message, int width = 460)
    {
        using var d = new DarkDialog(title, message, null, "OK", false, false, width);
        d.ShowDialog(owner);
    }
}
