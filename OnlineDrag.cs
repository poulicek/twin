using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using IDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Twin;

// The data object of a drag that starts on OneDrive items. It offers
//   - "Twin.OnlineItems": the online paths, so another Twin panel moves / copies them on the server;
//   - FileGroupDescriptorW + FileContents: virtual files, so Explorer, Outlook and other programs download them when they are dropped
//     (a file is fetched only when the target asks for its contents; folders are listed when the target asks for the descriptors).
internal sealed class OnlineData : IDataObject
{
    public readonly record struct Src(string Path, bool IsDir, DateTime Time, long Size);

    public const string ItemsFormat = "Twin.OnlineItems";
    private static readonly short CfItems = Cf(ItemsFormat), CfDesc = Cf("FileGroupDescriptorW"), CfContents = Cf("FileContents");

    // replaced by the diagnostic (--onlinedrag), which has no OneDrive
    public static Func<string, List<Entry>> ListDir = p => OnlineServices.Of(p).Read(p, null);
    public static Func<string, Stream> Open = p => OnlineServices.Of(p).OpenRead(p);

    private readonly List<Src> _roots;
    private List<(string Rel, Src Item)>? _files;      // every file and folder with its path below the dragged items

    // Other sources use the same virtual files (an archive: ZipDrag in PaneView.Mouse.cs): they give their own list / contents / join / leaf and do not offer the private list
    // (it names OneDrive items).
    private readonly Func<string, List<Entry>> _list; private readonly Func<string, Stream> _open;
    private readonly Func<string, string, string> _join; private readonly Func<string, string> _leaf; private readonly bool _online;

    public OnlineData(List<Src> roots, Func<string, List<Entry>>? list = null, Func<string, Stream>? open = null, Func<string, string, string>? join = null, Func<string, string>? leaf = null)
    {
        _roots = roots; _online = list == null;
        _list = list ?? ListDir; _open = open ?? Open; _join = join ?? OnlinePath.Join; _leaf = leaf ?? OnlinePath.Leaf;
    }

    private const int DV_E_FORMATETC = unchecked((int)0x80040064), DV_E_TYMED = unchecked((int)0x80040069), E_NOTIMPL = unchecked((int)0x80004001),
        OLE_E_ADVISENOTSUPPORTED = unchecked((int)0x80040003), DATA_S_SAMEFORMATETC = 0x00040130;
    private const TYMED Global = TYMED.TYMED_HGLOBAL, Stream = TYMED.TYMED_ISTREAM;

    private static short Cf(string name) => (short)RegisterClipboardFormat(name);

    // ---- reading the private format (the target may be another Twin window) ----------------------------------------------
    public static List<(string Path, bool IsDir)> ReadItems(IntPtr data)
    {
        var res = new List<(string, bool)>();
        try
        {
            var com = (IDataObject)Marshal.GetObjectForIUnknown(data);
            var f = new FORMATETC { cfFormat = CfItems, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = Global };
            if (com.QueryGetData(ref f) != 0) return res;
            com.GetData(ref f, out var m);
            try
            {
                var p = GlobalLock(m.unionmember);
                try { foreach (var line in (Marshal.PtrToStringUni(p) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)) if (line.Length > 2) res.Add((line[2..], line[0] == 'D')); }
                finally { GlobalUnlock(m.unionmember); }
            }
            finally { ReleaseStgMedium(ref m); }
        }
        catch { res.Clear(); }
        return res;
    }

    // ---- IDataObject -----------------------------------------------------------------------------------------------------
    public void GetData(ref FORMATETC format, out STGMEDIUM medium)
    {
        medium = default;
        if (format.cfFormat == CfItems && (format.tymed & Global) != 0 && _online)
        {
            var text = string.Join("\n", _roots.Select(r => (r.IsDir ? "D|" : "F|") + r.Path)) + "\0";
            medium = new STGMEDIUM { tymed = Global, unionmember = Marshal.StringToHGlobalUni(text) };
            return;
        }
        if (format.cfFormat == CfDesc && (format.tymed & Global) != 0) { medium = new STGMEDIUM { tymed = Global, unionmember = Descriptors() }; return; }
        if (format.cfFormat == CfContents && (format.tymed & Stream) != 0)
        {
            var files = Files();
            int i = format.lindex;
            if (i < 0 || i >= files.Count || files[i].Item.IsDir) throw new COMException("No such item", DV_E_FORMATETC);
            var file = files[i].Item;
            medium = new STGMEDIUM { tymed = Stream, unionmember = Marshal.GetComInterfaceForObject<ContentStream, IStream>(new ContentStream(() => _open(file.Path), file.Size)) };
            return;
        }
        throw new COMException("Format not offered", DV_E_FORMATETC);
    }

