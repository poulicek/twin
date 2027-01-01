namespace Twin.Tests;

// The jump list of the taskbar button: its rows, and that Windows takes them.
[TestClass]
public class JumpRowsTests
{
    private static JumpRow Row(string path, bool file = false) => JumpRow.Of([new(1, path, "x", true, file)]).Single();

    [TestMethod]
    [DataRow(@"C:\a b\docs", false)] [DataRow(@"C:\", false)] [DataRow(@"\\pc\share\", false)] [DataRow(@"onedrive:\Příliš", false)] [DataRow(@"C:\a\b.zip", true)]
    [DataRow(@"C:\a\b.7z\in\c.txt", true)] [DataRow(@"gdrive:\c.txt", true)]
    public void What_a_row_starts_Twin_reads_as_the_same_favorite(string path, bool file)
    {
        var row = Row(path, file);
        Assert.IsNull(row.File); Assert.AreNotEqual("", row.Icon);
        int n = 0; var argv = CommandLineToArgvW("Twin.exe " + row.Arguments, ref n);
        var args = Enumerable.Range(1, n - 1).Select(i => System.Runtime.InteropServices.Marshal.PtrToStringUni(System.Runtime.InteropServices.Marshal.ReadIntPtr(argv, i * IntPtr.Size))!).ToArray();
        Assert.AreEqual(new PadStart(false, null, path), PadStart.Of(args, _ => true));
    }

    [TestMethod] public void A_file_on_the_disk_is_opened_itself()
    {
        var row = Row(@"C:\a\note.txt", true);
        Assert.AreEqual(@"C:\a\note.txt", row.File); Assert.AreEqual("", row.Arguments);
        Assert.IsTrue(row.Is(@"c:\A\note.txt", "")); Assert.IsFalse(row.Is(@"C:\a\other.txt", ""));
        var folder = Row(@"C:\a");
        Assert.IsTrue(folder.Is(@"C:\p\Twin.exe", folder.Arguments)); Assert.IsFalse(folder.Is(@"C:\p\Twin.exe", Row(@"C:\b").Arguments));
    }

    [TestMethod] public void Windows_takes_the_list() => UiThread.Run(() =>
    {
        var id = "Twin.Tests." + Guid.NewGuid().ToString("N");
        var title = Guid.NewGuid().ToString("N");
        var rows = JumpRow.Of([new(1, @"C:\Windows", title, true), new(2, @"Q:\gone\note.txt", "Note", false, true), new(3, @"onedrive:\" + new string('x', 400), "Long", true)]);
        try
        {
            Assert.IsEmpty(JumpList.Write(rows, Environment.ProcessPath!, Environment.ProcessPath!, id));
            // kept by Windows, whether it takes a group or (set to show no recent items) only tasks
            var kept = new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Recent), "CustomDestinations"));
            Assert.IsTrue(kept.GetFiles().Where(f => f.LastWriteTime > DateTime.Now.AddMinutes(-1)).Any(f => System.Text.Encoding.Unicode.GetString(File.ReadAllBytes(f.FullName)) is var even && even.Contains(title)
                || System.Text.Encoding.Unicode.GetString(File.ReadAllBytes(f.FullName)[1..]).Contains(title)));
        }
        finally { JumpList.Delete(id); }
    });

    [TestMethod] public void One_taken_off_the_list_stays_a_favorite_and_comes_back_when_it_is_added_again()
    {
        var p = new SavedPlaces(new Settings()); p.Add(@"C:\a", "A"); p.Add(@"C:\b", null);
        p.HideFromJumpList([@"C:\a"]);
        Assert.AreEqual(@"C:\b", p.ForJumpList().Single().Path); Assert.IsTrue(p.IsFavorite(@"C:\a"));
        p.Remove(@"C:\a"); p.Add(@"C:\a", "A");
        CollectionAssert.AreEqual(new[] { "b", "A" }, p.ForJumpList().Select(f => f.Name).ToArray());
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern nint CommandLineToArgvW(string line, ref int count);
}
