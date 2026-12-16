using System.Runtime.InteropServices;

namespace Twin;

// The progress window Windows shows while it copies files, for Twin's own work on archives and with OneDrive: what goes where, how far it is, Cancel. Windows shows
// it only when the work takes longer than about a second and a half. Without it (the shell refuses) the work simply goes on.
internal sealed class ProgressWindow(IntPtr owner, ProgressWindow.Doing doing, string from, string to, int items) : IWorkProgress, IDisposable
{
    public enum Doing { Copying = 2, Deleting = 10 }      // SPACTION

    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private IOperationsProgressDialog? _window;
    private bool _tried, _cancelled; private long _last = -1000;

    public bool Cancelled { get { Look(); return _cancelled; } }

    public void Report(long done, long total) => Show((ulong)done, (ulong)Math.Max(total, 0), true, total > 0 ? (ulong)(items * (double)done / total) : 0, (ulong)items);
    public void Step(double done, int of) => Show((ulong)(done * 1000), (ulong)of * 1000, false, (ulong)done, (ulong)of);

    private void Show(ulong done, ulong total, bool bytes, ulong item, ulong of)
    {
        long now = _clock.ElapsedMilliseconds;
        if (now - _last < 50) return;      // 20 times a second is enough
        _last = now;
        if (!_tried) Open();
        try { _window?.UpdateProgress(done, total, bytes ? done : 0, bytes ? total : 0, item, of); } catch { _window = null; }
        Look();
    }

    private void Look() { try { if (_window != null && !_cancelled && _window.GetOperationStatus(out int s) == 0 && s == 3 /*PDOPS_CANCELLED*/) _cancelled = true; } catch { } }

    private void Open()
    {
        _tried = true;
        try
        {
            var w = (IOperationsProgressDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("F8383852-FCD3-11D1-A6B9-006097DF5BD4"))!)!;
            if (w.StartProgressDialog(owner, 0) != 0) return;
            w.SetOperation((int)doing); w.SetMode(1 /*PDM_RUN*/);
            w.UpdateLocations(Item(from), Item(to), null);
            _window = w;
        }
        catch { }
    }

    private static IShellItem? Item(string path) { var id = typeof(IShellItem).GUID; return path.Length > 0 && SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out var i) == 0 ? i : null; }

    public void Dispose() { try { _window?.StopProgressDialog(); } catch { } if (_window != null) Marshal.FinalReleaseComObject(_window); _window = null; }

    // Work with this window on a thread of its own (the window belongs to the shell, which wants a single-threaded one).
    public static Task<T> Run<T>(IntPtr owner, Doing doing, string from, string to, int items, Func<IWorkProgress, T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t = new Thread(() =>
        {
            using var w = new ProgressWindow(owner, doing, from, to, items);
            try { var r = work(w); w.Dispose(); done.SetResult(r); } catch (Exception ex) { w.Dispose(); done.SetException(ex); }
        }) { IsBackground = true, Name = "Transfer" };
        t.SetApartmentState(ApartmentState.STA); t.Start();
        return done.Task;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string path, IntPtr ctx, ref Guid iid, out IShellItem item);

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] private interface IShellItem { }

    [ComImport, Guid("0C9FB851-E5C9-43EB-A370-F0677B13874C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IOperationsProgressDialog
    {
        [PreserveSig] int StartProgressDialog(IntPtr owner, uint flags);
        [PreserveSig] int StopProgressDialog();
        [PreserveSig] int SetOperation(int action);
        [PreserveSig] int SetMode(uint mode);
        [PreserveSig] int UpdateProgress(ulong points, ulong pointsTotal, ulong size, ulong sizeTotal, ulong items, ulong itemsTotal);
        [PreserveSig] int UpdateLocations(IShellItem? source, IShellItem? target, IShellItem? item);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
        [PreserveSig] int GetMilliseconds(out ulong elapsed, out ulong remaining);
        [PreserveSig] int GetOperationStatus(out int status);
    }
}
