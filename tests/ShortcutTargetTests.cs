using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Twin.Tests;

[TestClass]
public class ShortcutTargetTests
{
    [TestMethod]
    public void The_target_of_a_shortcut_keeps_every_character()
    {
        var root = Directory.CreateTempSubdirectory("twin-lnk").FullName;
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, "Příliš žluťoučký 日本 🟡")).FullName;
            var lnk = Path.Combine(root, "to folder.lnk");
            File.WriteAllBytes(lnk, Array.Empty<byte>());
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
            dynamic link = shell.NameSpace(root).ParseName("to folder.lnk").GetLink;
            link.Path = folder;
            link.Save();
            Assert.AreEqual(folder, Native.ShortcutTarget(lnk), ignoreCase: true);
        }
        finally { Directory.Delete(root, true); }
    }
}
