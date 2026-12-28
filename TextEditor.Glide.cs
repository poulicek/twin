using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Twin;

// TextEditor: folding and unfolding by the user is seen to move (FoldMotion). The box cannot animate: the text is folded at once, and a layer over the
// box shows pictures of it before and after sliding into one another. The layer lets the mouse through, and any key, press, change or scroll takes it
// away, so what comes next acts on the text as it is. Not where Windows' animations are off.
internal sealed partial class TextEditor
{
    internal static Func<bool> Animates = () => SystemInformation.UIEffectsEnabled && SystemParametersInfo(0x1042 /* SPI_GETCLIENTAREAANIMATION */, 0, out bool on, 0) && on;

    private GlideLayer? _glide;

    protected override void OnSizeChanged(EventArgs e) { StopGlide(); base.OnSizeChanged(e); }

    // As Fold, seen to move.
    private void Glide(Action<MarkdownFolds> change, int keep)
    {
        StopGlide();
        if (!Visible || !_box.IsHandleCreated || _clip.Width <= 0 || _clip.Height <= 0 || !Animates()) { Fold(change, keep); return; }
        _folds.Follow(Lines());
        var before = FoldRows();
        var layer = new GlideLayer(Snapshot()) { Bounds = new(_box.Location, _clip.Size) };
        Controls.Add(_glide = layer);
        layer.BringToFront();
        layer.Update();      // (over the box before anything of the fold is painted)
        Fold(change, keep);
        var after = FoldRows();
        if (after.SequenceEqual(before)) { StopGlide(); return; }
        var scroll = _box.ScrollAt;
        int length = _box.TextLength;
        layer.Start(Snapshot(), before, after, () => { if (_box.ScrollAt != scroll || _box.TextLength != length) StopGlide(); }, StopGlide);
    }

    private void StopGlide()
    {
        if (_glide is not { } layer) return;
        _glide = null;
        Controls.Remove(layer);
        layer.Dispose();
    }

    private Bitmap Snapshot()
    {
        var picture = new Bitmap(_box.Width, _box.Height);
        _box.DrawToBitmap(picture, new Rectangle(Point.Empty, _box.Size));
        return picture;
    }

    // Each line's row as it is seen now.
    private FoldMotion.Row[] FoldRows()
    {
        var rows = new FoldMotion.Row[_lines.Count];
        int bottom = _box.Whole - _box.ScrollAt.Y;
        for (int i = rows.Length - 1; i >= 0; i--)
        {
            int top = _folds.Hidden(i) ? bottom : _box.PlaceOf(_lines[i].Start).Y;
            rows[i] = new(top, bottom);
            bottom = top;
        }
        return rows;
    }

    private sealed class GlideLayer : Control
    {
        private readonly Bitmap _before;
        private Bitmap? _after;
        private IReadOnlyList<FoldMotion.Row> _was = [], _now = [];
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 10 };
        private readonly Stopwatch _clock = new();

        public GlideLayer(Bitmap before)
        {
            _before = before;
            SetStyle(ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            SetStyle(ControlStyles.Selectable, false);
        }

        // `check`: asked at every frame, may take the layer away; `done`: the end.
        public void Start(Bitmap after, IReadOnlyList<FoldMotion.Row> was, IReadOnlyList<FoldMotion.Row> now, Action check, Action done)
        {
            (_after, _was, _now) = (after, was, now);
            _timer.Tick += (_, _) =>
            {
                if (_clock.ElapsedMilliseconds >= FoldMotion.Lasts) { done(); return; }
                check();
                if (!IsDisposed) { Invalidate(); Update(); }
            };
            _clock.Start();
            _timer.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (_after == null) { g.DrawImageUnscaled(_before, 0, 0); return; }
            g.Clear(Twin.Theme.P.Back);
            void Draw(Bitmap from, int source, int y, int height) => g.DrawImage(from, new Rectangle(0, y, Width, height), new Rectangle(0, source, Width, height), GraphicsUnit.Pixel);
            if (_now.Count > 0 && _now[0].Top > 0) Draw(_after, 0, 0, _now[0].Top);      // (the room above the text)
            foreach (var p in FoldMotion.Frame(_was, _now, (double)_clock.ElapsedMilliseconds / FoldMotion.Lasts, Height)) Draw(p.FromAfter ? _after : _before, p.Source, p.Y, p.Height);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84 /* WM_NCHITTEST */) { m.Result = -1; return; }      // the mouse is for the box below
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _timer.Dispose(); _before.Dispose(); _after?.Dispose(); }
            base.Dispose(disposing);
        }
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool SystemParametersInfo(int action, int param, out bool value, int update);
}
