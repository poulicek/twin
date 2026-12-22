using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
namespace Twin.Tests;
[TestClass] public class ZipDragTests
{
    [TestMethod] public void Files_of_an_archive_are_offered_as_virtual_files_and_extracted_on_request()
    {
        var dir = Path.Combine(Path.GetTempPath(), "zd" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        var zip = Path.Combine(dir, "a.zip");
        using (var za = ZipFile.Open(zip, ZipArchiveMode.Create)) { using (var w = new StreamWriter(za.CreateEntry("x/hello.txt").Open())) w.Write("hi there"); using (var w = new StreamWriter(za.CreateEntry("top.txt").Open())) w.Write("top"); }
        var roots = new List<OnlineData.Src> { new(zip + "\\x", true, DateTime.Now, -1), new(zip + "\\top.txt", false, DateTime.Now, 3) };
        var d = new OnlineData(roots, p => ZipPath.Split(p) is { } a ? ZipOps.Read(a.Zip, a.Inner, null) : new(), p => File.OpenRead(ZipOps.CopyToOpen(ZipPath.Split(p)!.Value.Zip, ZipPath.Split(p)!.Value.Inner)), (a, b) => a.TrimEnd('\\') + "\\" + b, p => Path.GetFileName(p.TrimEnd('\\')));
        var cf = (short)System.Windows.Forms.DataFormats.GetFormat("FileGroupDescriptorW").Id;
        var f = new FORMATETC { cfFormat = cf, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = TYMED.TYMED_HGLOBAL };
        d.GetData(ref f, out var m); var p0 = m.unionmember; Assert.AreEqual(3, Marshal.ReadInt32(p0));
        var names = Enumerable.Range(0, 3).Select(i => Marshal.PtrToStringUni(p0 + 4 + i * 592 + 72)).ToList();
        CollectionAssert.AreEquivalent(new[] { "x", "x\\hello.txt", "top.txt" }, names);
        int idx = names.IndexOf("x\\hello.txt");
        var cc = (short)System.Windows.Forms.DataFormats.GetFormat("FileContents").Id;
        var f2 = new FORMATETC { cfFormat = cc, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = idx, tymed = TYMED.TYMED_ISTREAM };
        d.GetData(ref f2, out var m2);
        var st = (IStream)Marshal.GetObjectForIUnknown(m2.unionmember); var buf = new byte[20]; var pn = Marshal.AllocHGlobal(4); st.Read(buf, 20, pn);
        Assert.AreEqual("hi there", System.Text.Encoding.UTF8.GetString(buf, 0, Marshal.ReadInt32(pn)));
        var f3 = new FORMATETC { cfFormat = (short)System.Windows.Forms.DataFormats.GetFormat("Twin.OnlineItems").Id, tymed = TYMED.TYMED_HGLOBAL }; Assert.AreEqual(DV_E, d.QueryGetData(ref f3));
    }
    const int DV_E = unchecked((int)0x80040064);
}
