using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Twin;

// What a window is handed: a text to preview (or for the pad), a favorite to go to (from the jump list), or word to open the import (from AutoPlay).
internal enum Handed { Text, Favorite, Import }

// How the windows of Twin and Twinpad, each a program of its own, find each other: a window is marked with what it is, and is handed a path by WM_COPYDATA. A test build
// only finds windows of the same test build. Tests: tests/PadFormTests.cs.
internal static class TwinWindows
{
    public const string Main = "Twin.Main", Pad = "Twin.Pad";
    public const string OutGlyph = "\uE8A7", InGlyph = "\uE90C";
    public const int Asked = 0x4A;      // WM_COPYDATA
    private const nint Ours = 0x5457494E;      // (+ Handed)

    // Starts this program again, with these arguments.
    internal static Action<string[]> Start = args => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, args) { UseShellExecute = false })?.Dispose();

    internal static string? Among = TestBuild.Name;      // only windows of the same name find each other (tests: one of their own, never the Twin of the user)
    private static string Named(string kind) => kind + "." + Among;
    public static void Mark(IntPtr window, string kind) => SetProp(window, Named(kind), 1);

    // The pad that has the file comes to the front, else it opens `here`, else (null) in a new pad. A null path = a new text.
    public static void OpenPad(string? path, Action<string>? here = null)
    {
        if (path == null) Start([PadStart.PadArg]);
        else if (Ask(Pad, path)) return;
        else if (here != null) here(path);
        else Start([PadStart.PadArg, path]);
    }

    // Does a pad stand exactly there? (The next one opens a step further.)
    public static bool PadAt(Point corner) => Marked(Pad).Any(h => GetWindowRect(h, out var r) && (r.L, r.T) == (corner.X, corner.Y));

    // From the topmost down.
    private static List<IntPtr> Marked(string kind)
    {
        var (name, found) = (Named(kind), new List<IntPtr>());
        EnumWindows((h, _) => { if (GetProp(h, name) != 0) found.Add(h); return true; }, 0);
        return found;
    }

    // Of several windows of a kind one does what only one may do: the topmost.
    public static bool IsTop(IntPtr window, string kind) => Marked(kind).FirstOrDefault() == window;

    // The Twin window used last shows its preview; without one Twin starts.
    public static void ShowInTwin(string path) { if (!Ask(Main, path)) Start([PadStart.ShowArg, path]); }

    // Hands the path to the windows of the kind, from the topmost down, until one takes it; that one comes to the front.
    internal static bool Ask(string kind, string path, Handed what = Handed.Text)
    {
        var text = Marshal.StringToHGlobalUni(path);
        try
        {
            var data = new CopyData { What = Ours + (int)what, Size = (path.Length + 1) * 2, Data = text };
            foreach (var h in Marked(kind))
            {
                if (SendMessageTimeout(h, Asked, 0, ref data, 0x2 /* SMTO_ABORTIFHUNG */, 3000, out var took) == 0 || took != 1) continue;
                if (IsIconic(h)) ShowWindow(h, 9 /* SW_RESTORE */);
                SetForegroundWindow(h);
                return true;
            }
        }
        finally { Marshal.FreeHGlobal(text); }
        return false;
    }

    // The path a message hands over; null = it is not one of ours, or of another kind. The window answers by m.Result: 1 = taken.
    public static string? Read(ref Message m, Handed what = Handed.Text)
    {
        if (m.Msg != Asked || m.LParam == 0) return null;
        var data = Marshal.PtrToStructure<CopyData>(m.LParam);
        return data.What == Ours + (int)what && data.Size is > 2 and < 1 << 16 ? Marshal.PtrToStringUni(data.Data, data.Size / 2 - 1) : null;
    }

    [StructLayout(LayoutKind.Sequential)] private struct CopyData { public nint What; public int Size; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int L, T, R, B; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out Rect r);
    private delegate bool EnumProc(IntPtr h, nint l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc each, nint l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SetPropW")] private static extern bool SetProp(IntPtr h, string name, nint value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetPropW")] private static extern nint GetProp(IntPtr h, string name);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] private static extern nint SendMessageTimeout(IntPtr h, int msg, nint w, ref CopyData l, uint flags, uint ms, out nint result);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int how);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
}