    public void GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) => throw new COMException("", E_NOTIMPL);

    public int QueryGetData(ref FORMATETC format)
    {
        if (format.cfFormat == CfItems && !_online) return DV_E_FORMATETC;
        if (format.cfFormat == CfItems || format.cfFormat == CfDesc) return (format.tymed & Global) != 0 ? 0 : DV_E_TYMED;
        if (format.cfFormat == CfContents) return (format.tymed & Stream) != 0 ? 0 : DV_E_TYMED;
        return DV_E_FORMATETC;
    }

    public int GetCanonicalFormatEtc(ref FORMATETC formatIn, out FORMATETC formatOut) { formatOut = formatIn; formatOut.ptd = IntPtr.Zero; return DATA_S_SAMEFORMATETC; }

    public void SetData(ref FORMATETC formatIn, ref STGMEDIUM medium, bool release) { if (release) ReleaseStgMedium(ref medium); }      // "Performed DropEffect" etc.: not needed

    public IEnumFORMATETC EnumFormatEtc(DATADIR direction)
    {
        if (direction != DATADIR.DATADIR_GET) throw new COMException("", E_NOTIMPL);
        return new FormatEnum(new[]
        {
            new FORMATETC { cfFormat = CfDesc, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = Global },
            new FORMATETC { cfFormat = CfContents, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = Stream },
            new FORMATETC { cfFormat = CfItems, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = Global },
        }.Take(_online ? 3 : 2).ToArray());
    }

    public int DAdvise(ref FORMATETC pFormatetc, ADVF advf, IAdviseSink adviseSink, out int connection) { connection = 0; return OLE_E_ADVISENOTSUPPORTED; }
    public void DUnadvise(int connection) => throw new COMException("", OLE_E_ADVISENOTSUPPORTED);
    public int EnumDAdvise(out IEnumSTATDATA enumAdvise) { enumAdvise = null!; return OLE_E_ADVISENOTSUPPORTED; }

    // ---- the files ---------------------------------------------------------------------------------------------------------
    private List<(string Rel, Src Item)> Files()
    {
        if (_files != null) return _files;
        var all = new List<(string, Src)>();
        void Walk(string rel, Src s)
        {
            all.Add((rel, s));
            if (!s.IsDir) return;
            foreach (var e in _list(s.Path))
                Walk(rel + "\\" + e.Name, new Src(_join(s.Path, e.Name), e.IsDir, e.Time, e.Size));
        }
        foreach (var r in _roots) Walk(_leaf(r.Path), r);
        return _files = all;
    }

    // FILEGROUPDESCRIPTORW: a count, then 592-byte FILEDESCRIPTORW records
    private IntPtr Descriptors()
    {
        var files = Files();
        const int Rec = 592;
        var buf = new byte[4 + files.Count * Rec];
        BitConverter.TryWriteBytes(buf.AsSpan(0, 4), files.Count);
        for (int i = 0; i < files.Count; i++)
        {
            var (rel, s) = files[i]; var r = buf.AsSpan(4 + i * Rec, Rec);
            const uint FdAttributes = 0x4, FdFileSize = 0x40, FdWritesTime = 0x20, FdProgressUi = 0x4000;
            uint flags = FdAttributes | FdWritesTime | FdProgressUi | (!s.IsDir && s.Size >= 0 ? FdFileSize : 0);
            BitConverter.TryWriteBytes(r[0..4], flags);
            BitConverter.TryWriteBytes(r[36..40], s.IsDir ? 0x10u : 0x80u);      // directory / normal
            long ft = s.Time == default ? 0 : s.Time.ToFileTimeUtc();
            BitConverter.TryWriteBytes(r[56..64], ft);
            long size = Math.Max(0, s.IsDir ? 0 : s.Size);
            BitConverter.TryWriteBytes(r[64..68], (uint)(size >> 32)); BitConverter.TryWriteBytes(r[68..72], (uint)size);
            var name = rel.Length > 259 ? rel[..259] : rel;
            System.Text.Encoding.Unicode.GetBytes(name, r[72..]);
        }
        var h = Marshal.AllocHGlobal(buf.Length);
        Marshal.Copy(buf, 0, h, buf.Length);
        return h;
    }

    // ---- helpers -------------------------------------------------------------------------------------------------------------
    private sealed class FormatEnum(FORMATETC[] list) : IEnumFORMATETC
    {
        private int _i;
        public int Next(int celt, FORMATETC[] rgelt, int[] pceltFetched)
        {
            int n = 0;
            while (n < celt && _i < list.Length) rgelt[n++] = list[_i++];
            if (pceltFetched != null && pceltFetched.Length > 0) pceltFetched[0] = n;
            return n == celt ? 0 : 1;
        }
        public int Skip(int celt) { _i += celt; return _i <= list.Length ? 0 : 1; }
        public int Reset() { _i = 0; return 0; }
        public void Clone(out IEnumFORMATETC newEnum) => newEnum = new FormatEnum(list) { _i = _i };
    }

    // A COM stream over the contents of one file (read only). They are opened at the first read and read as the target asks: an online file
    // never goes to the disk on the way. A target that goes back gets them opened again. A failure is an error of the read, never an early end.
    [ComVisible(true)]
    public sealed class ContentStream(Func<Stream> open, long listed) : IStream
    {
        private Stream? _from;
        private long _at, _wanted, _end = -1;      // where _from is, where the target is, the length once it is known from reading

        public void Read(byte[] pv, int cb, IntPtr pcbRead)
        {
            int n = 0;
            Do(() =>
            {
                if (_end >= 0 && _wanted >= _end) return;
                if (_from == null || _wanted < _at && !_from.CanSeek) { Reopen(); }
                if (_from!.CanSeek) { _from.Position = _wanted; _at = _wanted; }
                for (var skip = new byte[1 << 16]; _at < _wanted;)
                    if (_from.Read(skip, 0, (int)Math.Min(skip.Length, _wanted - _at)) is var k && k > 0) _at += k; else { Ended(); return; }
                while (n < cb)      // (a short read means the end to some targets)
                    if (_from.Read(pv, n, cb - n) is var k && k > 0) { n += k; _at += k; _wanted += k; } else { Ended(); return; }
            });
            if (pcbRead != IntPtr.Zero) Marshal.WriteInt32(pcbRead, n);
        }

        private void Reopen() { _from?.Dispose(); _from = null; _from = open(); _at = 0; }
        private void Ended() { _end = _at; _from!.Dispose(); _from = null; }

        // Explorer shows any error; this one says that the network failed.
        private static void Do(Action act)
        {
            try { act(); }
            catch (Exception ex) { throw new COMException(ex.Message, unchecked((int)0x8007003B)); }      // ERROR_UNEXP_NET_ERR
        }

        private long Size()
        {
            if (_end >= 0) return _end;
            long size = Math.Max(0, listed);
            Do(() => { if (_from == null) Reopen(); try { size = _from!.Length; } catch (NotSupportedException) { } });
            return size;
        }

        public void Write(byte[] pv, int cb, IntPtr pcbWritten) => throw new COMException("", unchecked((int)0x80030005));      // STG_E_ACCESSDENIED
        public void Seek(long move, int origin, IntPtr newPos)
        {
            long p = origin switch { 0 => move, 1 => _wanted + move, _ => (listed >= 0 && _end < 0 ? listed : Size()) + move };
            if (p < 0) throw new COMException("", unchecked((int)0x80030019));      // STG_E_SEEKERROR
            _wanted = p;
            if (newPos != IntPtr.Zero) Marshal.WriteInt64(newPos, p);
        }
        public void SetSize(long newSize) => throw new COMException("", unchecked((int)0x80030005));
        public void CopyTo(IStream dest, long cb, IntPtr pcbRead, IntPtr pcbWritten)
        {
            var buf = new byte[1 << 17]; long read = 0, written = 0;
            var got = Marshal.AllocCoTaskMem(4); var put = Marshal.AllocCoTaskMem(4);
            try
            {
                while (cb > 0)
                {
                    Read(buf, (int)Math.Min(buf.Length, cb), got);
                    int n = Marshal.ReadInt32(got);
                    if (n <= 0) break;
                    read += n; cb -= n;
                    dest.Write(buf, n, put); written += Marshal.ReadInt32(put);
                }
            }
            finally { Marshal.FreeCoTaskMem(got); Marshal.FreeCoTaskMem(put); }
            if (pcbRead != IntPtr.Zero) Marshal.WriteInt64(pcbRead, read);
            if (pcbWritten != IntPtr.Zero) Marshal.WriteInt64(pcbWritten, written);
        }
        public void Commit(int flags) { }
        public void Revert() { }
        public void LockRegion(long offset, long cb, int lockType) => throw new COMException("", unchecked((int)0x80030001));
        public void UnlockRegion(long offset, long cb, int lockType) => throw new COMException("", unchecked((int)0x80030001));
        public void Stat(out STATSTG stat, int flags) => stat = new STATSTG { type = 2 /*STGTY_STREAM*/, cbSize = Size(), grfMode = 0 };
        public void Clone(out IStream clone) => throw new COMException("", E_NOTIMPL);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr h);
    [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref STGMEDIUM m);
}
