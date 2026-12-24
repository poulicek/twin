using Twin;

namespace Twin.Tests;

[TestClass]
public class AttachmentsTests
{
    private static string Put(string text, params string[] names)
    {
        int at = text.IndexOf('|');
        var c = Attachments.Links(text = text.Remove(at, 1), at, 0, names);
        return text.Remove(c.Start, c.Length).Insert(c.Start, c.Text).Insert(c.SelStart, "|");
    }

    private const string A = "[a.png](Attachments/a.png)", B = "[b.png](Attachments/b.png)";

    [TestMethod] public void One_link_stands_like_a_word()
    {
        Assert.AreEqual($"see {A}| here", Put("see | here", "a.png"));
        Assert.AreEqual($"- {A}|", Put("- |", "a.png"));
    }

    [TestMethod] public void Several_have_a_line_each_and_stay_in_their_item()
    {
        Assert.AreEqual($"{A}\n{B}|\nnext", Put("|\nnext", "a.png", "b.png"));
        Assert.AreEqual($"see\n{A}\n{B}|\n here", Put("see| here", "a.png", "b.png"));
        Assert.AreEqual($"- {A}\n  {B}|\n- c", Put("- |\n- c", "a.png", "b.png"));
        Assert.AreEqual($"- ✅ {A}\n  {B}|", Put("- ✅ |", "a.png", "b.png"));
        Assert.AreEqual($"1. see\n   {A}\n   {B}|", Put("1. see|", "a.png", "b.png"));
        Assert.IsTrue(MarkdownStyle.Of($"- {A}\n  {B}")[1] is { Block: MdBlock.Continuation, Hrefs.Length: 1 });
    }

    [TestMethod] public void In_a_cell_they_stand_side_by_side() =>
        StringAssert.StartsWith(Attachments.Links("| \t|\n|---|", 2, 0, ["a.png", "b.png"]).Text, $"{A} {B}");

    private static void InFolder(Action<string> test)
    {
        var dir = Directory.CreateTempSubdirectory("twin-att").FullName;
        try { test(dir); } finally { Directory.Delete(dir, true); }
    }

    [TestMethod] public void Files_are_copied_beside_the_text_and_never_written_over() => InFolder(dir =>
    {
        var note = Path.Combine(dir, "n.md"); var there = Path.Combine(dir, Attachments.Folder);
        string Make(string sub, string text) { var p = Path.Combine(Directory.CreateDirectory(Path.Combine(dir, sub)).FullName, "a.txt"); File.WriteAllText(p, text); return p; }
        var (one, two) = (Make("1", "one"), Make("2", "other"));
        var (names, problem) = Attachments.Store(note, [Attachment.File(one), Attachment.File(two), new("Image.png", Bytes: [1, 2])]);
        CollectionAssert.AreEqual(new[] { "a.txt", "a (2).txt", "Image.png" }, names);
        Assert.AreEqual("", problem);
        Assert.AreEqual("other", File.ReadAllText(Path.Combine(there, "a (2).txt")));
        Assert.IsTrue(File.Exists(one), "a copy, the file stays");
        // again: the copy that is there does; and so does a file that lies there
        CollectionAssert.AreEqual(new[] { "a.txt", "a (2).txt" }, Attachments.Store(note, [Attachment.File(one), Attachment.File(Path.Combine(there, "a (2).txt"))]).Names);
        Assert.AreEqual(3, Directory.GetFiles(there).Length);
    });

    [TestMethod] public void What_cannot_be_stored_is_told_and_the_rest_is() => InFolder(dir =>
    {
        var note = Path.Combine(dir, "n.md"); var file = Path.Combine(dir, "f.txt"); File.WriteAllText(file, "x");
        var (none, _) = Attachments.Store(note, [Attachment.File(dir)]);
        Assert.AreEqual(0, none.Count); Assert.IsFalse(Directory.Exists(Path.Combine(dir, Attachments.Folder)), "no empty folder is left");
        var (names, problem) = Attachments.Store(note, [Attachment.File(Path.Combine(dir, "gone.txt")), Attachment.File(file)]);
        CollectionAssert.AreEqual(new[] { "f.txt" }, names);
        StringAssert.Contains(problem, "gone.txt");
        Assert.AreEqual(1, Directory.GetFiles(Path.Combine(dir, Attachments.Folder)).Length);
    });

    [TestMethod] public void Only_files_that_are_there_are_found() => InFolder(dir =>
    {
        var file = Path.Combine(dir, "f.png"); File.WriteAllText(file, "xyz");
        var found = Attachments.Find([file, dir, Path.Combine(dir, "none.png")]);
        Assert.AreEqual((3L, "png"), (found[file]!.Size, found[file]!.Ext));
        Assert.IsNull(found[dir]); Assert.IsNull(found[Path.Combine(dir, "none.png")]);
    });
}
