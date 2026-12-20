using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Twin;

// The windowless --shot family: draws the window into a picture.
internal sealed partial class MainForm
{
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
