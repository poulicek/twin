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

    [TestMethod] public void A_new_text_is_named_by_its_title_or_gets_a_free_default_name()
    {
        static bool None(string _) => false;
        Assert.AreEqual("New text file.txt", TextTitle.Draft("  ", None));
        Assert.AreEqual("New text file (2).txt", TextTitle.Draft("", n => n == "New text file.txt"));
        Assert.AreEqual("Ideas.txt", TextTitle.Draft(" Ideas.txt ", None));
        Assert.AreEqual("Ideas (2).txt", TextTitle.Draft("Ideas", n => n == "Ideas.txt"));
        Assert.AreEqual("a-b-.txt", TextTitle.Draft("a/b?", None), "what a name cannot hold");
    }

    [TestMethod] public void Variables_in_a_title_are_filled_in()
    {
        var now = new DateTime(2026, 3, 4);
        Assert.AreEqual("notes 1", TextTitle.Expand("[Name] [C]", "notes.txt", @"C:\x", now));
        Assert.AreEqual("a [D]", TextTitle.Expand("a [D]", "a [D].txt", @"C:\x", now), "untouched");
    }

    [TestMethod] public void A_draft_makes_its_file_with_the_first_bytes_only()
    {
        var dir = Directory.CreateTempSubdirectory("draft").FullName;
        try
        {
            var draft = new TextDraft(new DiskPlace(), dir) { Title = "Plan" };
            var made = new List<string>(); draft.Made += made.Add;
            var doc = TextDocument.Open(draft).Doc!;
            Assert.AreEqual(SaveResult.Unchanged, doc.Save().Result);
            Assert.AreEqual(0, Directory.GetFiles(dir).Length);
            doc.Edit("one");
            Assert.AreEqual(SaveResult.Saved, doc.Save().Result);
            doc.Edit("two"); draft.Title = "Other";
            Assert.AreEqual(SaveResult.Saved, doc.Save().Result);
            Assert.AreEqual(Path.Combine(dir, "Plan.txt"), Directory.GetFiles(dir).Single());
            Assert.AreEqual("two", File.ReadAllText(draft.Path!));
            CollectionAssert.AreEqual(new[] { draft.Path }, made);
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod] public void A_day_picked_for_a_draft_is_the_date_its_file_is_made_with()
    {
        var dir = Directory.CreateTempSubdirectory("draft").FullName;
        try
        {
            DateTime day = new(2024, 5, 6, 7, 8, 9), other = new(2030, 1, 2, 3, 4, 5);
            var draft = new TextDraft(new DiskPlace(), dir) { Title = "Plan", Day = day };
            Assert.IsNull(draft.DayLeft(), "no file yet");
            var doc = TextDocument.Open(draft).Doc!;
            foreach (var text in new[] { "one", "two" })
            {
                doc.Edit(text); Assert.AreEqual(SaveResult.Saved, doc.Save().Result);
                Assert.AreEqual(day, File.GetCreationTime(draft.Path!));
            }
            Assert.IsNull(draft.DayLeft(), "it has it");
            draft.Day = other;
            Assert.AreEqual(other, draft.DayLeft(), "picked after the file was made"); Assert.IsNull(draft.DayLeft());
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod] public void Nothing_new_or_nothing_at_all_keeps_the_name()
    {
        foreach (var typed in new[] { "notes", " notes ", "notes.txt", "", "  ", ".txt" }) Assert.IsNull(TextTitle.Name(typed, "notes.txt"), typed);
        Assert.IsNull(TextTitle.Name(" a", " a.txt"), "an untouched title is no rename");
        Assert.IsNull(TextTitle.Name("a.txt", "a.txt.txt"));
    }
}
