using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Twin;

// Finds files with the same contents and reads as little as it can: files of one size, of those the ones with the same first and last 64 KB, of those the ones
// with the same SHA-256. The groups with the most to free come first. Two names of one file (hard links) are not copies. No window; files that must not be read
// (online-only) are left out by the caller. Tests: tests/DuplicateFinderTests.cs.
internal sealed class DuplicateFinder(Func<Entry, string> pathOf, CancellationToken stop)
{
    public const int Edge = 64 * 1024;
    private const int Block = 1024 * 1024, AtOnce = 4;

    private enum Stage { Listing, Edges, Contents }
    private volatile Stage _stage;
    private long _done, _total;
    private int _unread;

    public int Unread => _unread;      // files that could not be read, or changed meanwhile
    public string Progress => (_stage, Interlocked.Read(ref _done), Interlocked.Read(ref _total)) switch
    {
        (Stage.Listing, var n, _) => $"Looking for files… {n:N0}",
        (Stage.Edges, var n, var all) => $"Comparing {all:N0} files of the same size… {Percent(n, all)}",
        var (_, n, all) => $"Comparing contents… {Percent(n, all)}",
    };
    private static string Percent(long n, long all) => (all == 0 ? 100 : Math.Min(100, n * 100 / all)) + " %";

    // found: one group of two or more, its files numbered (Entry.Group). Throws when it is stopped.
    public void Find(IEnumerable<Entry> files, Action<IReadOnlyList<Entry>> found)
    {
        var sizes = new Dictionary<long, List<Entry>>();
        foreach (var e in files)
        {
            stop.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _done);
            if (e.Size <= 0) continue;
            if (!sizes.TryGetValue(e.Size, out var l)) sizes[e.Size] = l = new(1);
            l.Add(e);
        }

        var same = sizes.Values.Where(l => l.Count > 1).SelectMany(l => l).ToList();
        Begin(Stage.Edges, same.Count);
        var edges = Each(same, e => { var r = Read(e, Edges); Interlocked.Increment(ref _done); return r; });
        var seen = new HashSet<(uint, ulong)>();      // a file by its number on the volume (0 = the file system has none)
        var alike = Enumerable.Range(0, same.Count).Where(i => edges[i] is { } r && (r.Id.Item2 == 0 || seen.Add(r.Id)))
            .GroupBy(i => (same[i].Size, edges[i]!.Value.Hash), i => same[i]).Select(g => g.ToList()).Where(g => g.Count > 1)
            .OrderByDescending(g => g[0].Size * (g.Count - 1)).ToList();

        Begin(Stage.Contents, alike.Sum(g => g[0].Size > 2 * Edge ? g[0].Size * g.Count : 0));
        int number = 0;
        foreach (var g in alike)
        {
            if (g[0].Size <= 2 * Edge) { Found(g); continue; }      // (the first and the last part are all of it)
            var whole = Each(g, e => Read(e, Whole));
            foreach (var copies in Enumerable.Range(0, g.Count).Where(i => whole[i] != null).GroupBy(i => whole[i]!.Value.Hash, i => g[i]).Select(c => c.ToList()).Where(c => c.Count > 1)) Found(copies);
        }

        void Found(List<Entry> copies)
        {
            stop.ThrowIfCancellationRequested();
            number++;
            foreach (var e in copies) e.Group = number;
            found(copies);
        }
    }

    private void Begin(Stage stage, long total) { Interlocked.Exchange(ref _done, 0); Interlocked.Exchange(ref _total, total); _stage = stage; }

    private T[] Each<T>(List<Entry> files, Func<Entry, T> read)
    {
        var l = new T[files.Count];
        Parallel.For(0, files.Count, new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = stop }, i => { if (!stop.IsCancellationRequested) l[i] = read(files[i]); });
        stop.ThrowIfCancellationRequested();
        return l;
    }

    // Null: it cannot be read, or has another size than it was listed with.
    private ((uint, ulong) Id, string Hash)? Read(Entry e, Action<FileStream, IncrementalHash> part)
    {
        try
        {
            using var f = new FileStream(pathOf(e), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            if (f.Length == e.Size)
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                part(f, hash);
                return (IdOf(f.SafeFileHandle), Convert.ToBase64String(hash.GetHashAndReset()));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        Interlocked.Increment(ref _unread);
        return null;
    }

    private static void Edges(FileStream f, IncrementalHash hash)
    {
        var b = new byte[Edge];
        hash.AppendData(b, 0, f.ReadAtLeast(b, Edge, false));
        if (f.Length <= Edge) return;
        f.Position = Math.Max(Edge, f.Length - Edge);
        hash.AppendData(b, 0, f.ReadAtLeast(b, Edge, false));
    }

    private void Whole(FileStream f, IncrementalHash hash)
    {
        var b = System.Buffers.ArrayPool<byte>.Shared.Rent(Block);
        try
        {
            for (int n; !stop.IsCancellationRequested && (n = f.Read(b, 0, Block)) > 0; Interlocked.Add(ref _done, n)) hash.AppendData(b, 0, n);
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(b); }
    }

    private static (uint, ulong) IdOf(SafeFileHandle f) => GetFileInformationByHandle(f, out var i) ? (i.Volume, (ulong)i.IndexHigh << 32 | i.IndexLow) : default;

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct FileInfoByHandle
    {
        public uint Attributes; public long Created, Accessed, Written; public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetFileInformationByHandle(SafeFileHandle f, out FileInfoByHandle info);
}
