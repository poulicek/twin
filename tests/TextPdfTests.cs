using Twin;

namespace Twin.Tests;

// The page a text is printed from (the PDF itself: TextEditorTests).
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
}
