using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace Twin;

// One file or folder of a transfer: a local path or a path of an online service.
internal readonly record struct OnlineItem(string Path, bool IsDir, DateTime Time)
{
    public static OnlineItem Local(string path) { bool dir = Directory.Exists(path); return new(path, dir, dir ? Directory.GetLastWriteTime(path) : File.GetLastWriteTime(path)); }
}

// What both online services share: the way to the network (replaceable for tests), waiting, the stop button of a transfer, and names that have to work on disk.
// The adapters (OnlineDrive, GoogleDrive) use it; neither uses the other for it.
internal static class OnlineTransport
{
    public static Settings? Config;                                     // set by MainForm
    // The way to the services. Everything above it (addresses, paging, retries, uploads in pieces) is the same for the tests, which answer themselves.
    internal static HttpClient Http = new(Handler(false)) { Timeout = TimeSpan.FromMinutes(10) };
    internal static TimeSpan Reply = TimeSpan.FromSeconds(45);      // a request without a body that gets no answer for so long is lost, for both services alike (a dead connection would wait for the 10 minutes of HttpClient)
    internal static Action<TimeSpan> Wait = Thread.Sleep;

    // The handler of every online connection. .NET tries only the first address of a host and waits for it without limit, so a network whose IPv6
    // leads nowhere (measured: graph.microsoft.com and googleapis.com) hangs for good while IPv4 answers in a second. IPv4 first, each address on its own time.
    internal static SocketsHttpHandler Handler(bool redirect = true) => new()
    {
        AllowAutoRedirect = redirect,
        ConnectCallback = async (ctx, ct) =>
        {
            var all = await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct);
            Exception? last = null;
            foreach (var a in all.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Concat(all.Where(a => a.AddressFamily != AddressFamily.InterNetwork)))
            {
                var s = new Socket(a.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try { using var give = CancellationTokenSource.CreateLinkedTokenSource(ct); give.CancelAfter(TimeSpan.FromSeconds(8)); await s.ConnectAsync(new IPEndPoint(a, ctx.DnsEndPoint.Port), give.Token); return new NetworkStream(s, true); }
                catch (Exception ex) { s.Dispose(); last = ex; if (ct.IsCancellationRequested) throw; }
            }
            throw last ?? new HttpRequestException("No address for " + ctx.DnsEndPoint.Host);
        },
    };

    public static string CleanName(string n)
    {
        var c = string.Concat(n.Split(System.IO.Path.GetInvalidFileNameChars())).Trim();
        return c.Length == 0 ? "Shared" : c;
    }

    // ---- waiting -----------------------------------------------------------------------------------------------------
    // The transfer this thread works on: told how far the file is, asked whether to stop.
    [ThreadStatic] private static IWorkProgress? _work;
    internal static IWorkProgress? Work => _work;
    public static IDisposable Watch(IWorkProgress? work) { _work = work; return new Unwatch(); }
    private sealed class Unwatch : IDisposable { public void Dispose() => _work = null; }
    internal static void CheckStop() { if (_work?.Cancelled == true) throw new OperationCanceledException("Cancelled"); }

    internal static TimeSpan Silence = TimeSpan.FromSeconds(90);      // a download that brings nothing for so long is over (the time limit of HttpClient ends with the headers)

    internal static T Await<T>(Func<CancellationToken, Task<T>> start, bool stoppable, TimeSpan? limit = null)
    {
        var stop = new CancellationTokenSource(); var clock = System.Diagnostics.Stopwatch.StartNew();
        var t = Task.Run(() => start(stop.Token));
        while (Task.WaitAny(new Task[] { t }, 100) < 0)
        {
            bool cancelled = stoppable && _work?.Cancelled == true;
            if (!cancelled && !(clock.Elapsed > limit)) continue;
            stop.Cancel(); _ = t.ContinueWith(x => _ = x.Exception, TaskContinuationOptions.OnlyOnFaulted);
            if (cancelled) throw new OperationCanceledException("Cancelled");
            throw new OnlineException("The connection to the online drive was lost", offline: true);
        }
        return t.GetAwaiter().GetResult();
    }

    internal static void Pause(TimeSpan time, bool stoppable)
    {
        if (!stoppable || _work == null) { Wait(time); return; }
        for (var t = System.Diagnostics.Stopwatch.StartNew(); t.Elapsed < time;) { CheckStop(); Thread.Sleep(200); }
    }

    internal static string Text(HttpResponseMessage r) => Await(ct => r.Content.ReadAsStringAsync(ct), false, Silence);
    internal static byte[] Bytes(HttpResponseMessage r) => Await(ct => r.Content.ReadAsByteArrayAsync(ct), false, Silence);

    internal static string SafeName(string name)
    {
        if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0) throw new OnlineException("Cannot use this name on disk: " + name);
        return name;
    }
}
