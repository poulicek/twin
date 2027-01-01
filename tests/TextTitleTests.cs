using Twin;

namespace Twin.Tests;

// The name of a text file typed as a title, without its ending.
[TestClass]
public class TextTitleTests
{
    [TestMethod] public void The_title_is_the_name_without_its_ending()
    {
        Assert.AreEqual("notes", TextTitle.Of("notes.txt"));
        Assert.AreEqual("v1.2", TextTitle.Of("v1.2.md"));
        Assert.AreEqual(".md", TextTitle.Of(".md"));
    }

    [TestMethod] public void A_typed_title_keeps_the_ending()
    {
        Assert.AreEqual("plan.txt", TextTitle.Name(" plan ", "notes.txt"));
        Assert.AreEqual("v1.3.md", TextTitle.Name("v1.3", "v1.2.md"));
        Assert.AreEqual("Notes.txt", TextTitle.Name("Notes", "notes.txt"));
        Assert.AreEqual("plan.md", TextTitle.Name("plan.md", "notes.txt"), "another ending takes its place");
        Assert.AreEqual("notes.md", TextTitle.Name("notes.md", "notes.txt"));
        Assert.AreEqual("notes.md", TextTitle.Name(".md", "notes.txt"), "the ending alone");
        Assert.AreEqual("plan.qqzz.txt", TextTitle.Name("plan.qqzz", "notes.txt"), "an unknown one is part of the title");
        Assert.AreEqual("Mr. Smith.txt", TextTitle.Name("Mr. Smith", "notes.txt"));
        Assert.AreEqual("plan.txt", TextTitle.Name("plan.TXT", "notes.txt"), "its own is not doubled");
    }

    [TestMethod] public void Variables_in_a_title_are_filled_in()
    {
        var now = new DateTime(2026, 3, 4);
        Assert.AreEqual("notes 1", TextTitle.Expand("[Name] [C]", "notes.txt", @"C:\x", now));
        Assert.AreEqual("a [D]", TextTitle.Expand("a [D]", "a [D].txt", @"C:\x", now), "untouched");
    }

    [TestMethod] public void Nothing_new_or_nothing_at_all_keeps_the_name()
    {
        foreach (var typed in new[] { "notes", " notes ", "notes.txt", "", "  ", ".txt" }) Assert.IsNull(TextTitle.Name(typed, "notes.txt"), typed);
        Assert.IsNull(TextTitle.Name(" a", " a.txt"), "an untouched title is no rename");
        Assert.IsNull(TextTitle.Name("a.txt", "a.txt.txt"));
    }
}
