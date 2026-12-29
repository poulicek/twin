using Twin;
using static Twin.Tests.UiThread;

namespace Twin.Tests;

// A new text, before and after its file is made.
public partial class TextEditorTests
{
    [TestMethod] public void A_new_text_is_Markdown_and_is_converted_under_its_own_name() => OnItsThread((editor, path) =>
    {
        var was = TextEditor.AskConvert;
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            TextEditor.AskConvert = (_, _, _) => true;
            var draft = new TextDraft(new DiskPlace(), dir) { Title = "Plan" };
            editor.OpenDraft(draft);
            editor.Input.SelectedText = "word";
            editor.Input.Select(0, 4);
            Wait(editor.Format(MdCmd.Bold));
            Wait(editor.Finish());
            Assert.IsTrue(File.Exists(Path.Combine(dir, "Plan.md")), $"[{draft.Title}] [{draft.Path}] " + editor.Status + " | " + string.Join(", ", Directory.GetFiles(dir).Select(Path.GetFileName)) + " | " + editor.Input.Text);
            Assert.AreEqual("**word**", File.ReadAllText(Path.Combine(dir, "Plan.md")));
            Assert.AreEqual("Plan.md", Path.GetFileName(Directory.GetFiles(dir).Single()));
        }
        finally { TextEditor.AskConvert = was; Directory.Delete(dir, true); }
    }, "x");

    [TestMethod] public void A_text_being_converted_stays_locked_and_is_not_discarded() => OnItsThread((editor, path) =>
    {
        var was = TextEditor.AskConvert;
        try
        {
            editor.Input.Select(8, 0); editor.Input.SelectedText = " three";
            editor.Input.Select(0, 3);
            bool? locked = null; string during = "";
            TextEditor.AskConvert = (_, _, _) =>
            {
                editor.BeginEdit(); editor.Rescale(); editor.Discard();
                (locked, during) = (editor.Input.ReadOnly, editor.Input.Text);
                return true;
            };
            Wait(editor.Format(MdCmd.Bold));
            Assert.AreEqual(true, locked); Assert.AreEqual("one two  three", during);
            Assert.AreEqual("**one** two  three", editor.Input.Text); Assert.IsFalse(editor.Input.ReadOnly, "converted: typing goes on");
            // another text is not locked by what is still done with the one before it
            var other = Path.ChangeExtension(path, ".other.txt"); File.WriteAllText(other, "four");
            try
            {
                Wait(editor.Open(other)); editor.BeginEdit(); editor.Input.Select(0, 4);
                TextEditor.AskConvert = (_, _, _) => { Wait(editor.Open(path = Path.ChangeExtension(path, ".md"))); editor.BeginEdit(); locked = editor.Input.ReadOnly; return true; };
                Wait(editor.Format(MdCmd.Bold));
                Assert.AreEqual(false, locked); Assert.IsFalse(editor.Input.ReadOnly);
                Assert.AreEqual("four", File.ReadAllText(other), "left meanwhile: not converted");
            }
            finally { Wait(editor.Finish()); File.Delete(other); File.Delete(Path.ChangeExtension(path, ".md")); }
        }
        finally { TextEditor.AskConvert = was; }
    }, "one two ");
}
