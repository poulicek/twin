using Twin;

namespace Twin.Tests;

[TestClass]
public class TextConvertTests
{
    [TestMethod] public void The_name_is_md_and_never_one_that_is_there()
    {
        Assert.AreEqual("a.md", TextConvert.FreeName("a.txt", _ => false));
        Assert.AreEqual("a (3).md", TextConvert.FreeName("a.txt", n => n is "a.md" or "a (2).md"));
    }

    [TestMethod] public void Overwriting_renames_and_a_copy_leaves_the_text_file()
    {
        var dir = Directory.CreateTempSubdirectory("twin-convert").FullName;
        try
        {
            var txt = Path.Combine(dir, "a.txt");
            File.WriteAllText(txt, "x");
            TextConvert.Make(txt, TextConvert.Target(txt), overwrite: false);
            Assert.IsTrue(File.Exists(txt));
            var to = TextConvert.Target(txt);
            Assert.AreEqual("a (2).md", Path.GetFileName(to));
            TextConvert.Make(txt, to, overwrite: true);
            Assert.IsFalse(File.Exists(txt));
            Assert.AreEqual("x", File.ReadAllText(to));
        }
        finally { Directory.Delete(dir, true); }
    }
}
