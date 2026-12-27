namespace Twin.Tests;

// One click left of a paragraph selects it; what is copied of a list item then, and of its words selected alone.
public partial class TextEditorTests
{
    private const string Items = "intro\n\n- one\n  more\n  - sub\n- two\nend";

    [TestMethod] public void A_click_in_the_margin_selects_the_item_and_it_is_copied_as_one() => InWindow((editor, box) =>
    {
        DataObject? copied = null;
        var was = TextEditor.ToClipboard; TextEditor.ToClipboard = d => copied = d;
        try
        {
            foreach (var edit in new[] { false, true })
            {
                if (edit) editor.BeginEdit(); else editor.EndEditing();
                editor.SelectParagraphAt(box.Top + At(box, "two").Y + 5);
                Assert.AreEqual("- two\n", box.SelectedText);
                editor.Copy();
                Assert.AreEqual("• two", ((string)copied!.GetData(DataFormats.UnicodeText)!).TrimEnd());
                editor.SelectParagraphAt(box.Top + At(box, "more").Y + 5);
                Assert.AreEqual("- one\n  more\n", box.SelectedText);
                box.Select(box.Text.IndexOf("two", StringComparison.Ordinal), 3); editor.Copy();
                Assert.AreEqual("two", copied.GetData(DataFormats.UnicodeText));
                editor.SelectParagraphAt(box.Top + At(box, "intro").Y + 5);
                Assert.AreEqual("intro\n", box.SelectedText);
            }
        }
        finally { TextEditor.ToClipboard = was; }
    }, Items);

    [TestMethod] public void An_item_taken_whole_is_pasted_as_an_item() => InWindow((editor, box) =>
    {
        editor.BeginEdit();
        box.Select(box.Text.IndexOf("end", StringComparison.Ordinal) - 1, 0);
        box.Select(box.Text.IndexOf("two", StringComparison.Ordinal) + 3, 0);
        editor.PasteText("- new\n", source: true);
        Assert.AreEqual("intro\n\n- one\n  more\n  - sub\n- two\n- new\nend", box.Text);
    }, Items);

    [TestMethod] public void A_drag_from_the_margin_takes_all_it_passes() => InWindow((editor, box) =>
    {
        int Beside(string word) => box.Top + At(box, word).Y + 5;
        editor.BeginEdit();
        editor.SelectParagraphAt(Beside("more"));
        editor.DragParagraphsTo(Beside("two"));
        Assert.AreEqual("- one\n  more\n  - sub\n- two\n", box.SelectedText);
        editor.DragParagraphsTo(Beside("intro"));
        Assert.AreEqual("intro\n\n- one\n  more\n", box.SelectedText);
        editor.EndParagraphDrag();
        editor.DragParagraphsTo(Beside("end"));
        Assert.AreEqual("intro\n\n- one\n  more\n", box.SelectedText);
    }, Items);

    // the box must not take the unseen mark with them
    [TestMethod] public void Words_of_an_item_selected_by_keys_are_copied_without_the_bullet() => InWindow((editor, box) =>
    {
        DataObject? copied = null;
        var was = TextEditor.ToClipboard; TextEditor.ToClipboard = d => copied = d;
        try
        {
            editor.EndEditing();
            box.Select(box.Text.IndexOf("two", StringComparison.Ordinal), 0);
            box.Select(box.SelectionStart, 3);
            editor.Copy();
            Assert.AreEqual("two", copied!.GetData(DataFormats.UnicodeText));
        }
        finally { TextEditor.ToClipboard = was; }
    }, Items);
}
