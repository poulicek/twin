using System.Text;
using Twin;

namespace Twin.Tests;

// A file as text: which files are taken for it and how their bytes become characters.
[TestClass]
public class TextFileTests
{
    private static Entry E(string name, FileAttributes attr = FileAttributes.Normal) { var e = new Entry { Attr = attr }; e.Rename(name); return e; }
    private static TextFile Read(byte[] bytes, int limit = TextFile.PreviewBytes) { using var s = new MemoryStream(bytes); return TextFile.Read(s, limit); }

    [TestMethod] public void Text_and_markdown_files_on_this_disk_only()
    {
        Assert.IsTrue(TextFile.Offers(E("a.txt"), @"C:\p\a.txt"));
        Assert.IsTrue(TextFile.Offers(E("README.MD"), @"C:\p\README.MD"));
        Assert.IsTrue(TextFile.Offers(E("a.markdown"), @"C:\p\a.markdown"));
        Assert.IsFalse(TextFile.Offers(E("a.docx"), @"C:\p\a.docx"));
        Assert.IsTrue(TextFile.Offers(E("a.txt"), @"onedrive:\p\a.txt"));                                       // downloaded to be shown
        Assert.IsTrue(TextFile.Offers(E("a.txt", FileAttributes.Offline | (FileAttributes)0x400000), @"C:\p\a.txt"));      // online only: reading fetches it
        Assert.IsFalse(TextFile.Offers(E("a.txt", FileAttributes.Offline), @"C:\p\a.txt"));                         // moved to slow storage
    }

    [TestMethod] public void What_is_read_can_be_written_back_as_it_was()
    {
        foreach (var enc in new Encoding[] { new UTF8Encoding(false), new UTF8Encoding(true), new UnicodeEncoding(false, true), new UnicodeEncoding(true, true) })
        {
            var bytes = enc.GetPreamble().Concat(enc.GetBytes("žluťoučký\r\n\tkůň\n")).ToArray();
            var f = Read(bytes);
            Assert.AreEqual("žluťoučký\r\n\tkůň\n", f.Text);
            CollectionAssert.AreEqual(bytes, f.Encoding.GetPreamble().Concat(f.Encoding.GetBytes(f.Text)).ToArray());
        }
    }

    [TestMethod] public void A_file_that_is_not_utf8_is_read_with_the_ansi_code_page()
    {
        var f = Read(new byte[] { (byte)'a', 0xE8, (byte)'b' });
        Assert.AreEqual(3, f.Text.Length);
        Assert.IsFalse(f.Text.Contains('\uFFFD'));
    }

    [TestMethod] public void A_file_with_zero_bytes_is_not_text()
    {
        Assert.AreEqual("Not a text file", Read(new byte[] { 1, 0, 2, 0, 0 }).Note);
        Assert.AreEqual("", Read(Array.Empty<byte>()).Note);
    }

    [TestMethod] public void Only_the_beginning_of_a_large_file_is_read_without_splitting_a_character()
    {
        var f = Read(Encoding.UTF8.GetBytes("xžž"), limit: 4);      // the limit falls inside the second ž
        Assert.IsTrue(f.Cut);
        Assert.AreEqual("xž", f.Text);
        Assert.IsFalse(Read(Encoding.UTF8.GetBytes("ab"), limit: 2).Cut);
    }
}
