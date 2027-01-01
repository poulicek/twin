using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;

namespace Twin.Tests;

[TestClass]
public class PadRegisterTests
{
    [TestMethod] public void The_window_and_the_shortcut_say_they_are_the_pad_so_the_taskbar_keeps_them_apart_from_Twin() => UiThread.Run(() =>
    {
        using var window = new Form();
        Assert.AreEqual("", PadRegister.IdOf(window.Handle));
        PadRegister.OnWindow(window.Handle);
        Assert.AreEqual("Twin.Pad", PadRegister.IdOf(window.Handle));

        var file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".lnk");
        try
        {
            PadRegister.Shortcut(file, Environment.ProcessPath!, Environment.ProcessPath!);
            Assert.AreEqual("Twin.Pad", PadRegister.IdOf(file));
        }
        finally { File.Delete(file); }
    });

    [TestMethod] public void Windows_is_told_which_files_the_pad_opens_and_how()
    {
        const string at = @"Software\TwinPadTest";
        Registry.CurrentUser.DeleteSubKeyTree(at, false);
        try
        {
            using var root = Registry.CurrentUser.CreateSubKey(at);
            PadRegister.Write(root, @"C:\p q\Twin.exe", @"C:\d\pad.ico", @"C:\d\pad-file.ico");
            object? Get(string key, string name) { using var k = root.OpenSubKey(key); return k?.GetValue(name); }
            var capabilities = (string)Get(@"Software\RegisteredApplications", "Twinpad")!;
            foreach (var ending in new[] { ".txt", ".md", ".markdown" })
            {
                var type = (string)Get(capabilities + @"\FileAssociations", ending)!;
                Assert.AreEqual("\"C:\\p q\\Twin.exe\" --pad \"%1\"", Get($@"Software\Classes\{type}\shell\open\command", ""));
                Assert.AreEqual("", Get($@"Software\Classes\{ending}\OpenWithProgids", type));
            }
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(at, false); }
    }

    [TestMethod] public void The_icon_of_the_files_is_in_the_program()
    {
        using var icon = typeof(PadRegister).Assembly.GetManifestResourceStream(PadRegister.FileIcon);
        Assert.IsNotNull(icon);
    }

    [TestMethod] public void Files_have_their_own_icon_also_when_registered_earlier()
    {
        const string at = @"Software\TwinPadIconTest", icon = @"Software\Classes\Twinpad.Text\DefaultIcon", file = @"C:\d\pad-file.ico";
        Registry.CurrentUser.DeleteSubKeyTree(at, false);
        try
        {
            using var root = Registry.CurrentUser.CreateSubKey(at);
            Assert.IsFalse(PadRegister.RefreshFileIcon(root, file));
            Assert.AreEqual(0, root.SubKeyCount, "not registered: nothing is written");

            PadRegister.Write(root, @"C:\p\Twin.exe", @"C:\d\pad.ico", file);
            using var k = root.OpenSubKey(icon, true)!;
            Assert.AreEqual(file + ",0", k.GetValue(""));
            Assert.IsFalse(PadRegister.RefreshFileIcon(root, file));

            k.SetValue("", @"C:\WINDOWS\system32\imageres.dll,-102");
            Assert.IsTrue(PadRegister.RefreshFileIcon(root, file));
            Assert.AreEqual(file + ",0", k.GetValue(""));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(at, false); }
    }
}
