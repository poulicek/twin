using System.Drawing.Drawing2D;

namespace Twin;

// PaneView: the preview card of the file under the cursor.
internal sealed partial class PaneView
{
    // ---- preview: the thumbnail of the file under the cursor (when the shell has one), a small card beside it ----
    // The cursor rests: after AskAfter the picture is asked for (not for every file it runs over), after ShowAfter it is shown, or as soon as it is there.
    private const int AskAfter = 100, ShowAfter = 250;
    private readonly System.Windows.Forms.Timer _previewTimer = new();
    private (Entry E, string Path)? _previewAsk;      // still to be asked for
    private string _previewKey = "";
    private bool _previewReady;
    private Rectangle _previewRect;

    private void InitPreview()
    {
        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            if (_previewAsk is { } ask)
            {
                _previewAsk = null;
                if (!ShapeUnknown(ask.E, ask.Path)) Thumbnails.Shared.For(ask.E, ask.Path, 0, Use.Card);
                _previewTimer.Interval = ShowAfter - AskAfter; _previewTimer.Start();
            }
            else { _previewReady = true; Invalidate(); }
        };
        Thumbnails.Shared.Loaded += () => { if (IsHandleCreated && (_previewReady || Tiles || _of != null)) Invalidate(); };
    }

    // The shape of a local picture is still being read: its thumbnail could not be turned right. (Another listing of the file gets the shape that is known.)
    private static bool ShapeUnknown(Entry e, string path) =>
        e.Width == 0 && Media.Is(e) && !OnlinePath.Is(path) && !Thumbnails.Shared.Shape(e, path) && e.Width == 0;

    private void DrawPreview(Graphics g, Palette p)
    {
        _previewRect = Rectangle.Empty;
        string key = "", path = "";
        var it = _viewer == null && Active && !InBox && !_edit.Visible && !InZip && _cursor >= 0 && _cursor < _items.Count && _items.Count(e => e.Sel) < 2 ? _items[_cursor] : null;
        if (it is { IsUp: false, IsDir: false, IsDrive: false, IsNew: false } && PathOf(it) is var ip && Thumbnails.Shared.Can(it, ip, Use.Card)) { path = ip; key = path + "|" + it.Time.Ticks; }
        if (key != _previewKey)
        {
            _previewKey = key; _previewReady = false; _previewAsk = null; _previewTimer.Stop();
            if (key.Length > 0)
            {
                _previewAsk = (it!, path); _previewTimer.Interval = AskAfter; _previewTimer.Start(); Thumbnails.Shared.Urgent(it!, path);      // (what was not had is asked for again now that the cursor came to it)
                if (ShapeUnknown(it!, path)) _ = Thumbnails.Shared.ReadShapes(new[] { (it!, path) });      // (its shape and orientation, to turn a thumbnail made unturned)
            }
        }
        if (!_previewReady || key.Length == 0) return;
        if (ShapeUnknown(it!, path)) return;      // (the shape is being read: a moment)
        if (Thumbnails.Shared.For(it!, path, 0, Use.Card) is not { } pic) return;
        int bw = pic.Width, bh = pic.Height;
        int box = Px(150), pad = Px(6);
        double k = Math.Min(1.0, Math.Min((double)box / bw, (double)box / bh));
        int w = Math.Max(1, (int)(bw * k)), h = Math.Max(1, (int)(bh * k));
        int cw = w + 2 * pad, ch = h + 2 * pad;
        int rowTop = RowY(_cursor);
        int x = Width - Px(18) - _gutter - cw;
        int y = rowTop + _rowH + Px(4);
        if (y + ch > RowsTop + RowsHeight) y = rowTop - Px(4) - ch;
        if (y < RowsTop) return;                                       // no room
        var card = new Rectangle(Math.Max(Px(6), x), y, cw, ch);
        if (card.Contains(PointToClient(Cursor.Position))) return;     // the mouse is over it: out of the way
        _previewRect = card;
        Gfx.FillRound(g, Theme.Blend(p.Dialog, p.Text, 0.05), card, Px(6));
        Gfx.StrokeRound(g, Theme.Blend(p.Stroke, p.Text, 0.14), card, Px(6));
        var old = g.InterpolationMode; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        DrawPicture(g, pic, new Rectangle(card.X + pad, card.Y + pad, w, h));
        g.InterpolationMode = old;
    }

    // The thumbnail turned upright into `r` (r is as it is seen).
    private static void DrawPicture(Graphics g, Picture pic, Rectangle r)
    {
        if (pic.Turn == 0) { g.DrawImage(pic.Bmp, r); return; }
        var st = g.Save();
        g.TranslateTransform(r.X + r.Width / 2f, r.Y + r.Height / 2f); g.RotateTransform(pic.Turn);
        g.DrawImage(pic.Bmp, new RectangleF(-r.Height / 2f, -r.Width / 2f, r.Height, r.Width));      // (before the turn the picture is as wide as r is high)
        g.Restore(st);
    }
}
