using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Twin.Tests;

[TestClass]
public class PadStartTests
{
    private static PadStart Of(params string[] args) => PadStart.Of(args, _ => true);

    [TestMethod] public void The_command_line_tells_the_pad_from_Twin()
    {
        Assert.AreEqual(new PadStart(true, null), Of("--pad"));
        Assert.AreEqual(new PadStart(true, @"C:\a\b.md"), Of("--pad", @"C:\a\b.md"));
        Assert.AreEqual(new PadStart(true, @"onedrive:\b.md"), Of("--pad", @"onedrive:\b.md"));
        Assert.AreEqual(new PadStart(false, @"C:\a\b.md"), Of("--preview", @"C:\a\b.md"));
        Assert.AreEqual(new PadStart(false, null, Import: true), Of("--import"));
        Assert.AreEqual(new PadStart(false, null), Of());
        Assert.AreEqual(new PadStart(false, null), Of("--shot", "x.png"));
    }

    [TestMethod] public void A_text_file_alone_is_for_the_pad_and_anything_else_for_Twin()
    {
        Assert.AreEqual(new PadStart(true, @"C:\a\b.TXT"), Of(@"C:\a\b.TXT"));
        Assert.AreEqual(new PadStart(false, null), PadStart.Of([@"C:\a\b.txt"], _ => false));      // (a folder can be called so)
        Assert.AreEqual(new PadStart(false, null), Of(@"C:\a"));
        Assert.AreEqual(new PadStart(false, null), Of(@"C:\a\b.txt", @"C:\c"));
    }

    [TestMethod]
    [DataRow("", "New text file.txt")] [DataRow("\n\n  Shopping \nmilk", "Shopping.txt")] [DataRow("# Plan: 1/2\ntext", "Plan 1 2.md")] [DataRow("- milk\n- eggs", "milk.txt")]
    [DataRow("**Bold** start.", "Bold start.md")] [DataRow("one two three four five six seven eight nine ten eleven", "one two three four five six seven eight nine ten.txt")]
    public void A_new_text_is_offered_its_first_words_as_a_name(string text, string name) => Assert.AreEqual(name, PadStart.Suggest(text));
}
