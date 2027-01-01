using Twin;
using static Twin.Tests.UiThread;

namespace Twin.Tests;

// A text file that is made Markdown.
public partial class TextEditorTests
{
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
