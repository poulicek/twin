using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Twin.Tests;

[TestClass]
public class OpeningTests
{
    private static Entry Of(string name, bool dir = false) { var e = new Entry { IsDir = dir }; e.Rename(name); return e; }

    [TestMethod]
    public void Ctrl_Shift_N_makes_a_new_folder_too() => Assert.AreEqual(Cmd.New, Commands.Find(Keys.Control | Keys.Shift | Keys.N));

    [TestMethod]
    public void Several_marked_files_open_together()
    {
        Entry a = Of("a.txt"), b = Of("b.txt"), folder = Of("sub", true), other = Of("c.txt");
        CollectionAssert.AreEqual(new[] { a, b }, Opening.Several(a, new[] { a, folder, b }, true));
        Assert.AreEqual(0, Opening.Several(other, new[] { a, b }, true).Count, "the cursor is not marked");
        Assert.AreEqual(0, Opening.Several(folder, new[] { a, b, folder }, true).Count, "a folder is gone into");
        Assert.AreEqual(0, Opening.Several(a, new[] { a, folder }, true).Count, "only one file");
        Assert.AreEqual(0, Opening.Several(a, new[] { a, b }, false).Count, "archive or online");
    }
}
