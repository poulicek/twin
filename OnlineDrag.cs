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
    public static Func<string, string> Download = p => OnlineServices.Of(p).CopyToDrag(p);

    private readonly List<Src> _roots;
    private List<(string Rel, Src Item)>? _files;      // every file and folder with its path below the dragged items

    // Other sources use the same virtual files (an archive: ZipDrag in PaneView.Mouse.cs): they give their own list / copy / join / leaf, do not offer the private list
    // (it names OneDrive items) and keep the copy they hand out (`own` = the file is deleted after it was read).
    private readonly Func<string, List<Entry>> _list; private readonly Func<string, string> _download;
    private readonly Func<string, string, string> _join; private readonly Func<string, string> _leaf; private readonly bool _online;

    public OnlineData(List<Src> roots, Func<string, List<Entry>>? list = null, Func<string, string>? download = null, Func<string, string, string>? join = null, Func<string, string>? leaf = null)
    {
        _roots = roots; _online = list == null;
        _list = list ?? ListDir; _download = download ?? Download; _join = join ?? OnlinePath.Join; _leaf = leaf ?? OnlinePath.Leaf;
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
            string temp;
            try { temp = _download(files[i].Item.Path); } catch (Exception ex) { throw new COMException(ex.Message, E_NOTIMPL); }
            var fs = new FileStream(temp, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, _online ? FileOptions.DeleteOnClose : FileOptions.None);
            medium = new STGMEDIUM { tymed = Stream, unionmember = Marshal.GetComInterfaceForObject<FileIStream, IStream>(new FileIStream(fs)) };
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

    // A COM stream over the downloaded temp file (read only).
    [ComVisible(true)]
    public sealed class FileIStream(FileStream fs) : IStream
    {
        public void Read(byte[] pv, int cb, IntPtr pcbRead)
        {
            int n = fs.Read(pv, 0, cb);
            if (pcbRead != IntPtr.Zero) Marshal.WriteInt32(pcbRead, n);
        }
        public void Write(byte[] pv, int cb, IntPtr pcbWritten) => throw new COMException("", unchecked((int)0x80030005));      // STG_E_ACCESSDENIED
        public void Seek(long move, int origin, IntPtr newPos)
        {
            long p = fs.Seek(move, (SeekOrigin)origin);
            if (newPos != IntPtr.Zero) Marshal.WriteInt64(newPos, p);
        }
        public void SetSize(long newSize) => throw new COMException("", unchecked((int)0x80030005));
        public void CopyTo(IStream dest, long cb, IntPtr pcbRead, IntPtr pcbWritten)
        {
            var buf = new byte[81920]; long read = 0, written = 0;
            while (cb > 0)
            {
                int n = fs.Read(buf, 0, (int)Math.Min(buf.Length, cb));
                if (n <= 0) break;
                read += n; cb -= n;
                var w = Marshal.AllocCoTaskMem(4);
                try { dest.Write(buf, n, w); written += Marshal.ReadInt32(w); } finally { Marshal.FreeCoTaskMem(w); }
            }
            if (pcbRead != IntPtr.Zero) Marshal.WriteInt64(pcbRead, read);
            if (pcbWritten != IntPtr.Zero) Marshal.WriteInt64(pcbWritten, written);
        }
        public void Commit(int flags) { }
        public void Revert() { }
        public void LockRegion(long offset, long cb, int lockType) => throw new COMException("", unchecked((int)0x80030001));
        public void UnlockRegion(long offset, long cb, int lockType) => throw new COMException("", unchecked((int)0x80030001));
        public void Stat(out STATSTG stat, int flags)
        {
            stat = new STATSTG { type = 2 /*STGTY_STREAM*/, cbSize = fs.Length, grfMode = 0 };
        }
        public void Clone(out IStream clone) => throw new COMException("", E_NOTIMPL);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr h);
    [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref STGMEDIUM m);
}
