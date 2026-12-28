using System.Drawing.Imaging;
using Twin;

namespace Twin.Tests;

// Links and thumbnails in the box: where they stand, what a point of it leads to, and what pasting files makes of the text.
public partial class TextEditorTests
{
    private sealed class RedPictures : IThumbnailSource
    {
        public Bitmap? Load(string path, int size, out bool pending) { pending = false; var b = new Bitmap(150, 100); using var g = Graphics.FromImage(b); g.Clear(Color.Red); return b; }
        public Bitmap? Direct(string path, int size) => null;
        public bool Handles(string extension) => true;
        public bool OnDisk(string path) => true;
        public (int W, int H, int Orient) Shape(string path) => (150, 100, 0);
    }

    private static void WithMedia(Action<TextEditor, string> test, string content, string ext = ".md") 
    {
        var was = TextEditor.Pictures;
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Attachments")).FullName;
        try
        {
            TextEditor.Pictures = new Thumbnails(new RedPictures(), () => Environment.TickCount64, ms => Task.Delay(ms));
            File.WriteAllBytes(Path.Combine(dir, "twin-test.png"), [1]);
            OnItsThread((editor, path) =>
            {
                using var window = new Unseen { ClientSize = new Size(600, 500) };
                editor.Size = window.ClientSize;
                window.Controls.Add(editor); window.Show();
                // what the links lead to is asked for in the background: wait until it is known
                var files = System.Text.RegularExpressions.Regex.Matches(content, @"\]\(([^)]+)\)").Select(m => m.Groups[1].Value).Where(a => !a.StartsWith("http")).ToList();
                int there = files.Count(a => a == PicFile);
                Until(() => files.TrueForAll(a => a == PicFile || editor.Missing(a)) && editor.ThumbsShown.Count(t => !t.Seen.IsEmpty) == there, "the linked files are known");
                Wait(Task.Delay(30));
                test(editor, path);
            }, content, ext);
        }
        finally { TextEditor.Pictures = was; File.Delete(Path.Combine(dir, "twin-test.png")); if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
    }

    [TestMethod] public void Pictures_and_marks_under_a_folded_item_are_not_seen() => WithMedia((editor, _) =>
    {
        Assert.AreEqual(1, editor.ThumbsShown.Count(t => !t.Seen.IsEmpty));
        editor.ShowLevel(1); Wait(Task.Delay(30));
        Assert.AreEqual(0, editor.ThumbsShown.Count);
        Assert.AreEqual(0, editor.MissingShown.Count);
        Assert.IsFalse(editor.Input.Controls.Cast<Control>().Any(c => c.GetType().Name is "ThumbView" or "MissingMark" && c.Visible));
        editor.ShowLevel(0); Wait(Task.Delay(100));
        Assert.AreEqual(1, editor.ThumbsShown.Count(t => !t.Seen.IsEmpty));
        Assert.AreEqual(1, editor.MissingShown.Count);
    }, $"- a\n  - {Pic}\n  - [gone](no-such-file.md)\nend");

    [TestMethod] public void A_folded_item_hides_the_thumbnail_of_its_own_line() => WithMedia((editor, _) =>
    {
        int below = editor.Input.GetPositionFromCharIndex(editor.Input.Text.IndexOf("end", StringComparison.Ordinal)).Y;
        editor.BeginEdit();
        void Fold(Action<MarkdownFolds> change) { typeof(TextEditor).GetMethod("Fold", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(editor, new object[] { change, 0 }); Wait(Task.Delay(60)); }
        Fold(f => f.Toggle(0));
        Assert.AreEqual(0, editor.ThumbsShown.Count);
        Assert.IsTrue(editor.Input.GetPositionFromCharIndex(editor.Input.Text.IndexOf("end", StringComparison.Ordinal)).Y < below - 50, "its room goes, too");
        Fold(f => f.Toggle(0));
        Assert.AreEqual(1, editor.ThumbsShown.Count(t => !t.Seen.IsEmpty));
    }, $"- {Pic}\nend");

    private static Point On(TextEditor e, string word) { var p = e.Input.GetPositionFromCharIndex(e.Input.Text.IndexOf(word, StringComparison.Ordinal) + 1); return new(p.X + 2, p.Y + 8); }

    private const string PicFile = "Attachments/twin-test.png", Pic = $"[pic]({PicFile})";

    [TestMethod] public void A_thumbnail_stands_under_the_words_of_its_item_and_leads_to_the_file() => WithMedia((editor, _) =>
    {
        var box = editor.Input;
        Assert.AreEqual(4, editor.ThumbsShown.Count);
        foreach (var (word, next, n) in new[] { ("pic", "- two", 0), ("two", "  - deep", 1), ("deep", "after", 2) })
        {
            var at = editor.ThumbsShown[n].Seen;
            var line = box.GetPositionFromCharIndex(box.Text.IndexOf(word, StringComparison.Ordinal));
            Assert.IsTrue(Math.Abs(at.X - line.X) <= 3, $"{word}: {at} under {line}");
            Assert.IsTrue(at.Top >= line.Y + 15, $"{word}: {at} under {line}");
            Assert.IsTrue(at.Bottom <= box.GetPositionFromCharIndex(box.Text.IndexOf(next, StringComparison.Ordinal)).Y, $"{word}: {at} above the next line");
            Assert.AreEqual(1.5, at.Width / (double)at.Height, 0.05);
            Assert.AreEqual(("Attachments/twin-test.png", true), editor.LinkAt(new(at.X + 5, at.Y + 5)));
        }
        // the last line has its room, too
        var last = editor.ThumbsShown[3].Seen;
        Assert.IsTrue(last.Top >= box.GetPositionFromCharIndex(box.TextLength).Y + 15, $"{last}");
        Assert.IsFalse(editor.Changed); Assert.IsFalse(box.CanUndo);
    }, $"- {Pic}\n- two {Pic}\n  - deep {Pic}\n\nafter\n{Pic}");

    [TestMethod] public void A_cell_is_as_wide_as_its_thumbnail_and_hides_the_address() => WithMedia((editor, _) =>
    {
        var box = editor.Input;
        editor.EndEditing(); Wait(Task.Delay(100));
        int Cell(string word) => box.GetPositionFromCharIndex(box.Text.IndexOf(word, StringComparison.Ordinal)).X;
        Assert.AreEqual(Cell("right"), Cell("below"));
        var at = editor.ThumbsShown.Single().Seen;
        Assert.IsTrue(at.Right < Cell("right"), $"{at} {Cell("right")}");
        Assert.IsTrue(Cell("right") < at.Right + 60, $"the address takes no room: {at} {Cell("right")}");
        Assert.IsTrue(at.Bottom <= box.GetPositionFromCharIndex(box.Text.IndexOf("left", StringComparison.Ordinal)).Y);
        Assert.AreEqual("http://x.org", editor.LinkAt(On(editor, "below"))?.Address);
    }, $"| {Pic} | right |\n|---|---|\n| left | [below](http://x.org) |\n\nend");

    [TestMethod] public void Only_the_words_of_a_link_lead_somewhere() => WithMedia((editor, path) =>
    {
        Assert.AreEqual(("http://x", false), editor.LinkAt(On(editor, "words")));
        Assert.AreEqual(("https://y.org", false), editor.LinkAt(On(editor, "https://y.org")));
        Assert.IsNull(editor.LinkAt(On(editor, "see")));
        var end = On(editor, "y.org");
        Assert.IsNull(editor.LinkAt(new(end.X + 200, end.Y)), "nor the room behind the line");
        (LinkKind, string) opened = default;
        editor.LinkOpened += (k, t) => opened = (k, t);
        editor.OpenLink("Attachments/a%20b.pdf");
        Assert.AreEqual((LinkKind.File, Path.Combine(Path.GetDirectoryName(path)!, "Attachments", "a b.pdf")), opened);
    }, "- see [words](http://x) or https://y.org");

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern nint Send(nint h, int msg, nint w, nint l);
    private static void ClickOn(TextEditor e, Point p)
    {
        nint at = p.Y << 16 | p.X;
        Send(e.Input.Handle, 0x201, 1, at); Send(e.Input.Handle, 0x202, 0, at);
        Wait(Task.Delay(30));
    }
    // A second click so soon after one that opened something would be a double click, which opens nothing.
    private static void NoDoubleClick() => Wait(Task.Delay(SystemInformation.DoubleClickTime + 50));

    [TestMethod] public void A_click_opens_a_link_while_reading_and_a_thumbnail_always() => WithMedia((editor, _) =>
    {
        var opened = new List<string>();
        editor.LinkOpened += (_, t) => opened.Add(Path.GetFileName(t));
        ClickOn(editor, On(editor, "words"));
        Assert.AreEqual("", string.Join(",", opened), "while editing it puts the cursor there");
        var thumb = editor.ThumbsShown.Single().Seen;
        ClickOn(editor, new(thumb.X + 20, thumb.Y + 20));
        Assert.AreEqual("twin-test.png", string.Join(",", opened));
        editor.EndEditing(); NoDoubleClick();
        ClickOn(editor, On(editor, "words")); NoDoubleClick();
        ClickOn(editor, On(editor, "plain"));
        thumb = editor.ThumbsShown.Single().Seen;
        ClickOn(editor, new(thumb.X + 20, thumb.Y + 20));
        Assert.AreEqual("twin-test.png,b.md,twin-test.png", string.Join(",", opened));
    }, $"plain [words](b.md) end\n\n{Pic}\n\nlast");

    [TestMethod] public void Pasted_files_are_stored_and_linked_as_one_step() => WithMedia((editor, path) =>
    {
        var box = editor.Input;
        var dir = Directory.CreateTempSubdirectory("twin-paste").FullName;
        var made = new List<string>();
        try
        {
            var files = new[] { "x 1.png", "y.pdf" }.Select(n => Path.Combine(dir, Guid.NewGuid().ToString("N") + n)).ToList();
            foreach (var f in files) { File.WriteAllText(f, "x"); made.Add(Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileName(f))); }
            box.Select(box.Text.Length, 0);
            Wait(editor.Attach(files.ConvertAll(Attachment.File))); Until(() => editor.ThumbsShown.Count > 0, "the picture is shown"); Wait(Task.Delay(30));
            var links = files.Select(f => LinkTarget.Write(Path.GetFileName(f))).ToList();
            Assert.AreEqual($"- one\n  {links[0]}\n  {links[1]}", box.Text);
            Assert.IsTrue(made.TrueForAll(File.Exists)); Assert.IsFalse(box.ReadOnly);
            Assert.AreEqual(1, editor.ThumbsShown.Count, "of the picture only");
            box.Undo();
            Assert.AreEqual("- one", box.Text);
        }
        finally { Directory.Delete(dir, true); made.ForEach(File.Delete); }
    }, "- one");

    [TestMethod] public void A_link_to_a_file_that_is_not_there_is_marked_until_it_is() => WithMedia((editor, path) =>
    {
        var box = editor.Input;
        var file = Path.Combine(Path.GetDirectoryName(path)!, "twin-gone.txt");
        editor.EndEditing(); Wait(Task.Delay(100));
        // behind its words, and before those that follow
        void Marked()
        {
            var mark = editor.MissingShown.Single();
            Assert.IsTrue(mark.Left >= box.GetPositionFromCharIndex(box.Text.IndexOf("gone", StringComparison.Ordinal) + 4).X, $"{mark}");
            Assert.IsTrue(mark.Right <= box.GetPositionFromCharIndex(box.Text.IndexOf("after", StringComparison.Ordinal)).X, $"{mark}");
        }
        Marked();
        try
        {
            File.WriteAllText(file, "x");
            editor.LookAgain(); Until(() => editor.MissingShown.Count == 0, "it has come");
        }
        finally { File.Delete(file); }
        editor.LookAgain(); Until(() => editor.MissingShown.Count == 1, "it is gone again");
        Marked();
        Assert.IsFalse(editor.Changed);
    }, $"- [gone](twin-gone.txt) after\n- {Pic}\n- [web](http://x.org)");

    // Of any link, in a line of its own, a list or a table.
    [TestMethod]
    [DataRow("[words](http://x.org/a)", "{0}")] [DataRow("[words](b%20c.md)", "- one {0} two")] [DataRow("![words](c.png)", "| {0} | b |\n|---|---|\n| c | d |")]
    public void A_links_definition_is_copied_and_pasted(string link, string around) => WithMedia((editor, _) =>
    {
        var box = editor.Input;
        editor.Input.Focus();
        DataObject? copied = null;
        var was = TextEditor.ToClipboard; TextEditor.ToClipboard = d => copied = d;
        try
        {
            int at = box.Text.IndexOf(link, StringComparison.Ordinal), words = box.Text.IndexOf("words", StringComparison.Ordinal);
            box.Select(words + 2, 0); Wait(Task.Delay(50));      // the cursor in it: all of it is seen
            box.Select(at, link.Length); editor.Copy();
            Assert.AreEqual(link, copied!.GetData(DataFormats.UnicodeText)); Assert.AreEqual(link, copied.GetData("Twin.Markdown"));
            Assert.IsFalse(copied.GetDataPresent(DataFormats.Html));
            int address = box.Text.IndexOf("](", StringComparison.Ordinal) + 2;
            box.Select(address, 4); editor.Copy();
            Assert.AreEqual(box.Text.Substring(address, 4), copied!.GetData(DataFormats.UnicodeText));
            // only read, its words are what is seen; Twin gets the link with them
            editor.EndEditing(); Wait(Task.Delay(50));
            box.Select(words, 5); editor.Copy();
            Assert.AreEqual("words", copied!.GetData(DataFormats.UnicodeText)); Assert.AreEqual(link, copied.GetData("Twin.Markdown"));
            box.Select(words, 3); editor.Copy();
            Assert.AreEqual("wor", copied!.GetData("Twin.Markdown"));
        }
        finally { TextEditor.ToClipboard = was; }
    }, string.Format(around, link) + "\n\nend");

    [TestMethod] public void A_copied_link_is_a_link_again_in_a_cell() => WithMedia((editor, _) =>
    {
        editor.Input.Select(2, 1);
        editor.PasteText("[a \\| b](http://x)", source: true);
        StringAssert.StartsWith(editor.Input.Text, "| [a \\| b](http://x)");
    }, "| a | b |\n|---|---|\n| c | d |");

    [TestMethod] public void An_address_pasted_over_words_links_them() => WithMedia((editor, _) =>
    {
        editor.Input.Select(4, 5);
        editor.PasteText("https://x.org/a\r\n");
        Assert.AreEqual("see [words](https://x.org/a) here", editor.Input.Text);
        editor.PasteText("plain");
        Assert.AreEqual("see [words](https://x.org/a)plain here", editor.Input.Text);
    }, "see words here");
}
