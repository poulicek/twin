using System.IO.Compression;

namespace Twin;

// One thing in an archive. Name: '/' separated, a folder's ends with '/'. Index: its place in the archive. Crc: null where the reader checks itself.
internal sealed record ArchiveItem(string Name, long Length, DateTime Time, int Index, uint? Crc);

// An archive opened for reading, whatever its format: the list, and the content of one item. Streams are read one at a time; taking them in the
// order of Index reads the archive once.
internal abstract class ArchiveSource : IDisposable
{
    public abstract IReadOnlyList<ArchiveItem> Items { get; }
    public abstract Stream Open(ArchiveItem item);
    public abstract void Dispose();

    // How far the work is: false = the caller counts the bytes it writes; true = the source says it itself (a solid block is unpacked
    // for a long while before the first byte of the wanted file arrives). Cancel stops it in both cases.
    public virtual bool Watch(IWorkProgress? progress) => false;

    // Some tools write backslashes, some "./" before every name.
    protected static string Clean(string name)
    {
        var n = name.Replace('\\', '/');
        while (n.StartsWith("./")) n = n[2..];
        return n;
    }
}

internal sealed class ZipSource : ArchiveSource
{
    private readonly ZipArchive _za; private readonly List<ArchiveItem> _items;
    public ZipSource(ZipArchive za)
    {
        _za = za;
        _items = za.Entries.Select((e, i) => new ArchiveItem(Clean(e.FullName), e.Length, e.LastWriteTime.LocalDateTime, i, e.Crc32)).ToList();
    }
    public override IReadOnlyList<ArchiveItem> Items => _items;
    public override Stream Open(ArchiveItem item) => _za.Entries[item.Index].Open();
    public override void Dispose() => _za.Dispose();
}

// 7z and RAR (LibArchive). Reaching an item behind the one last read means starting over.
internal sealed class PackedSource : ArchiveSource
{
    private sealed record Listing(string Path, long Length, DateTime Written, List<ArchiveItem> Items, HashSet<int> Locked);
    private static Listing? _last;      // the list of the archive read last: listing a large solid RAR unpacks it

    private readonly string _path; private readonly Listing _list;
    private LibArchive? _reader; private int _at = -1; private IWorkProgress? _progress;

    public PackedSource(string path) { _path = path; _list = ListOf(path); }

    private static Listing ListOf(string path)
    {
        var file = new FileInfo(path); long length = file.Length; var written = file.LastWriteTimeUtc;
        if (_last is { } l && l.Length == length && l.Written == written && string.Equals(l.Path, path, StringComparison.OrdinalIgnoreCase)) return l;
        var items = new List<ArchiveItem>(); var locked = new HashSet<int>();
        using var r = new LibArchive(path);
        for (int i = 0; r.Next(out var h); i++)
        {
            var name = Clean(h.Name).TrimEnd('/');
            if (name.Length == 0 || !h.IsDir && !h.IsFile) continue;      // (links and the like: there is nothing to copy)
            items.Add(new(h.IsDir ? name + "/" : name, h.IsDir ? 0 : h.Length, h.Time, i, null));
            if (h.Encrypted) locked.Add(i);
        }
        return _last = new(path, length, written, items, locked);
    }

    public override IReadOnlyList<ArchiveItem> Items => _list.Items;

    public override bool Watch(IWorkProgress? progress) { _progress = progress; return true; }

    public override Stream Open(ArchiveItem item)
    {
        if (_list.Locked.Contains(item.Index)) throw new InvalidDataException(LibArchive.NoPassword);
        if (_reader == null || item.Index <= _at)
        {
            _reader?.Dispose(); _reader = null; _at = -1;
            _reader = new LibArchive(_path) { Stop = () => _progress?.Cancelled == true };
        }
        _reader.At = null;      // (the headers are found all over the file)
        while (_at < item.Index)
        {
            if (_progress?.Cancelled == true) throw new OperationCanceledException("Cancelled");
            if (!_reader.Next(out _)) throw new InvalidDataException("Damaged in the archive");
            _at++;
        }
        _reader.At = (done, total) => _progress?.Report(done, total);
        return new Content(_reader);
    }

    public override void Dispose() => _reader?.Dispose();

    private sealed class Content(LibArchive reader) : Stream
    {
        public override int Read(byte[] buffer, int offset, int count) => reader.Data(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer) => reader.Data(buffer);
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }
    }
}
