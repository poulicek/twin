using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;

namespace Twin.Tests;

[TestClass]
public class AutoPlayTests
{
    [TestMethod] public void Windows_is_told_to_start_the_import_and_forgets_only_Twin()
    {
        const string at = @"Software\TwinAutoPlayTest", keys = @"Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers\";
        Registry.CurrentUser.DeleteSubKeyTree(at, false);
        try
        {
            using var root = Registry.CurrentUser.CreateSubKey(at);
            object? Get(string key, string name) { using var k = root.OpenSubKey(keys + key); return k?.GetValue(name); }
            using (var other = root.CreateSubKey(keys + @"EventHandlers\WPD\ImageSource")) other.SetValue("Other", "");

            AutoPlay.Write(root, "Twin.Import", "Twin", @"C:\p q\Twin.exe");
            Assert.AreEqual("\"C:\\p q\\Twin.exe\" --import", Get(@"Handlers\Twin.Import", "InitCmdLine"));
            Assert.AreEqual("Twin", Get(@"Handlers\Twin.Import", "Provider"));
            foreach (var e in AutoPlay.Events) Assert.AreEqual("", Get(@"EventHandlers\" + e, "Twin.Import"), e);

            AutoPlay.Remove(root, "Twin.Import");
            Assert.IsNull(Get(@"Handlers\Twin.Import", "Action"));
            foreach (var e in AutoPlay.Events) Assert.IsNull(Get(@"EventHandlers\" + e, "Twin.Import"), e);
            Assert.AreEqual("", Get(@"EventHandlers\WPD\ImageSource", "Other"));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(at, false); }
    }
}
