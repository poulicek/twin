namespace Twin;

// TextEditor: links are followed. While reading a click on one opens it; while editing it puts the cursor there as in any other words, and Ctrl + click
// opens it. A thumbnail (TextEditor.Thumbs) is no text: a click opens its file always. Where an address leads: LinkTarget; the host opens it.
internal sealed partial class TextEditor
{
    public event Action<LinkKind, string>? LinkOpened;

    private (string Address, Point At)? _pressedLink;      // the button went down on it: opened when it comes up there again
    private bool _ownPress;                                // and the box does not hear of it
    private long _openedAt;

    // The link or thumbnail at a point of the box, by the words that are seen (not the room behind the line).
    internal (string Address, bool Thumb)? LinkAt(Point p) => HrefAt(p) is var (_, href, thumb) ? (href.Address, thumb) : null;

    private (int Line, MdHref Href, bool Thumb)? HrefAt(Point p)
    {
        if (!InStep || !_box.ClientRectangle.Contains(p)) return null;
        if (_thumbs.Find(t => t.Seen.Contains(p)) is { } thumb) return (thumb.Line, thumb.Href, true);
        if (LineOver(p) is not (var n and >= 0)) return null;
        var l = _lines[n];
        foreach (var h in l.Hrefs) if (Covers(l, l.Start + h.Words, h.WordsLength, p)) return (n, h, false);
        return null;
    }

    private bool Follows((string Address, bool Thumb) link) =>
        LinkTarget.Of(link.Address, _path).Kind != LinkKind.None && (link.Thumb || !Edits || (ModifierKeys & Keys.Control) != 0);

    // The left button went down. True: the box does not hear of it (it would move the cursor, or select a sentence for Ctrl).
    private bool PressLink(Spot link, Point p)
    {
        _pressedLink = (link.Name, p);
        if (link.What == Target.Link && !Edits) return false;      // (text can be selected from there on)
        _box.Focus();
        return _ownPress = _box.Capture = true;
    }

    private void OpenByClick()
    {
        if (_pressedLink is not { } link) return;
        bool own = _ownPress;
        _pressedLink = null; _ownPress = false;
        if (!own && _box.SelectionLength > 0) return;
        if (LinkAt(_box.ReleasedAt)?.Address != link.Address) return;
        if (Environment.TickCount64 - _openedAt < SystemInformation.DoubleClickTime) return;      // (a double click opens it once)
        _openedAt = Environment.TickCount64;
        BeginInvoke(() => OpenLink(link.Address));
    }

    internal void OpenLink(string address)
    {
        var (kind, target) = LinkTarget.Of(address, _path);
        if (kind != LinkKind.None) LinkOpened?.Invoke(kind, target);
    }

    private void AddLink(NativeMenu m, Point? click)
    {
        if (!_markdown) return;
        (int Line, MdHref Href)? link = null;
        if (click is { } p && HrefAt(p) is var (line, href, _)) link = (line, href);
        else if (click == null)
        {
            int n = LineAt(Lines(), _box.SelectionStart);
            var l = _lines[n];
            int at = _box.SelectionStart - l.Start;
            foreach (var h in l.Hrefs) if (at >= h.Start && at <= h.End) link = (n, h);
        }
        if (link is not var (row, it)) return;
        var address = it.Address;
        var all = _lines[row].Text.Substring(it.Start, it.Length);
        if (LinkTarget.Of(address, _path) is not { Kind: not LinkKind.None } to) return;
        m.Add(Edits ? "Open link\tCtrl+Click" : "Open link", () => OpenLink(address));
        m.Add(to.Kind == LinkKind.File ? "Copy path" : "Copy address", () => ToClipboard(new DataObject(DataFormats.UnicodeText, to.Target)));
        if (it.WordsLength != it.Length) m.Add("Copy link as Markdown", () => ToClipboard(new DataObject(DataFormats.UnicodeText, all)));
        m.AddSeparator();
    }
}
