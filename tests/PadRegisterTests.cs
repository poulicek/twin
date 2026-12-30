using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;

namespace Twin.Tests;

[TestClass]
public class PadRegisterTests
{
    [TestMethod] public void Windows_is_told_which_files_the_pad_opens_and_how()
    {
        const string at = @"Software\TwinPadTest";
        Registry.CurrentUser.DeleteSubKeyTree(at, false);
        try
        {
            using var root = Registry.CurrentUser.CreateSubKey(at);
            PadRegister.Write(root, @"C:\p q\Twin.exe", @"C:\d\pad.ico");
            object? Get(string key, string name) { using var k = root.OpenSubKey(key); return k?.GetValue(name); }
            var capabilities = (string)Get(@"Software\RegisteredApplications", "Twin Pad")!;
            foreach (var ending in new[] { ".txt", ".md", ".markdown" })
            {
                var type = (string)Get(capabilities + @"\FileAssociations", ending)!;
                Assert.AreEqual("\"C:\\p q\\Twin.exe\" --pad \"%1\"", Get($@"Software\Classes\{type}\shell\open\command", ""));
                Assert.AreEqual("", Get($@"Software\Classes\{ending}\OpenWithProgids", type));
            }
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(at, false); }
    }
}
