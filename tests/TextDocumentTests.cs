using System.Text;
using Twin;

namespace Twin.Tests;

// A file while it is edited: saving it the way it was written, going back, and never writing over somebody else's change.
[TestClass]
public class TextDocumentTests
{
    private sealed class Store(byte[] bytes) : ITextStore
    {
        public byte[] Bytes = bytes; public int Writes; public bool Broken, Deaf;
        public bool ReadOnly { get; set; }
        public byte[] Read(int limit) => Bytes;
        public void Write(byte[] b) { if (Broken) throw new IOException("disk full"); Writes++; if (!Deaf) Bytes = b; }
    }

    private static byte[] U(string s) => Encoding.UTF8.GetBytes(s);
    private static (Store, TextDocument) Open(byte[] bytes)
    {
        var s = new Store(bytes); var (doc, why) = TextDocument.Open(s);
        Assert.IsNotNull(doc, why);
        return (s, doc);
    }

    [TestMethod] public void Saves_with_the_line_ends_and_the_mark_the_file_had()
    {
        foreach (var (enc, nl) in new (Encoding, string)[] { (new UTF8Encoding(false), "\r\n"), (new UTF8Encoding(true), "\n"), (new UnicodeEncoding(false, true), "\r") })
        {
            var (s, d) = Open(enc.GetPreamble().Concat(enc.GetBytes($"a{nl}b{nl}")).ToArray());
            Assert.AreEqual("a\nb\n", d.Text);
            d.Edit("a\nž\nb\n");
            Assert.AreEqual(SaveResult.Saved, d.Save().Result);
            CollectionAssert.AreEqual(enc.GetPreamble().Concat(enc.GetBytes($"a{nl}ž{nl}b{nl}")).ToArray(), s.Bytes);
        }
    }

    [TestMethod] public void Half_a_character_does_not_keep_the_rest_from_being_saved()
    {
        var (s, d) = Open(U("a"));
        d.Edit("a \uDC49 b");
        Assert.AreEqual(SaveResult.Saved, d.Save().Result);
        CollectionAssert.AreEqual(U("a \uFFFD b"), s.Bytes);
        d.Accept();
    }

    [TestMethod] public void Untouched_text_is_not_written_and_going_back_restores_the_very_bytes()
    {
        var bytes = U("a\r\nb\nc");      // mixed line ends
        var (s, d) = Open(bytes);
        Assert.AreEqual(SaveResult.Unchanged, d.Save().Result);
        d.Edit("x"); Assert.IsTrue(d.Changed); d.Save();
        d.Edit(d.OriginalText); Assert.IsFalse(d.Changed); Assert.IsTrue(d.Unsaved);
        d.Save();
        CollectionAssert.AreEqual(bytes, s.Bytes);
        Assert.AreEqual(2, s.Writes);
    }

    [TestMethod] public void A_change_made_by_somebody_else_is_not_written_over()
    {
        var (s, d) = Open(U("a"));
        d.Edit("mine"); s.Bytes = U("theirs");
        Assert.AreEqual(SaveResult.ChangedElsewhere, d.Save().Result);
        CollectionAssert.AreEqual(U("theirs"), s.Bytes);
    }

    [TestMethod] public void A_text_that_began_empty_has_nothing_to_discard()
    {
        var (_, empty) = Open(U("")); empty.Edit("x");
        Assert.IsTrue(empty.Changed); Assert.IsFalse(empty.CanDiscard, "it would only be emptied");
        var (_, d) = Open(U("a")); Assert.IsFalse(d.CanDiscard);
        d.Edit(""); Assert.IsTrue(d.CanDiscard);
    }

    [TestMethod] public void Accepted_text_is_what_there_is_to_go_back_to()
    {
        var (s, d) = Open(U("a")); d.Edit("b");
        d.Accept();
        Assert.IsFalse(d.Changed); Assert.AreEqual("b", d.OriginalText); Assert.IsTrue(d.Unsaved, "not saved by that");
        d.Save(); CollectionAssert.AreEqual(U("b"), s.Bytes);
        d.Edit("c"); d.Edit(d.OriginalText); d.Save(); CollectionAssert.AreEqual(U("b"), s.Bytes);
    }

    [TestMethod] public void Under_another_name_the_text_goes_on_and_can_still_be_taken_back()
    {
        var (s, d) = Open(U("a")); d.Edit("b");
        var to = new Store(s.Bytes);
        Assert.ThrowsExactly<IOException>(() => d.Move(to, () => throw new IOException("in use")));
        d.Save(); Assert.AreEqual(1, s.Writes, "not renamed: the file it was");
        d.Move(to, () => to.Bytes = s.Bytes);
        d.Edit("c"); Assert.AreEqual(SaveResult.Saved, d.Save().Result);
        CollectionAssert.AreEqual(U("c"), to.Bytes); Assert.AreEqual(1, s.Writes);
        Assert.IsTrue(d.Changed); Assert.AreEqual("a", d.OriginalText);
    }

    [TestMethod] public void What_cannot_be_saved_is_kept_as_a_copy()
    {
        var dir = Directory.CreateTempSubdirectory("twin-keep").FullName;
        try
        {
            foreach (var broken in new[] { true, false })
            {
                var (s, d) = Open(U("a"));
                if (broken) s.Broken = true; else s.Deaf = true;      // (a write that fails, one that does not arrive)
                d.Edit("typed");
                StringAssert.Contains(d.Finish("a.txt", dir), "not saved");
            }
            Assert.IsTrue(Directory.GetFiles(dir).All(f => File.ReadAllText(f) == "typed" && f.EndsWith("a.txt")));
            Assert.AreEqual(2, Directory.GetFiles(dir).Length);
            var (_, ok) = Open(U("a")); ok.Edit("b");
            Assert.AreEqual("", ok.Finish("a.txt", dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod] public void What_could_not_be_written_back_as_it_is_is_not_edited()
    {
        Assert.AreEqual("Not a text file", TextDocument.Open(new Store(new byte[] { 1, 0, 2 })).Why);
        Assert.AreEqual("Read-only file", TextDocument.Open(new Store(U("a")) { ReadOnly = true }).Why);
        Assert.AreEqual("Too large to edit here", TextDocument.Open(new Store(new byte[TextDocument.MaxBytes + 1])).Why);
        Assert.IsNull(TextDocument.Open(new Store(new byte[] { 0xFF, 0xFE, (byte)'a' })).Doc);      // half a UTF-16 character
    }

    [TestMethod] public void A_local_file_is_replaced_in_place_and_keeps_nothing_behind()
    {
        var dir = Directory.CreateTempSubdirectory("twin-store").FullName;
        try
        {
            var path = Path.Combine(dir, "a.txt"); File.WriteAllText(path, "a");
            var (d, _) = TextDocument.Open(TextStores.For(path));
            d!.Edit("b");
            Assert.AreEqual(SaveResult.Saved, d.Save().Result);
            Assert.AreEqual("b", File.ReadAllText(path));
            Assert.AreEqual(1, Directory.GetFiles(dir).Length);
            File.Delete(path); d.Edit("c");
            Assert.AreEqual(SaveResult.Failed, d.Save().Result);      // a deleted file is not brought back
            Assert.IsFalse(File.Exists(path));
        }
        finally { Directory.Delete(dir, true); }
    }
}
