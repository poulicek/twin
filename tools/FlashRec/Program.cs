using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

// Launch flash recorder: starts an exe, finds its top-level window, and samples the screen inside the window rect as fast as
// possible, printing per-frame brightness. A white flash shows as bright pixels on a dark theme.
static class P
{
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32.dll")] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bi, uint usage, out IntPtr bits, IntPtr sec, uint off);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, uint rop);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFO { public int Size, W, H; public short Planes, Bits; public int Comp, ImgSize, XP, YP, Used, Imp; }

    static int Main(string[] a)
    {
        SetProcessDpiAwarenessContext((IntPtr)(-4));
        int ms = a.Length > 1 ? int.Parse(a[1]) : 900;
        var psi = new ProcessStartInfo(a[0]) { UseShellExecute = false };
        for (int i = 2; i < a.Length; i++) psi.ArgumentList.Add(a[i]);
        System.Windows.Forms.Form? back = null;
        if (Environment.GetEnvironmentVariable("BACK") == "1")
        {
            // grey backdrop under the launched window: fade-in = gradual change, white flash = frames brighter than grey
            var ready = new ManualResetEventSlim();
            var th = new Thread(() =>
            {
                back = new System.Windows.Forms.Form { FormBorderStyle = System.Windows.Forms.FormBorderStyle.None, BackColor = System.Drawing.Color.FromArgb(128, 128, 128), ShowInTaskbar = false, StartPosition = System.Windows.Forms.FormStartPosition.Manual, Bounds = System.Windows.Forms.Screen.PrimaryScreen!.Bounds };
                back.Shown += (_, _) => { SetWindowPos(back.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x1 | 0x2 | 0x10); ready.Set(); };
                System.Windows.Forms.Application.Run(back);
            });
            th.SetApartmentState(ApartmentState.STA); th.IsBackground = true; th.Start();
            ready.Wait(3000); Thread.Sleep(400);
        }
        var sw = Stopwatch.StartNew();
        var proc = Process.Start(psi)!;
        IntPtr hwnd = IntPtr.Zero;
        while (hwnd == IntPtr.Zero && sw.ElapsedMilliseconds < 8000)
        {
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out uint pid);
                if (pid != proc.Id || GetWindow(h, 4) != IntPtr.Zero) return true;     // top-level, unowned
                var sb = new StringBuilder(256); GetClassName(h, sb, 256);
                if (!sb.ToString().StartsWith("WindowsForms")) return true;
                if (!GetWindowRect(h, out var rr) || rr.R - rr.L < 300) return true;
                hwnd = h; return false;
            }, IntPtr.Zero);
            if (hwnd == IntPtr.Zero) Thread.Sleep(1);
        }
        if (hwnd == IntPtr.Zero) { Console.WriteLine("no window"); return 1; }
        Console.WriteLine($"pid {proc.Id} hwnd {hwnd:X} found at {sw.ElapsedMilliseconds} ms");
        // wait until visible, then record
        GetWindowRect(hwnd, out var r);
        int W = r.R - r.L, H = r.B - r.T;
        // sample an inner rect (skip 30 px of border/title so only the client area counts)
        var screen = GetDC(IntPtr.Zero); var mem = CreateCompatibleDC(screen);
        var bi = new BITMAPINFO { Size = 40, W = W, H = -H, Planes = 1, Bits = 32 };
        var dib = CreateDIBSection(mem, ref bi, 0, out var bits, IntPtr.Zero, 0); SelectObject(mem, dib);
        var buf = new int[W * H];
        string Sample(string tag)
        {
            GetWindowRect(hwnd, out var q);
            BitBlt(mem, 0, 0, W, H, screen, q.L, q.T, 0x00CC0020 | 0x40000000);
            Marshal.Copy(bits, buf, 0, buf.Length);
            long sum = 0; int n = 0, bright = 0;
            for (int y = 40; y < H - 10; y += 3)
                for (int x = 10; x < W - 10; x += 3)
                {
                    int c = buf[y * W + x]; int lum = (((c >> 16) & 255) * 3 + ((c >> 8) & 255) * 6 + (c & 255)) / 10;
                    sum += lum; n++; if (lum > 200) bright++;
                }
            DwmGetWindowAttribute(hwnd, 14, out int cloaked, 4);
            return $"{tag}{sw.ElapsedMilliseconds,6} ms  vis={(IsWindowVisible(hwnd) ? 1 : 0)} cloak={cloaked}  mean={sum / Math.Max(1, n),3}  bright={100.0 * bright / Math.Max(1, n),5:0.0}%";
        }
        string? dump = Environment.GetEnvironmentVariable("DUMP");
        var pool = new List<int[]>(); if (Environment.GetEnvironmentVariable("DUMP") != null) for (int k = 0; k < 16; k++) pool.Add(new int[W * H]); var frames = new List<int[]>();
        void Save(string f, int[]? src = null)
        {
            using var bmp = new System.Drawing.Bitmap(W, H, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            var bd = bmp.LockBits(new System.Drawing.Rectangle(0, 0, W, H), System.Drawing.Imaging.ImageLockMode.WriteOnly, bmp.PixelFormat);
            Marshal.Copy(src ?? buf, 0, bd.Scan0, buf.Length); bmp.UnlockBits(bd);
            using var small = new System.Drawing.Bitmap(bmp, W / 4, H / 4); small.Save(f);
        }
        Console.WriteLine(Sample("baseline "));
        var baseBuf = (int[])buf.Clone();
        long start = -1; string last = "";
        var lines = new List<string>();
        while (true)
        {
            bool vis = IsWindowVisible(hwnd);
            if (vis && start < 0) start = sw.ElapsedMilliseconds;
            if (start < 0 && sw.ElapsedMilliseconds > 8000) break;
            if (start >= 0 && sw.ElapsedMilliseconds - start > ms) break;
            if (start < 0) { Thread.Sleep(1); continue; }
            lines.Add(Sample(""));
            if (dump != null && frames.Count < pool.Count) { Array.Copy(buf, pool[frames.Count], buf.Length); frames.Add(pool[frames.Count]); }
        }
        foreach (var l in lines) Console.WriteLine(l);
        if (dump != null) Save($"{dump}_base.png", baseBuf);
        for (int i = 0; i < frames.Count; i++) Save($"{dump}_{i + 1:00}.png", frames[i]);
        Console.WriteLine(Sample("final    "));
        ReleaseDC(IntPtr.Zero, screen);
        try { back?.Invoke(() => back.Close()); } catch { }
        if (!(a.Length > 0 && Environment.GetEnvironmentVariable("KEEP") == "1")) { try { proc.CloseMainWindow(); if (!proc.WaitForExit(3000)) proc.Kill(); } catch { } }
        return 0;
    }
}
