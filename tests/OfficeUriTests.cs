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

    [TestMethod] public void Only_a_plain_path_to_the_file_is_taken_as_it_is()
    {
        Assert.IsTrue(OfficeUri.IsDirect("https://x-my.sharepoint.com/personal/a/Documents/Proj/My%20file.docx", "My file.docx"));
        Assert.IsFalse(OfficeUri.IsDirect("https://x-my.sharepoint.com/:w:/r/personal/a/_layouts/15/Doc.aspx?sourcedoc=%7BAB%7D&file=My%20file.docx&action=default", "My file.docx"));
        Assert.IsFalse(OfficeUri.IsDirect("https://x-my.sharepoint.com/personal/a/Documents/Proj", "My file.docx"));
        Assert.IsFalse(OfficeUri.IsDirect("https://1drv.ms/w/s!Abc", "My file.docx"));
        Assert.IsFalse(OfficeUri.IsDirect("not an address", "a.docx"));
    }

    [TestMethod] public void The_address_of_a_file_can_be_made_from_its_folder()
        => Assert.AreEqual("https://x-my.sharepoint.com/personal/a/Documents/Proj/Zpr%C3%A1va%20%231.docx", OfficeUri.InFolder("https://x-my.sharepoint.com/personal/a/Documents/Proj/", "Zpráva #1.docx"));

    [TestMethod] public void A_personal_onedrive_file_has_its_address_on_docs_live_net()
    {
        Assert.AreEqual("https://d.docs.live.net/0123456789abcdef/Documents/Music/My%20Band/Song.docx", OfficeUri.Personal("0123456789abcdef", "/drive/root:/Documents/Music/My%20Band", "Song.docx"));
        Assert.AreEqual("https://d.docs.live.net/abc/a.xlsx", OfficeUri.Personal("abc", "/drives/abc/root:", "a.xlsx"));
        Assert.AreEqual("https://d.docs.live.net/abc/Zpr%C3%A1vy/%231%20a.docx", OfficeUri.Personal("abc", "/drive/root:/Zprávy", "#1 a.docx"));
        Assert.IsNull(OfficeUri.Personal("", "/drive/root:/x", "a.docx")); Assert.IsNull(OfficeUri.Personal("abc", "/drive/items/1", "a.docx"));
    }
}
