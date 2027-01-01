using System.IO.Compression;
using System.Runtime.InteropServices;
namespace Twin.Tests;
[TestClass] public class ClipTests
{
    // What Explorer puts on the clipboard for items of an open ZIP (the real clipboard is left alone).
    [TestMethod] public void Items_of_a_zip_copied_in_Explorer_are_virtual_files_and_arrive_in_the_folder() => UiThread.Run(() =>
    {
        Application.OleRequired();
        var dir = Path.Combine(Path.GetTempPath(), "cl" + Guid.NewGuid().ToString("N")); var to = Directory.CreateDirectory(Path.Combine(dir, "to")).FullName; var zip = Path.Combine(dir, "a.zip");
        using (var za = ZipFile.Open(zip, ZipArchiveMode.Create)) foreach (var n in new[] { "top.txt", "x/hello.txt", "x/y/deep.txt" }) { using var w = new StreamWriter(za.CreateEntry(n).Open()); w.Write("hi " + n); }
        var data = ShellDrag.CreateData(new[] { zip + @"\x", zip + @"\top.txt" });
        Assert.AreNotEqual(IntPtr.Zero, data);
        try
        {
            var com = new DataObject((System.Runtime.InteropServices.ComTypes.IDataObject)Marshal.GetObjectForIUnknown(data));
            Assert.IsNull(Clip.Read(com));
            Assert.IsTrue(Clip.IsVirtual(com));
            ShellDrag.CopyTo(IntPtr.Zero, data, to);
        }
        finally { Marshal.Release(data); }
        string deep = Path.Combine(to, "x", "y", "deep.txt");
        UiThread.Until(() => File.Exists(deep) && File.Exists(Path.Combine(to, "top.txt")) && File.Exists(Path.Combine(to, "x", "hello.txt")), "the files arrived");
        Assert.AreEqual("hi x/y/deep.txt", File.ReadAllText(deep));
        Assert.IsTrue(File.Exists(zip));
    });

    [TestMethod] public void Real_files_and_text_are_not_virtual_files()
    {
        Assert.IsFalse(Clip.IsVirtual(Clip.FileData(new[] { @"C:\a.txt" }, false)));
        Assert.IsFalse(Clip.IsVirtual(new DataObject(DataFormats.UnicodeText, "C:\\a.txt")));
    }

    [TestMethod] public void Virtual_files_are_pasted_only_into_a_folder_of_the_disk()
    {
        Assert.IsNull(CopyPlan.NoVirtualPaste(LocationKind.Folder, favorites: false));
        Assert.IsNotNull(CopyPlan.NoVirtualPaste(LocationKind.Folder, favorites: true));
        Assert.IsNotNull(CopyPlan.NoVirtualPaste(LocationKind.Zip, favorites: false));
        Assert.IsNotNull(CopyPlan.NoVirtualPaste(LocationKind.Online, favorites: false));
    }
}
