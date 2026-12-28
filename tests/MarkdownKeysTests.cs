using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Twin.Tests;

[TestClass]
public class MarkdownKeysTests
{
    private static string? Press(string text, int at, Keys key, int length = 0) =>
        !MarkdownKeys.TryPress(text, at, length, key, false, out var c) ? null : c is not { } x ? text : text.Remove(x.Start, x.Length).Insert(x.Start, x.Text);

    [TestMethod]
    public void Ctrl_Enter_breaks_a_line_without_ending_the_paragraph()
    {
        const Keys key = Keys.Control | Keys.Enter;
        Assert.AreEqual("ab  \ncd", Press("abcd", 2, key));
        Assert.AreEqual("ab  \ncd", Press("ab  cd", 4, key), "no more spaces than needed");
        Assert.AreEqual("ab\\\ncd", Press("ab\\cd", 3, key));
        Assert.AreEqual("\nab", Press("ab", 0, key));
        Assert.AreEqual("# ab\n", Press("# ab", 4, key));
        Assert.AreEqual("- a\n  ", Press("- a", 3, key), "a further line of the item, as Shift+Enter");
        Assert.AreEqual("ab  \nef", Press("abcdef", 2, key, 2));
    }

    [TestMethod]
    public void A_table_comes_before_the_list()
    {
        const string nested = "- a\n  | b\t|\n  |---|\n  | c\t|";
        Assert.AreEqual(4, Press(nested, nested.Length - 2, Keys.Enter)!.Split('\n').Length - 1);      // a row, no new item
    }

    [TestMethod]
    public void In_a_list_Tab_nests_and_Enter_makes_an_item()
    {
        Assert.AreEqual("- a\n  - b", Press("- a\n- b", 7, Keys.Tab));
        Assert.AreEqual("- a\n- ", Press("- a", 3, Keys.Enter));
    }

    [TestMethod]
    public void Plain_text_keeps_the_box_keys_but_Shift_Tab_and_Shift_Enter()
    {
        Assert.IsNull(Press("abc", 3, Keys.Enter));
        Assert.IsNull(Press("abc", 1, Keys.Tab)); Assert.AreEqual("| abc\t| \t|\n|---|---|", Press("abc", 3, Keys.Tab));      // (behind a typed line: a table)
        Assert.IsNull(Press("abc", 1, Keys.Back));
        Assert.AreEqual("abc", Press("  abc", 4, Keys.Shift | Keys.Tab));
        Assert.AreEqual("a\nc", Press("abc", 1, Keys.Shift | Keys.Enter, 1));
        Assert.AreEqual("abc", Press("abc", 0, Keys.Shift | Keys.Tab, 2));      // taken, nothing happens
    }
}
