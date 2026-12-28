using System.IO.Compression;
using System.Text;
using Twin;

using static Twin.Tests.UiThread;

namespace Twin.Tests;

// An EPUB book as the Markdown the F3 view shows.
[TestClass]
public class EpubTextTests
{
    internal static MemoryStream Book(string[] chapters, string? encrypted = null)
    {
        var s = new MemoryStream();
        using (var zip = new ZipArchive(s, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string text) { using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false)); w.Write(text); }
            Add("META-INF/container.xml", "<container xmlns='urn:oasis:names:tc:opendocument:xmlns:container'><rootfiles><rootfile full-path='OPS/book.opf'/></rootfiles></container>");
            var ids = Enumerable.Range(0, chapters.Length).ToList();
            Add("OPS/book.opf", "<package xmlns='http://www.idpf.org/2007/opf'><manifest>" + string.Concat(ids.Select(i => $"<item id='c{i}' href='text/ch%20{i}.xhtml'/>"))
                + "</manifest><spine>" + string.Concat(ids.Select(i => $"<itemref idref='c{i}'/>")) + "</spine></package>");
            foreach (int i in ids) Add($"OPS/text/ch {i}.xhtml", chapters[i]);
            if (encrypted != null) Add("META-INF/encryption.xml", $"<encryption><EncryptedData><CipherData><CipherReference URI='{encrypted}'/></CipherData></EncryptedData></encryption>");
        }
        return s;
    }

    internal static string Page(string body) => "<?xml version='1.0'?><!DOCTYPE html PUBLIC '-//W3C//DTD XHTML 1.1//EN' 'x.dtd'><html xmlns='http://www.w3.org/1999/xhtml'><head><title>t</title></head><body>" + body + "</body></html>";

    [TestMethod] public void Books_by_their_extension_are_shown_in_the_view()
    {
        var e = new Entry { Attr = FileAttributes.Normal }; e.Rename("a.EPUB");
        Assert.IsTrue(TextFile.Offers(e, @"C:\p\a.EPUB"));
        Assert.IsFalse(TextFile.IsMarkdown(e.Name));      // (not a text of Notes, never edited)
    }

    [TestMethod] public void Chapters_in_reading_order_as_markdown()
    {
        var book = Book([
            Page("<h1>Kapitola&nbsp;1</h1>\n  <p>Hello\n   <em>big </em><b>world</b> &amp; all.</p><p><a href='https://x.org/a'>site</a> <a href='n.xhtml#1'>note</a></p>"),
            Page("<ul><li><p>one</p><ol><li>two</li></ol></li></ul><blockquote><p>said</p></blockquote><hr/><pre>a  b\n c</pre>")]);
        var t = EpubText.Read(book);
        Assert.AreEqual("", t.Note);
        Assert.AreEqual("# Kapitola\u00A01\n\nHello *big* **world** & all.\n\n[site](https://x.org/a) note\n\n- one\n   1. two\n\n> said\n\n---\n\n```\na  b\n c\n```", t.Text);
    }

    [TestMethod] public void A_broken_chapter_is_shown_as_its_words() =>
        Assert.AreEqual("one\ntwo", EpubText.Read(Book(["<html><head><title>t</title></head><body><p>one<br><p>two</body>"])).Text);

    [TestMethod] public void A_long_book_only_from_its_beginning()
    {
        var t = EpubText.Read(Book([Page("<p>first</p><p>second</p>"), Page("<p>third</p>")]), limit: 8);
        Assert.IsTrue(t.Cut);
        Assert.AreEqual("first", t.Text);
    }

    [TestMethod] public void What_cannot_be_shown_says_why()
    {
        StringAssert.Contains(EpubText.Read(Book([Page("<p>x</p>")], "OPS/text/ch%200.xhtml")).Note, "DRM");
        Assert.AreEqual("", EpubText.Read(Book([Page("<p>x</p>")], "OPS/font.otf")).Note);      // (obfuscated fonts alone do not matter)
        Assert.AreEqual("Not a readable EPUB book", EpubText.Read(new MemoryStream(Encoding.UTF8.GetBytes("nonsense"))).Note);
        Assert.AreEqual("No text in this book", EpubText.Read(Book([Page("<svg/>")])).Note);
    }
}

public partial class TextEditorTests
{
    [TestMethod] public void A_book_is_shown_formatted_and_never_edited()
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            System.Windows.Forms.WindowsFormsSynchronizationContext.AutoInstall = false;
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Forms.WindowsFormsSynchronizationContext());
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".epub");
            try
            {
                var bytes = EpubTextTests.Book([EpubTextTests.Page("<h1>Title</h1><p>Some <b>words</b>.</p>")]).ToArray();
                File.WriteAllBytes(path, bytes);
                using var editor = new TextEditor();
                Wait(editor.Open(path));
                Assert.AreEqual("# Title\n\nSome **words**.", editor.Input.Text);
                Assert.AreEqual("Book, read-only", editor.Status);
                editor.BeginEdit();
                Assert.IsTrue(editor.Input.ReadOnly);
                Assert.IsFalse(editor.CanEdit);
                Wait(editor.Finish());
                CollectionAssert.AreEqual(bytes, File.ReadAllBytes(path));
            }
            catch (Exception ex) { failed = ex; }
            finally { File.Delete(path); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failed != null) Assert.Fail(failed.ToString());
    }
}
