using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
namespace Twin.Tests;

// A file dragged out of Twin is read by the target straight from its source: nothing is opened before the target reads, and nothing goes to the disk.
[TestClass] public class DragStreamTests
{
    // gives at most 3 bytes at a time and cannot seek, like a connection
    private sealed class Trickle(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, 3));
    }

    private int _opened;

    private IStream Contents(Func<Stream> open, long listed)
    {
        var d = new OnlineData(new() { new(@"onedrive:\a.txt", false, DateTime.Now, listed) }, open: _ => { _opened++; return open(); });
        var f = new FORMATETC { cfFormat = (short)DataFormats.GetFormat("FileContents").Id, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = 0, tymed = TYMED.TYMED_ISTREAM };
        d.GetData(ref f, out var m);
        return (IStream)Marshal.GetObjectForIUnknown(m.unionmember);
    }

    private static string Read(IStream s, int count)
    {
        var buf = new byte[count]; var n = Marshal.AllocHGlobal(4);
        try { s.Read(buf, count, n); return System.Text.Encoding.ASCII.GetString(buf, 0, Marshal.ReadInt32(n)); }
        finally { Marshal.FreeHGlobal(n); }
    }

    [TestMethod] public void Nothing_is_opened_until_the_target_reads_and_each_read_is_filled()
    {
        var s = Contents(() => new Trickle("0123456789"u8.ToArray()), 10);
        Assert.AreEqual(0, _opened);
        Assert.AreEqual("01234567", Read(s, 8)); Assert.AreEqual("89", Read(s, 8)); Assert.AreEqual("", Read(s, 8));
        Assert.AreEqual(1, _opened);
    }

    [TestMethod] public void A_target_that_goes_back_gets_a_second_reading_and_asking_the_position_costs_nothing()
    {
        var s = Contents(() => new Trickle("0123456789"u8.ToArray()), 10);
        s.Seek(0, 2, IntPtr.Zero); s.Seek(0, 0, IntPtr.Zero);
        Assert.AreEqual(0, _opened);
        Assert.AreEqual("0123", Read(s, 4)); s.Seek(2, 0, IntPtr.Zero);
        Assert.AreEqual("2345", Read(s, 4)); Assert.AreEqual(2, _opened);
    }

    [TestMethod] public void The_size_said_is_that_of_the_contents_where_they_know_it()
    {
        var s = Contents(() => new MemoryStream("abc"u8.ToArray()), 999);
        s.Stat(out var st, 1); Assert.AreEqual(3, st.cbSize);
        Assert.AreEqual("abc", Read(s, 10));
    }

    [TestMethod] public void A_failed_reading_is_an_error_for_the_target_never_a_short_file()
    {
        var s = Contents(() => throw new OnlineException("gone", offline: true), 10);
        var e = Assert.ThrowsExactly<COMException>(() => Read(s, 4));
        Assert.AreEqual(unchecked((int)0x8007003B), e.HResult);
    }
}
