using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Twin;

// The windowless --shot family: draws the window into a picture.
internal sealed partial class MainForm
{
    private Point? _testClick;
    private string[]? _testDrop; private string[] _testDropFiles = Array.Empty<string>();
    private int _testBusy;
    private bool _testHint, _testDlg, _testFavKey;
    private string? _testNewDir;
    private string? _testType, _testSearch, _testAddr;
    private int _testSearchBack;

    // What the command line asks a test for. --shot <png> [--light|--dark] [--size W,H] [--find mask] [--click x,y] renders the window to a PNG after the
    // panes loaded, then exits (screen capture is useless while the session is locked). Returns that file (null: a normal start) and the other arguments.
    private string? StartDiagnostics(string[] args, out string[] left)
    {
        string? shot = null; Size? shotSize = null;
        var rest = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--shot" && i + 1 < args.Length) shot = args[++i];
            else if (args[i] == "--click" && i + 1 < args.Length) { var xy = args[++i].Split(','); _testClick = new Point(int.Parse(xy[0]), int.Parse(xy[1])); }
            else if (args[i] == "--drop" && i + 2 < args.Length) { _testDrop = args[++i].Split(','); _testDropFiles = args[++i].Split('|'); }      // x,y,keys,commit(0/1)[,zip to open] file|file
            else if (args[i] == "--size" && i + 1 < args.Length) { var wh = args[++i].Split(','); shotSize = new Size(int.Parse(wh[0]), int.Parse(wh[1])); }
            else if (args[i] == "--newdir" && i + 1 < args.Length) _testNewDir = args[++i];
            else if (args[i] == "--type" && i + 1 < args.Length) _testType = args[++i];
            else if (args[i] == "--search" && i + 1 < args.Length) _testSearch = args[++i];
            else if (args[i] == "--addr" && i + 1 < args.Length) _testAddr = args[++i];
            else if (args[i] == "--searchback") _testSearchBack = 1;
            else if (args[i] == "--scontent") _argContent = true;
            else if (args[i] == "--nosub") _argNoSub = true;
            else if (args[i] == "--favkey") _testFavKey = true;
            else if (args[i] == "--busytest") _testBusy = 1;
            else if (args[i] == "--hint") _testHint = true;
            else if (args[i] == "--dlg") _testDlg = true;
            else if (args[i] == "--light") _s.Theme = "light";
            else if (args[i] == "--dark") _s.Theme = "dark";
            else rest.Add(args[i]);
        }
        left = rest.ToArray();
        if (shot != null)
        {
            _s.KeepFile = true;      // a picture must not change the user's settings
            _s.X = int.MinValue; _s.Maximized = false; _s.W = shotSize?.Width ?? 1100; _s.H = shotSize?.Height ?? 680;
            Shown += (_, _) => RunShot(shot);
        }
        return shot;
    }

    private void RunShot(string shot)
    {
        var t = new System.Windows.Forms.Timer { Interval = 1500 };
        t.Tick += (_, _) =>
        {
            t.Stop();
            if (_testAddr != null) { _l.DebugAddr(_testAddr); _testAddr = null; t.Interval = 3000; t.Start(); return; }
            if (_testSearch != null) { _l.DebugSearch(_testSearch); _testSearch = null; t.Interval = 3000; t.Start(); return; }
            if (_testSearchBack == 1) { _l.Navigate(@"C:\Windows\Fonts"); _testSearchBack = 2; t.Interval = 1500; t.Start(); return; }      // search, leave the results, then Back
            if (_testSearchBack == 2) { _l.GoBack(); _testSearchBack = 0; t.Interval = 3000; t.Start(); return; }
            if (_testType != null) { _l.DebugType(_testType); _testType = null; t.Interval = 3000; t.Start(); return; }
            if (_testNewDir != null) { try { _l.DebugNewFolder(_testNewDir); } catch (Exception ex) { File.WriteAllText(shot + ".exception.txt", ex.ToString()); } _testNewDir = null; t.Interval = 1500; t.Start(); return; }
            if (_testClick is { } cp)
            {
                try { _l.DebugClick(cp.X, cp.Y); }
                catch (Exception ex) { File.WriteAllText(shot + ".exception.txt", ex.ToString()); }
            }
            if (_testDrop is { Length: 5 } tz) { _l.Navigate(tz[4]); _testDrop = tz[..4]; t.Start(); return; }
            if (_testDrop is { } td) { _testDrop = null; File.WriteAllText(shot + ".drop.txt", _l.DebugDrop(int.Parse(td[0]), int.Parse(td[1]), uint.Parse(td[2]), td[3] == "1", _testDropFiles)); t.Interval = td[3] == "1" ? 2500 : 100; t.Start(); return; }
            if (_testFavKey) { _s.Change(s => s.Favorites = new() { @"C:\Windows\System32" }); Run(Keys.Control | Keys.Shift | Keys.D1); t.Interval = 1200; _testFavKey = false; t.Start(); return; }
            if (_testBusy == 1) { _l.DebugBusy(); t.Interval = 3000; _testBusy = 2; t.Start(); return; }
            if (_testBusy == 2) { File.WriteAllText(shot + ".busy.txt", _l.BusyStats()); Snap(shot + ".busy.png"); _l.Navigate(@"C:\Windows\Fonts"); t.Interval = 800; _testBusy = 0; t.Start(); return; }      // leaving the loading folder must end the indicator
            if (_testDlg) DarkDialog.Snapshot(this, shot + ".dlg.png");
            if (_testDlg) { using var hd = new HelpDialog(); hd.Show(this); Application.DoEvents(); using var hbm = new Bitmap(hd.Width, hd.Height); hd.DrawToBitmap(hbm, new Rectangle(0, 0, hd.Width, hd.Height)); hbm.Save(shot + ".help.png"); hd.Close(); }
            if (_testHint) { ShowHint(); Application.DoEvents(); using var hb = new Bitmap(_hint.Width, _hint.Height); _hint.DrawToBitmap(hb, new Rectangle(0, 0, hb.Width, hb.Height)); hb.Save(shot + ".hint.png"); }
            Snap(shot);
            Close();
        };
        t.Start();
    }

    private void Snap(string file)
    {
        File.WriteAllText(file + ".txt", $"dpi={DeviceDpi} client={ClientSize} size={Size} l={_l.Bounds} bar={_bar.Bounds} {_bar.Visible} min={MinimumSize} hint={_hint.Bounds} {_hint.Visible}");
        using var bmp = new Bitmap(Width, Height);
        DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
        bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
    }
}
