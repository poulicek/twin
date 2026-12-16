using System.Buffers.Binary;

namespace Twin;

// The list at the end of an archive that says which files it holds and where each starts (the "central directory"). Changing an archive in
// place means: the new files go behind the list, then a new list is written behind them; the old one stays inside as a small gap (a list that
// was overwritten would be lost if the computer stopped there). `Restore` cuts off what was added; `Mend` does the same for an archive found unfinished.
// Once the new list is there, the end mark of the old one is wiped (`Retire`): so an archive with a complete old list inside is an unfinished one, never
// a finished one that was damaged later.
internal sealed class ZipIndex
{
    public sealed class Record
    {
        public byte[] Raw = Array.Empty<byte>();
        private int _wide = -1;      // where the 64-bit offset is in Raw (archives over 4 GB); -1 = the normal 32-bit one counts
        public long Offset
        {
            get => _wide >= 0 ? BinaryPrimitives.ReadInt64LittleEndian(Raw.AsSpan(_wide)) : BinaryPrimitives.ReadUInt32LittleEndian(Raw.AsSpan(42));
            set { if (_wide >= 0) BinaryPrimitives.WriteInt64LittleEndian(Raw.AsSpan(_wide), value); else BinaryPrimitives.WriteUInt32LittleEndian(Raw.AsSpan(42), checked((uint)value)); }      // offsets only ever get smaller
        }

        public static Record At(byte[] list, int at)
        {
            if (at + 46 > list.Length || BinaryPrimitives.ReadUInt32LittleEndian(list.AsSpan(at)) != 0x02014b50) throw Damaged();
            int U16(int i) => BinaryPrimitives.ReadUInt16LittleEndian(list.AsSpan(at + i));
            uint U32(int i) => BinaryPrimitives.ReadUInt32LittleEndian(list.AsSpan(at + i));
            int name = U16(28), extra = U16(30), size = 46 + name + extra + U16(32);
            if (at + size > list.Length) throw Damaged();
            if (U16(34) is not (0 or 0xFFFF)) throw new IOException("Archives split into several files cannot be changed");
            var r = new Record { Raw = list[at..(at + size)] };
            if (U32(42) != uint.MaxValue) return r;
            for (int i = 46 + name, end = i + extra; i + 4 <= end; i += 4 + BinaryPrimitives.ReadUInt16LittleEndian(r.Raw.AsSpan(i + 2)))
            {
                if (BinaryPrimitives.ReadUInt16LittleEndian(r.Raw.AsSpan(i)) != 1) continue;
                int wide = i + 4 + (U32(24) == uint.MaxValue ? 8 : 0) + (U32(20) == uint.MaxValue ? 8 : 0);
                if (wide + 8 > end) throw Damaged();
                r._wide = wide; return r;
            }
            return r;      // exactly 4 GB - 1, without the extra field
        }
    }

    public List<Record> Records { get; private set; } = new();
    public long Start { get; private set; }      // where the list begins = where the files end
    private long _end, _mark;      // the length of the archive; where its end mark is
    private byte[] _empty = Array.Empty<byte>();      // the whole list of an archive without files
    private byte[] _comment = Array.Empty<byte>();

    private static InvalidDataException Damaged() => new("The archive is damaged or of an unknown kind, it was not changed");

    public static ZipIndex Read(Stream s)
    {
        int size = (int)Math.Min(s.Length, 22 + 65535 + 20);      // the end mark may be followed by a comment; 20 = the pointer to its 64-bit version, right before it
        var end = new byte[size]; long at = s.Length - size;
        s.Position = at; s.ReadExactly(end);
        int e = size - 22;
        while (e >= 0 && !(BinaryPrimitives.ReadUInt32LittleEndian(end.AsSpan(e)) == 0x06054b50 && e + 22 + BinaryPrimitives.ReadUInt16LittleEndian(end.AsSpan(e + 20)) <= size)) e--;
        if (e < 0) throw Damaged();
        int U16(int i) => BinaryPrimitives.ReadUInt16LittleEndian(end.AsSpan(e + i));
        if (U16(4) is not (0 or 0xFFFF)) throw new IOException("Archives split into several files cannot be changed");
        long count = U16(10), length = BinaryPrimitives.ReadUInt32LittleEndian(end.AsSpan(e + 12)), start = BinaryPrimitives.ReadUInt32LittleEndian(end.AsSpan(e + 16));
        if (e >= 20 && BinaryPrimitives.ReadUInt32LittleEndian(end.AsSpan(e - 20)) == 0x07064b50)
        {
            long wide = BinaryPrimitives.ReadInt64LittleEndian(end.AsSpan(e - 20 + 8));
            if (wide < 0 || wide + 56 > s.Length) throw Damaged();
            var w = new byte[56]; s.Position = wide; s.ReadExactly(w);
            if (BinaryPrimitives.ReadUInt32LittleEndian(w) != 0x06064b50) throw Damaged();
            count = BinaryPrimitives.ReadInt64LittleEndian(w.AsSpan(32)); length = BinaryPrimitives.ReadInt64LittleEndian(w.AsSpan(40)); start = BinaryPrimitives.ReadInt64LittleEndian(w.AsSpan(48));
        }
        if (start < 0 || length < 0 || start + length > at + e || s.Length - start > int.MaxValue) throw Damaged();
        var ix = new ZipIndex { Start = start, _end = s.Length, _mark = at + e, _comment = end[(e + 22)..(e + 22 + U16(20))] };
        var list = new byte[length]; s.Position = start; s.ReadExactly(list);
        for (int i = 0, n = 0; n < count; n++) { var r = Record.At(list, i); if (r.Offset < 0 || r.Offset >= start) throw Damaged(); ix.Records.Add(r); i += r.Raw.Length; }
        if (ix.Records.Count == 0 && start == ix._mark) { ix._empty = new byte[s.Length - start]; s.Position = start; s.ReadExactly(ix._empty); }
        return ix;
    }

