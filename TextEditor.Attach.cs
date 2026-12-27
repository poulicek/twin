using System.Drawing.Imaging;

namespace Twin;

// TextEditor: what is pasted. Files (also copied in OneDrive / Google Drive) and a picture that is no file yet are stored beside the text,
// which gets links to them (Attachments); all else is pasted as text.
internal sealed partial class TextEditor
{
    private bool _storing;      // files are being stored: the text is locked, so that the links come where they were pasted

    private void Paste()
    {
        if (!Writable) return;
        try
        {
            if (_markdown && Twin.Clip.Get() is { } files) { _ = Attach(files.Paths.ConvertAll(Attachment.File)); return; }
            // (Twin's own: as the text had it, its links and looks with it)
            if (_markdown && Clipboard.GetDataObject()?.GetData(OwnFormat) is string own) { PasteText(own, source: true); return; }
            if (Clipboard.ContainsText()) { PasteText(Clipboard.GetText()); return; }
            if (_markdown && PastedPicture() is { } picture) _ = Attach([new($"Image {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png", Bytes: picture)]);
        }
        catch (System.Runtime.InteropServices.ExternalException) { }      // (another program holds the clipboard)
    }

    // text is pasted as text, never with a look of its own; an address over selected words makes them a link
    internal void PasteText(string text, bool source = false)
    {
        text = text.Replace("\r\n", "\n");
        if (_markdown && !TextFile.IsPlain(_path) && _box.SelectionLength > 0 && IsAddress(text.Trim()) && !_box.SelectedText.Contains("](")
            && MarkdownEdit.Apply(_box.Text, _box.SelectionStart, _box.SelectionLength, MdCmd.Link) is { SelLength: 3 } link)
        {
            var address = text.Trim();
            int url = link.SelStart - link.Start;
            Make(link with { Text = link.Text[..url] + address + link.Text[(url + 3)..], SelStart = link.SelStart + address.Length + 1, SelLength = 0 });
            return;
        }
        ClearCells();
        if (_markdown && _box.SelectionLength == 0 && MarkdownEdit.PasteItems(_box.Text, _box.SelectionStart, text) is { } items) { Make(items); return; }
        if (_markdown && InTable()) { Insert(text.TrimEnd('\n').Replace("\n", " ").Replace("\t", " ") is var line && source ? MarkdownStyle.Bar.Replace(line, "\\|") : line.Replace("|", "\\|")); return; }      // (into one cell)
        Insert(_markdown ? MarkdownTable.ToView(text) : text);
    }

    private static bool IsAddress(string text) => MarkdownStyle.Of(text) is [{ Hrefs: [{ Start: 0 } h] } l] && h.Length == l.Text.Length && h.WordsLength == h.Length;

    private static byte[]? PastedPicture()
    {
        if (Clipboard.GetDataObject()?.GetData("PNG") is MemoryStream png) return png.ToArray();      // (as it was, with what is transparent)
        using var image = Clipboard.GetImage();
        if (image == null) return null;
        using var to = new MemoryStream();
        image.Save(to, ImageFormat.Png);
        return to.ToArray();
    }

    // Stores the files and links them at the cursor.
    internal async Task Attach(IReadOnlyList<Attachment> files)
    {
        if (!Writable || !_markdown || _storing || _converting || _moving || files.Count == 0) return;
        // a text file has no links: it becomes Markdown first, or nothing happens
        if (TextFile.IsPlain(_path)) await Convert(new(_box.SelectionStart, 0, "", _box.SelectionStart, _box.SelectionLength));
        if (!Writable || TextFile.IsPlain(_path)) return;
        ClearCells();
        var doc = _doc; var note = _path;
        string problem;
        List<string> names;
        _storing = true;
        Lock();
        try
        {
            Say(files.Count == 1 ? $"Storing {files[0].Name} beside the text…" : $"Storing {files.Count} files beside the text…");
            (names, problem) = await Task.Run(() => Attachments.Store(note, files));
        }
        catch (Exception ex) { (names, problem) = (new(), "Not attached: " + ex.Message); }
        finally { _storing = false; if (!IsDisposed) Lock(); }
        if (IsDisposed) return;
        if (doc != _doc || !Writable) { Lost?.Invoke("The text was left meanwhile: what was stored beside it is not linked"); return; }
        Say(problem.Length > 0 ? problem : "Attached");
        if (problem.Length > 0) Lost?.Invoke(problem);
        if (names.Count == 0) return;
        Linked.ForgetAbsent();      // (it may have come just now)
        Make(Attachments.Links(_box.Text, _box.SelectionStart, _box.SelectionLength, names));
    }
}
