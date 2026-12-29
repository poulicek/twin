using static Twin.Tests.UiThread;

namespace Twin.Tests;

// How the tests of the text view get one and use it as a user does.
public partial class TextEditorTests
{
    private static void OnItsThread(Action<TextEditor, string> test, string content, string ext = ".txt") => Run(() =>
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ext);
        Exception? failed = null;
        try
        {
            File.WriteAllText(path, content);
            using var editor = new TextEditor();
            Wait(editor.Open(path));
            Assert.IsTrue(editor.Input.ReadOnly, "only read at first");
            editor.BeginEdit();
            try { test(editor, path); } catch (Exception ex) { failed = ex; }
        }
        catch (Exception ex) { failed ??= ex; }      // (the first one says why)
        finally { Until(() => { try { File.Delete(path); return true; } catch (IOException) { return false; } }, "the text is let go (it may still be being saved)"); }
        if (failed != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();
    });

    // In a window, edited, with the keys unless `focus` is false.
    private static void InWindow(Action<TextEditor, RichTextBox> test, string text, Size? size = null, string ext = ".md", bool focus = true) => OnItsThread((editor, _) =>
    {
        editor.Size = size ?? new(500, 407);
        using var window = new Unseen { ClientSize = editor.Size };
        window.Controls.Add(editor); window.Show();
        if (focus) editor.Input.Focus();
        Settle();
        test(editor, editor.Input);
    }, text, ext);

    private static Point At(RichTextBox box, string word) => box.GetPositionFromCharIndex(box.Text.IndexOf(word, StringComparison.Ordinal));

    // `left`: so far before the item's words
    private static void Click(RichTextBox box, string word, int left)
    {
        var p = At(box, word);
        UiThread.Click(box, new(p.X - left * box.DeviceDpi / 96, p.Y + 9 * box.DeviceDpi / 96));
    }
    private const int Arrow = 25;

    private static void Type(RichTextBox box, char c) { SendMessageW(box.Handle, 0x102, c, 0); Settle(); }

    // A key that is the editor's own.
    private static void Press(TextEditor editor, Keys key)
    {
        Assert.IsTrue(editor.TakesKey(key), key.ToString());
        Settle();
    }

    // As the message loop does it: the editor's key first, else the box's own.
    private static void Key(TextEditor editor, RichTextBox box, Keys key)
    {
        if (!editor.TakesKey(key)) { SendMessageW(box.Handle, 0x100, (nint)(key & Keys.KeyCode), 0); if (key == Keys.Back) SendMessageW(box.Handle, 0x102, 8, 0); }
        Settle();
    }
}
