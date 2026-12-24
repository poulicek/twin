using System.Text;
using Twin;

namespace Twin.Tests;

// The page a text is printed from, and the PDF itself, made by the browser of this PC.
[TestClass]
public class TextPdfTests
{
    [TestMethod] public void The_page_has_the_formatted_text_and_a_safe_title()
    {
        var page = TextPdf.Page("# T\n\n- ✅ <b>", "a <b> & c", a4: true);
        StringAssert.Contains(page, "<title>a &lt;b&gt; &amp; c</title>");
        StringAssert.Contains(page, "size: A4");
        StringAssert.Contains(page, "<p style=\"margin:0\"><o:p>&nbsp;</o:p></p><ul style=\"margin:0\"><li class=\"sign\" style=\"margin:0\">");
        StringAssert.Contains(page, "&lt;b&gt;</li>");
        StringAssert.Contains(TextPdf.Page("a", "a", a4: false), "size: Letter");
    }

    [TestMethod] public void A_pdf_is_written_over_the_old_one()
    {
        var dir = Directory.CreateTempSubdirectory("twin pdf ž").FullName;
        try
        {
            var to = Path.Combine(dir, "poznámky 1.pdf");
            File.WriteAllText(to, "old");
            TextPdf.Save("# Žluťoučký\n\ntext", "poznámky", to);
            Assert.AreEqual("%PDF-", Encoding.ASCII.GetString(File.ReadAllBytes(to), 0, 5));
            if (Environment.GetEnvironmentVariable("TWIN_PDF_SAMPLE") is { } sample) TextPdf.Save(File.ReadAllText(sample).Replace("\r\n", "\n"), "sample", sample + ".pdf");
        }
        finally { Directory.Delete(dir, true); }
    }
}
