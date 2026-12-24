using Twin;

namespace Twin.Tests;

// Where links in a text lead, and what may be looked at because of one.
[TestClass]
public class LinkTargetTests
{
    private const string Note = @"C:\notes\day\a.md";

    [TestMethod]
    [DataRow("https://x.org/a?b#c", "Web", "https://x.org/a?b#c")] [DataRow("mailto:a@example.com", "Web", "mailto:a@example.com")]
    [DataRow("Attachments/my%20photo%20(1).png", "File", @"C:\notes\day\Attachments\my photo (1).png")]
    [DataRow("../b.md#part", "File", @"C:\notes\b.md")] [DataRow("C:/x/y.png", "File", @"C:\x\y.png")] [DataRow("file:///C:/x%20y.png", "File", @"C:\x y.png")]
    [DataRow("#part", "None", "")] [DataRow("", "None", "")] [DataRow("some-app:run", "Other", "some-app:run")]
    public void An_address_leads_to(string address, string kind, string target) => Assert.AreEqual((kind, target), (LinkTarget.Of(address, Note).Kind.ToString(), LinkTarget.Of(address, Note).Target));

    [TestMethod]
    [DataRow(@"onedrive:\Notes\a.md", "Attachments/b%20c.png", @"onedrive:\Notes\Attachments\b c.png")] [DataRow(@"gdrive:\*me\Notes\a.md", "../b.png", @"gdrive:\*me\b.png")]
    [DataRow(@"onedrive:\a.md", @"C:\b.png", @"C:\b.png")]
    public void Beside_an_online_text(string note, string address, string target) => Assert.AreEqual((LinkKind.File, target), LinkTarget.Of(address, note));

    [TestMethod]
    [DataRow(@"C:\x.png", Note, true)] [DataRow(@"\\server\share\x.png", Note, false)] [DataRow(@"\\server\share\x.png", @"\\server\share\a.md", true)] [DataRow(@"\\other\share\x.png", @"\\server\share\a.md", false)]
    [DataRow(@"onedrive:\x.png", Note, false)] [DataRow(@"onedrive:\x.png", @"onedrive:\n\a.md", true)] [DataRow(@"gdrive:\x.png", @"onedrive:\n\a.md", false)] [DataRow(@"C:\x.png", @"onedrive:\n\a.md", false)]
    public void Nothing_elsewhere_is_looked_at_unasked(string target, string note, bool may) => Assert.AreEqual(may, LinkTarget.MayShow(target, note));

    // Whatever a file is called, its link is one link and leads back to it.
    [TestMethod]
    [DataRow("photo.png")] [DataRow("my photo (1).png")] [DataRow("a (b.png")] [DataRow("100% #1 [x] & ěšč.mp4")] [DataRow("_a_ `b`.txt")] [DataRow("a+b=c.jpg")]
    public void A_file_name_comes_back(string name)
    {
        var href = MarkdownStyle.Of(LinkTarget.Write("Attachments", name)).Single().Hrefs.Single();
        Assert.AreEqual((LinkKind.File, @"C:\notes\day\Attachments\" + name), LinkTarget.Of(href.Address, Note));
    }

    [TestMethod] public void Pictures_and_videos_are_media()
    {
        Assert.IsTrue(LinkTarget.IsMedia(@"C:\a.PNG")); Assert.IsTrue(LinkTarget.IsMedia(@"onedrive:\a.mp4"));
        Assert.IsFalse(LinkTarget.IsMedia(@"C:\a.docx")); Assert.IsFalse(LinkTarget.IsMedia(@"C:\png"));
    }
}
