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
}
