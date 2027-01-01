using Twin;

namespace Twin.Tests;

[TestClass]
public class ViewedTextTests
{
    private static TextDraft Draft() => new(new DiskPlace(), @"C:\x");

    [TestMethod] public void A_file_is_opened_once_and_read_again_when_its_version_changes()
    {
        var t = new ViewedText();
        Assert.IsTrue(t.Leaves("a"));
        Assert.AreEqual(ViewedText.Step.Open, t.Show("a", "1"));
        Assert.AreEqual(ViewedText.Step.Nothing, t.Show("a", "1"));
        Assert.AreEqual(ViewedText.Step.Recheck, t.Show("a", "2"));
        Assert.IsFalse(t.Leaves("a"));
        t.Leave();
        Assert.AreEqual("", t.Path);
        Assert.AreEqual(ViewedText.Step.Open, t.Show("a", "2"));
    }

    [TestMethod] public void The_view_stays_on_the_Markdown_while_the_list_still_has_the_text_file()
    {
        var t = new ViewedText();
        t.Show("a.txt", "1"); t.Converted("a.txt", "a.md");
        Assert.IsFalse(t.Leaves("a.txt"));
        Assert.AreEqual(ViewedText.Step.Nothing, t.Show("a.txt", "1"));
        Assert.AreEqual("a.md", t.Path);
        Assert.AreEqual(ViewedText.Step.Nothing, t.Show("a.md", "1"));
        Assert.AreEqual(ViewedText.Step.Open, t.Show("a.txt", "1"));      // (moved there again)
    }

    [TestMethod] public void A_new_text_becomes_its_file_and_so_does_its_title()
    {
        var t = new ViewedText(); var d = Draft();
        t.Offer(d);
        Assert.AreEqual(d.Key, t.Path); Assert.IsTrue(t.Untitled(d.Key));
        Assert.IsTrue(t.Retitle()); Assert.IsFalse(t.Retitle());
        Assert.IsTrue(t.Made(d, "made", out bool titled)); Assert.IsTrue(titled);
        Assert.AreEqual("made", t.Path); Assert.AreEqual("made", t.Titled);
        Assert.AreSame(d, t.Draft, "until the list moves to it");
        t.Show("made", "1");
        Assert.IsNull(t.Draft);
    }

    [TestMethod] public void A_new_text_left_before_its_file_was_made_is_no_longer_shown()
    {
        var t = new ViewedText(); var d = Draft();
        t.Offer(d); t.Leave();
        Assert.IsFalse(t.Made(d, "made", out bool titled)); Assert.IsFalse(titled);
        Assert.AreEqual("", t.Path);
    }

    // A file can have the very name a new text is offered under.
    [TestMethod] public void A_file_of_the_name_of_an_offered_text_is_another_text()
    {
        var t = new ViewedText(); var d = Draft();
        t.Offer(d);
        Assert.IsTrue(t.Leaves(d.Key));
        Assert.AreEqual(ViewedText.Step.Open, t.Show(d.Key, "1"));
        Assert.IsNull(t.Draft);
    }

    [TestMethod] public void A_rename_by_the_title_is_followed()
    {
        var t = new ViewedText();
        t.Show("a", "1"); t.Retitle();
        Assert.IsTrue(t.Renamed("a", "b")); Assert.AreEqual("b", t.Path); Assert.AreEqual("b", t.Titled);
        t.Show("c", "1");
        Assert.IsTrue(t.Renamed("b", "d"), "the field is still about it"); Assert.AreEqual("c", t.Path);
        t.DropTitle();
        Assert.IsFalse(t.Renamed("c", "e")); Assert.AreEqual("e", t.Path);
    }
}
