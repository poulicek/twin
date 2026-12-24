using System.Drawing.Drawing2D;

namespace Twin;

// What git says about the folder shown, and its mark in the Git column.
internal sealed partial class PaneView
{
    // ---- git ---------------------------------------------------------------------------------------------------
    // What git says about the folder shown (null: no git, or the folder is not in a repository). Asked in the background after every listing; what was known stays
    // on screen until the answer is there, but not when the panel went to another folder.
    private GitState? _git; private string _gitPath = ""; private int _gitGen;
    public GitState? GitInfo => _git;

    private void StartGit(string path)
    {
        int gen = ++_gitGen;
        bool local = Git.Available && path.Length > 0 && _loc.Kind == LocationKind.Folder;
        if (!local || !PaneLocation.Same(path, _gitPath)) { if (_git != null) { _git = null; } }
        _gitPath = path;
        if (!local) return;
        Task.Run(() => Git.Read(path)).ContinueWith(t =>
        {
            if (!IsHandleCreated || IsDisposed) return;
            var found = t.IsCompletedSuccessfully ? t.Result : null;
            BeginInvoke(() => { if (gen != _gitGen) return; bool had = _git != null; _git = found; if (had != (found != null)) Relayout(); Invalidate(); });
        });
    }

    public GitMark GitMarkOf(Entry e) => _git == null || e.IsUp || e.IsDrive || e.IsNew || InResults ? GitMark.None : _git.Of(e.Name);

    private void DrawGitMark(Graphics g, Palette p, Rectangle r, GitMark m)
    {
        // the same light look as the OneDrive marks: a ring and a sign in the same colour, all of one size
        var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
        var c = m switch { GitMark.Clean => p.Green, GitMark.Changed => p.Amber, GitMark.New => p.Blue, _ => p.Danger };
        float w = Math.Max(1f, Px(1)), cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, u = r.Width / 10f;
        using (var ring = new Pen(c, w)) g.DrawEllipse(ring, r.X + .5f, r.Y + .5f, r.Width - 1, r.Height - 1);
        using var pen = new Pen(c, Math.Max(1f, DeviceDpi / 96f * 1.2f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        if (m == GitMark.Clean) g.DrawLines(pen, new[] { new PointF(cx - 2.3f * u, cy + .1f * u), new PointF(cx - .6f * u, cy + 1.9f * u), new PointF(cx + 2.4f * u, cy - 1.8f * u) });
        else if (m == GitMark.New) { g.DrawLine(pen, cx - 2.3f * u, cy, cx + 2.3f * u, cy); g.DrawLine(pen, cx, cy - 2.3f * u, cx, cy + 2.3f * u); }
        else if (m == GitMark.Conflict) { g.DrawLine(pen, cx - 1.9f * u, cy - 1.9f * u, cx + 1.9f * u, cy + 1.9f * u); g.DrawLine(pen, cx - 1.9f * u, cy + 1.9f * u, cx + 1.9f * u, cy - 1.9f * u); }
        else { g.DrawLine(pen, cx, cy - 2.6f * u, cx, cy + .6f * u); using var dot = new SolidBrush(c); g.FillEllipse(dot, cx - .7f * u, cy + 1.7f * u, 1.4f * u, 1.4f * u); }
        g.SmoothingMode = old;
    }
}
