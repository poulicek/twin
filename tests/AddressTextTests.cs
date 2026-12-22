namespace Twin.Tests;

// What typed text means: an address or a name to search. One rule for the folder box and the address of an archive.
[TestClass]
public class AddressTextTests
{
    [TestMethod] public void Paths_drives_variables_home_and_links_are_addresses()
    {
        foreach (var t in new[] { @"C:\Windows", "C:", "a/b", @"x\y", "~", @"~\Downloads", "~/x", "%TEMP%", @"%APPDATA%\x", ".", "..", @".\x",
                                  "onedrive:", @"gdrive:\x", "https://1drv.ms/f/abc", "https://drive.google.com/drive/folders/abc" })
            Assert.IsTrue(AddressText.IsPath(t), t);
    }

    [TestMethod] public void Names_and_endings_are_searched()
    {
        foreach (var t in new[] { "budget", ".pdf", ".gitignore", "~x", "~$report.docx", "50%", "%x", "my file", "*.jpg", "a.b.c", "..." })
            Assert.IsFalse(AddressText.IsPath(t), t);
    }

    [TestMethod] public void A_regular_expression_with_a_backslash_is_searched_not_opened()
    {
        foreach (var t in new[] { @"img_\d+", @"^log\.txt$", @"\w+\d{2}$", @"(?:a|b)\.txt" }) Assert.IsFalse(AddressText.IsPath(t), t);
        foreach (var t in new[] { @"C:\a\$Recycle.Bin", @"\\server\share$", @"sub\dir", @"sub\.git", @"..\x" }) Assert.IsTrue(AddressText.IsPath(t), t);
    }
}
