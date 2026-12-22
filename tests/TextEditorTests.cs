using Twin;

namespace Twin.Tests;

// The editor on its own, with Windows' rich edit box: what it shows is what it saves.
[TestClass]
[DoNotParallelize]
public class TextEditorTests
{
    // The box wants a single-threaded apartment with a message loop, as in the window: the test pumps it while it waits.
    private static void Wait(Task task)
    {
        var until = Environment.TickCount64 + 10_000;
        while (!task.IsCompleted && Environment.TickCount64 < until) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(5); }
        Assert.IsTrue(task.IsCompleted, "timed out");
        task.GetAwaiter().GetResult();
    }

    private static void OnItsThread(Action<TextEditor, string> test, string content)
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                File.WriteAllText(path, content);
                using var editor = new TextEditor();
                Wait(editor.Open(path));
                test(editor, path);
            }
            catch (Exception ex) { failed = ex; }
            finally { File.Delete(path); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); thread.Join();
        if (failed != null) Assert.Fail(failed.ToString());
    }

    [TestMethod] public void Typing_is_saved_and_discarding_brings_the_file_back() => OnItsThread((editor, path) =>
    {
        Assert.IsFalse(editor.Changed);
        Assert.IsTrue(editor.PlainText);
        var two = editor.Input.Text.IndexOf("two", StringComparison.Ordinal);
        Assert.IsTrue(editor.Input.GetPositionFromCharIndex(two).X < 40, "a tab is four characters");
        editor.Input.Select(0, 0); editor.Input.SelectedText = "new ";
        Assert.IsTrue(editor.Changed);
        Wait(editor.Save());
        Assert.AreEqual("new one\r\n\ttwo žluťoučký\r\n", File.ReadAllText(path));
        editor.Discard();
        var last = editor.Finish(); Wait(last);
        Assert.AreEqual("", last.Result);
        Assert.AreEqual("one\r\n\ttwo žluťoučký\r\n", File.ReadAllText(path));
    }, "one\r\n\ttwo žluťoučký\r\n");

    [TestMethod] public void Discarding_can_be_undone() => OnItsThread((editor, _) =>
    {
        Assert.AreEqual(1, editor.Input.SelectionStart);      // the cursor waits behind the last character
        editor.Input.SelectedText = "x";
        editor.Discard();
        Assert.AreEqual("a", editor.Input.Text);
        editor.Input.Undo();
        Assert.AreEqual("ax", editor.Input.Text);
    }, "a");
}