    // Where new files go. An empty archive is only a list: nothing can be lost, and some programs take a file that begins with one for empty.
    public long Room(Stream s) { if (_empty.Length > 0) s.SetLength(Start); return s.Length; }

    // The records of a list (without the end mark).
    public static List<Record> Parse(byte[] list)
    {
        var records = new List<Record>();
        for (int i = 0; i + 4 <= list.Length && BinaryPrimitives.ReadUInt32LittleEndian(list.AsSpan(i)) == 0x02014b50; i += records[^1].Raw.Length) records.Add(Record.At(list, i));
        return records;
    }

    // The archive as it was when the list was read (everything new is behind it).
    public void Restore(Stream s) { if (_empty.Length > 0) { s.Position = Start; s.Write(_empty); } s.SetLength(_end); s.Flush(); }

    // The old list does not count any more (the new one is safely on the disk).
    public void Retire(Stream s) { if (_empty.Length > 0) return; try { s.Position = _mark; s.Write(new byte[4]); s.Flush(); } catch (IOException) { } }

    // An archive that cannot be opened because adding to it was cut off (a crash, no power, the drive was pulled out): its last complete list is
    // still inside, followed by the files that were being added. Those are cut off. False when that is not what happened; then nothing is changed.
    public static bool Mend(string zip)
    {
        try
        {
            var id = (zip, File.GetLastWriteTimeUtc(zip), new FileInfo(zip).Length);
            if (id == _hopeless) return false;
            if (Unfinished(zip) is not { } end) { _hopeless = id; return false; }
            using var s = new FileStream(zip, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            if (s.Length != id.Length) return false;
            s.SetLength(end); s.Flush(true); return true;
        }
        catch { return false; }
    }
    private static (string, DateTime, long)? _hopeless;      // the search reads the whole file: once is enough

    // Where the complete list inside ends, or null.
    private static long? Unfinished(string zip)
    {
        using var s = new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.Read);
        var buf = new byte[(1 << 20) + 3];
        for (long to = s.Length; to > 0; to -= 1 << 20)
        {
            long from = Math.Max(0, to - (1 << 20)); int n = (int)(Math.Min(to + 3, s.Length) - from);      // (3: a mark across two blocks)
            s.Position = from; s.ReadExactly(buf, 0, n);
            for (int i = n; (i = buf.AsSpan(0, i).LastIndexOf("PK\x5\x6"u8)) >= 0;)
                if (Complete(s, from + i) is { } end)
                {
                    var next = new byte[4]; s.Position = end;
                    if (end + 4 > s.Length) return null;
                    s.ReadExactly(next);
                    if (!next.AsSpan().SequenceEqual("PK\x3\x4"u8) && next.Any(b => b != 0)) return null;      // (zeros: what did not reach the disk)
                    return end;
                }
        }
        return null;
    }

    // The end mark at `at` closes a complete list that stands right before it: where the archive ended then.
    private static long? Complete(FileStream s, long at)
    {
        byte[] Get(long from, long size) { var b = new byte[size]; s.Position = from; s.ReadExactly(b); return b; }
        if (at + 22 > s.Length) return null;
        var e = Get(at, 22); long count = BinaryPrimitives.ReadUInt16LittleEndian(e.AsSpan(10)), length = BinaryPrimitives.ReadUInt32LittleEndian(e.AsSpan(12)), start = BinaryPrimitives.ReadUInt32LittleEndian(e.AsSpan(16)), stop = at;
        if (at >= 76 && Get(at - 76, 76) is var w && BinaryPrimitives.ReadUInt32LittleEndian(w) == 0x06064b50 && BinaryPrimitives.ReadUInt32LittleEndian(w.AsSpan(56)) == 0x07064b50)
        {
            count = BinaryPrimitives.ReadInt64LittleEndian(w.AsSpan(32)); length = BinaryPrimitives.ReadInt64LittleEndian(w.AsSpan(40)); start = BinaryPrimitives.ReadInt64LittleEndian(w.AsSpan(48)); stop = at - 76;
        }
        long end = at + 22 + BinaryPrimitives.ReadUInt16LittleEndian(e.AsSpan(20));
        if (start < 0 || length < 0 || length > int.MaxValue || start + length != stop || end > s.Length) return null;
        try { var list = Parse(Get(start, length)); return list.Count == count && list.Sum(r => (long)r.Raw.Length) == length && list.All(r => r.Offset >= 0 && r.Offset < start) ? end : null; } catch { return null; }
    }

