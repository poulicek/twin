namespace Twin.Tests;

[TestClass]
public class OfficeUriTests
{
    [TestMethod] public void Office_documents_have_the_scheme_of_their_program()
    {
        Assert.AreEqual("ms-word", OfficeUri.SchemeOf("docx")); Assert.AreEqual("ms-word", OfficeUri.SchemeOf(".DOC"));
        Assert.AreEqual("ms-excel", OfficeUri.SchemeOf("xlsx")); Assert.AreEqual("ms-excel", OfficeUri.SchemeOf("xlsm"));
        Assert.AreEqual("ms-powerpoint", OfficeUri.SchemeOf("pptx")); Assert.AreEqual("ms-powerpoint", OfficeUri.SchemeOf("ppsx"));
    }

    [TestMethod] public void Other_files_are_not_opened_this_way()
    {
        foreach (var e in new[] { "", "pdf", "txt", "csv", "odt", "zip", "docx.bak" }) Assert.IsNull(OfficeUri.SchemeOf(e), e);
    }

    [TestMethod] public void The_address_opens_the_file_for_editing_where_it_is()
        => Assert.AreEqual("ms-word:ofe|u|https://x-my.sharepoint.com/personal/a/Documents/My%20file.docx", OfficeUri.Uri("ms-word", "https://x-my.sharepoint.com/personal/a/Documents/My%20file.docx"));
}
