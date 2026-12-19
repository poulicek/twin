namespace Twin.Tests;

// Only names that really are patterns are remembered as suggestions: "[Name]" alone changes nothing.
[TestClass]
public class PatternWorthTests
{
    [TestMethod] public void The_name_alone_is_no_pattern_to_remember()
    {
        foreach (var t in new[] { "[Name]", "[name]", "[N]", "[Name].[E]", " [Name] ", "[Name].txt" }) Assert.IsTrue(NamePatterns.IsName(t), t);
        foreach (var t in new[] { "[Name] [D]", "Photo [Name]", "[Name]x", "[D]", "Trip [C]", "[Name] - copy.[E]" }) Assert.IsFalse(NamePatterns.IsName(t), t);
    }

    [TestMethod] public void The_name_of_an_archive_of_an_archive_is_not_doubled()
    {
        var a = new Entry(); a.Rename("a"); var b = new Entry(); b.Rename("b");
        Assert.AreEqual("pack.zip", TransferName.ResolveZip("[Name].[E]", new[] { a, b }, @"C:\Work", "pack.zip").Path);
    }
}