    // The archive now holds these files and ends with the list at `start`.
    public void Write(Stream s, List<Record> records, long start)
    {
        using var m = new MemoryStream();
        foreach (var r in records) m.Write(r.Raw);
        long length = m.Length; int count = records.Count;
        void Put(long value, int bytes) { for (int i = 0; i < bytes; i++) m.WriteByte((byte)(value >> (8 * i))); }
        if (count >= 0xFFFF || length >= uint.MaxValue || start >= uint.MaxValue)
        {
            Put(0x06064b50, 4); Put(44, 8); Put(45, 2); Put(45, 2); Put(0, 4); Put(0, 4); Put(count, 8); Put(count, 8); Put(length, 8); Put(start, 8);
            Put(0x07064b50, 4); Put(0, 4); Put(start + length, 8); Put(1, 4);
        }
        Put(0x06054b50, 4); Put(0, 4); Put(Math.Min(count, 0xFFFF), 2); Put(Math.Min(count, 0xFFFF), 2); Put(Math.Min(length, uint.MaxValue), 4); Put(Math.Min(start, uint.MaxValue), 4);
        Put(_comment.Length, 2); m.Write(_comment);
        s.Position = start; m.WriteTo(s); s.SetLength(s.Position); s.Flush();
        Records = records; Start = start; _end = s.Length;
    }

    // Takes files out: what follows moves down over them. Stopped on the way, the archive stays complete: a file whose data is still untouched stays
    // in it (unless `replaced`: then there is a newer one). Returns false when it was stopped.
    public bool Remove(Stream s, HashSet<Record> gone, Meter meter, bool replaced = false)
    {
        var blocks = Records.GroupBy(r => r.Offset).OrderBy(g => g.Key).Select(g => (From: g.Key, Records: g.ToList())).ToList();
        long End(int i) => i + 1 < blocks.Count ? blocks[i + 1].From : Start;
        bool Dead(int i) => blocks[i].Records.All(gone.Contains);
        int first = Enumerable.Range(0, blocks.Count).FirstOrDefault(Dead, -1);
        if (first < 0) { Write(s, Records.Where(r => !gone.Contains(r)).ToList(), Start); return true; }
        var head = new byte[4];
        for (int i = first; i < blocks.Count; i++) { s.Position = blocks[i].From; if (s.ReadAtLeast(head, 4, false) < 4 || BinaryPrimitives.ReadUInt32LittleEndian(head) != 0x04034b50) throw Damaged(); }

        long to = blocks[first].From, dirty = to; bool stopped = false; var buf = new byte[1 << 20];      // dirty = everything below is overwritten
        void Finish()
        {
            var spared = blocks.Where((b, i) => Dead(i) && !replaced && b.From >= dirty).SelectMany(b => b.Records).ToHashSet();
            Write(s, Records.Where(r => !gone.Contains(r) || stopped && spared.Contains(r)).ToList(), stopped ? Start : to);
        }
        try
        {
            for (int i = first; i < blocks.Count && !stopped; i++)
            {
                if (Dead(i)) continue;
                long from = blocks[i].From, size = End(i) - from, gap = from - to;
                for (long done = 0; done < size;)
                {
                    if (meter.Cancelled && done <= gap) { stopped = true; break; }      // the file itself is still whole where it was
                    int n = (int)Math.Min(buf.Length, size - done);
                    s.Position = from + done; s.ReadExactly(buf, 0, n);
                    s.Position = to + done; s.Write(buf, 0, n);
                    done += n; dirty = to + done; meter.Add(n, stop: false);
                }
                if (stopped) break;
                foreach (var r in blocks[i].Records) r.Offset = to;
                to += size;
            }
        }
        catch { stopped = true; try { Finish(); } catch { } throw; }
        Finish();
        return !stopped;
    }

    // Files the list no longer names, but whose room is still taken (the next step is to Remove them).
    public void StillThere(IEnumerable<Record> old) => Records = Records.Concat(old).ToList();

    // How many bytes Remove will move.
    public long Moves(HashSet<Record> gone)
    {
        var dead = Records.GroupBy(r => r.Offset).Where(g => g.All(gone.Contains)).Select(g => g.Key).ToList();
        return dead.Count == 0 ? 0 : Start - dead.Min();
    }
}
