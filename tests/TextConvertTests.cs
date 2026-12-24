using Twin;

namespace Twin.Tests;

[TestClass]
public class TextConvertTests
{
    [TestMethod]
    [DataRow("a", "**a**", true)] [DataRow("a", "# a", true)] [DataRow("- a", "> a", true)] [DataRow("a", "a\n\n---\n", true)] [DataRow("a", "[a](http://x)", true)]
    [DataRow("a", "- a", false)] [DataRow("a", "1. a", false)] [DataRow("- a\n- b", "- a\n  - b", false)] [DataRow("**a**", "a", false)] [DataRow("# a", "## a", false)]
    public void What_adds_Markdown(string text, string now, bool adds) => Assert.AreEqual(adds, TextConvert.Adds(text, now));

    [TestMethod] public void A_key_adds_Markdown_only_with_a_new_table()
    {
        const string table = "| a | b |\n|---|---|\n";
        Assert.IsTrue(TextConvert.AddsTable("a", table));
        Assert.IsFalse(TextConvert.AddsTable(table, table + "| c | d |\n"));
        Assert.IsFalse(TextConvert.AddsTable("* [ ] a", "* [ ] a\n* [ ] "));
    }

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
