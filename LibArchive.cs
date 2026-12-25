using System.Runtime.InteropServices;
using System.Text;

namespace Twin;

// Reading 7z and RAR with the libarchive that Windows ships (archiveint.dll, what its tar.exe uses). Forward only: entries come in the order of the
// archive, and a file in the middle of a solid block is reached by unpacking what is before it. The archive is read through our own stream, so a stop
// is noticed while the library works (it keeps asking for the next piece) and the place in the file says how far it is. No passwords: the library cannot.
internal sealed class LibArchive : IDisposable
{
    private const string Dll = "archiveint.dll";
    private const int Eof = 1, Warn = -20, Fatal = -30;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint ReadCall(nint archive, nint data, out nint buffer);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate long SeekCall(nint archive, nint data, long offset, int whence);

    [DllImport(Dll)] private static extern nint archive_read_new();
    [DllImport(Dll)] private static extern int archive_read_free(nint a);
    [DllImport(Dll)] private static extern int archive_read_support_format_rar(nint a);
    [DllImport(Dll)] private static extern int archive_read_support_format_rar5(nint a);
    [DllImport(Dll)] private static extern int archive_read_support_format_7zip(nint a);
    [DllImport(Dll)] private static extern int archive_read_set_read_callback(nint a, ReadCall call);
    [DllImport(Dll)] private static extern int archive_read_set_seek_callback(nint a, SeekCall call);
    [DllImport(Dll)] private static extern int archive_read_set_callback_data(nint a, nint data);
    [DllImport(Dll)] private static extern int archive_read_open1(nint a);
    [DllImport(Dll)] private static extern int archive_read_next_header(nint a, out nint entry);
    [DllImport(Dll)] private static extern nint archive_read_data(nint a, ref byte buffer, nint size);
    [DllImport(Dll)] private static extern nint archive_error_string(nint a);
    [DllImport(Dll)] private static extern nint archive_entry_pathname_w(nint e);
    [DllImport(Dll)] private static extern nint archive_entry_pathname(nint e);
    [DllImport(Dll)] private static extern long archive_entry_size(nint e);
    [DllImport(Dll)] private static extern long archive_entry_mtime(nint e);
    [DllImport(Dll)] private static extern int archive_entry_mtime_is_set(nint e);
    [DllImport(Dll)] private static extern ushort archive_entry_filetype(nint e);
    [DllImport(Dll)] private static extern int archive_entry_is_encrypted(nint e);

    // Is there a library that knows these formats? (An older Windows may have none, or one without them: the archives are then ordinary files.)
    public static bool Available { get; } = Probe();
    private static bool Probe()
    {
        if (!NativeLibrary.TryLoad(Path.Combine(Environment.SystemDirectory, Dll), out var lib)) return false;
        return new[] { "archive_read_support_format_7zip", "archive_read_support_format_rar", "archive_read_support_format_rar5", "archive_entry_is_encrypted" }.All(n => NativeLibrary.TryGetExport(lib, n, out _));
    }

    public const string NoPassword = "Password-protected archives are not supported";

    public readonly record struct Header(string Name, long Length, DateTime Time, bool IsDir, bool IsFile, bool Encrypted);

    private readonly FileStream _file;
    private readonly byte[] _in = GC.AllocateArray<byte>(1 << 16, pinned: true);
    private readonly ReadCall _read; private readonly SeekCall _seek;      // (held: the library keeps the pointers)
    private nint _a;
    private Exception? _broken;      // what a callback ran into; nothing may be thrown through the library

    public Func<bool>? Stop;      // asked before each piece of the archive file
    public Action<long, long>? At;      // the place in the archive file, and its length

    public LibArchive(string path)
    {
        _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        _read = Read; _seek = Seek;
        _a = archive_read_new();
        archive_read_support_format_rar(_a); archive_read_support_format_rar5(_a); archive_read_support_format_7zip(_a);
        archive_read_set_read_callback(_a, _read);
        archive_read_set_seek_callback(_a, _seek);
        archive_read_set_callback_data(_a, 0);      // without it the library reads through a null pointer
        try { Check(archive_read_open1(_a)); } catch { Dispose(); throw; }
    }

    private nint Read(nint archive, nint data, out nint buffer)
    {
        buffer = Marshal.UnsafeAddrOfPinnedArrayElement(_in, 0);
        try
        {
            if (Stop?.Invoke() == true) { _broken = new OperationCanceledException("Cancelled"); return Fatal; }
            int n = _file.Read(_in);
            At?.Invoke(_file.Position, _file.Length);
            return n;
        }
        catch (Exception ex) { _broken = ex; return Fatal; }
    }

    private long Seek(nint archive, nint data, long offset, int whence)
    {
        try { return _file.Seek(offset, (SeekOrigin)whence); }
        catch (Exception ex) when (ex is IOException or ArgumentException) { return Fatal; }      // (a damaged archive points anywhere)
    }

    private void Check(long result)
    {
        if (result >= Warn) return;
        if (_broken is { } b) throw b;
        var why = Marshal.PtrToStringAnsi(archive_error_string(_a)) ?? "";
        throw new InvalidDataException(why.Contains("ncrypt") ? NoPassword : why.Length > 0 ? "Damaged in the archive (" + why + ")" : "Damaged in the archive");
    }

    // The next entry; false at the end.
    public bool Next(out Header header)
    {
        header = default;
        int r = archive_read_next_header(_a, out var e);
        if (_broken is { } b) throw b;
        if (r == Eof) return false;
        Check(r);
        var wide = archive_entry_pathname_w(e);
        var name = wide != 0 ? Marshal.PtrToStringUni(wide)! : Plain(archive_entry_pathname(e));      // (a name the library cannot convert: as in ZIPs)
        int type = archive_entry_filetype(e) & 0xF000;
        var time = archive_entry_mtime_is_set(e) != 0 ? Time(archive_entry_mtime(e)) : new DateTime(1980, 1, 1);
        header = new(name, archive_entry_size(e), time, type == 0x4000, type == 0x8000, archive_entry_is_encrypted(e) != 0);
        return true;
    }

    private static DateTime Time(long unix)
    {
        try { return DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime; } catch (ArgumentOutOfRangeException) { return new DateTime(1980, 1, 1); }
    }

    private static unsafe string Plain(nint bytes) =>
        bytes == 0 ? "" : ZipNames.Any.GetString(MemoryMarshal.CreateReadOnlySpanFromNullTerminated((byte*)bytes));

    // Bytes of the entry Next stopped at; 0 at its end.
    public int Data(Span<byte> into)
    {
        if (into.Length == 0) return 0;
        long n = archive_read_data(_a, ref MemoryMarshal.GetReference(into), into.Length);
        if (_broken is { } b) throw b;
        if (n < 0) { Check(Fatal); }
        return (int)n;
    }

    public void Dispose()
    {
        if (_a != 0) { archive_read_free(_a); _a = 0; }
        _file.Dispose();
    }
}
