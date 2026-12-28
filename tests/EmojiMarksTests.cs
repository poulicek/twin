using Twin;

namespace Twin.Tests;

// The emoji offered for bulleted items. In these strings [ ] is the selection, | the cursor.
[TestClass]
public class EmojiMarksTests
{
    private static string Put(string s, string emoji, bool markdown = true)
    {
        int a = s.IndexOf('«'), b = s.IndexOf('»'), at, length = 0;
        if (a >= 0) { s = s.Remove(b, 1).Remove(a, 1); at = a; length = b - a - 1; }
        else { at = s.IndexOf('|'); s = s.Remove(at, 1); }
        var c = EmojiMarks.Put(s, at, length, emoji, markdown);
        var now = s.Remove(c.Start, c.Length).Insert(c.Start, c.Text);
        return c.SelLength == 0 ? now.Insert(c.SelStart, "|") : now.Insert(c.SelStart + c.SelLength, "»").Insert(c.SelStart, "«");
    }

    [TestMethod]
    [DataRow("- |a", true)]
    [DataRow("1. |a", true)]
    [DataRow("|a", true)]
    [DataRow("|", true)]
    [DataRow("- a|", false)]
    [DataRow("a |b", false)]
    [DataRow("# |a", false)]
    [DataRow("```\n|a\n```", false)]
    public void Lists_are_offered_only_where_an_item_or_a_line_begins(string text, bool offered) =>
        Assert.AreEqual(offered, EmojiMarks.Lists(MarkdownStyle.Of(text.Replace("|", "")), text.IndexOf('|')));

    // only such an item's mark is a button by itself
    [TestMethod] public void An_item_without_words_is_empty()
    {
        static bool Empty(string s) => EmojiMarks.Empty(MarkdownStyle.Of(s.Replace("|", "")), s.IndexOf('|'));
        Assert.IsTrue(Empty("- |")); Assert.IsTrue(Empty("1. |")); Assert.IsTrue(Empty("- ✅ |")); Assert.IsTrue(Empty("- [ ] |"));
        Assert.IsFalse(Empty("- |a")); Assert.IsFalse(Empty("1. |a")); Assert.IsFalse(Empty("- ✅ |a")); Assert.IsFalse(Empty("|plain"));
    }

    [TestMethod] public void The_emoji_in_their_order() =>
        Assert.AreEqual("🔳✅⏳❌❔❗💡🐞👉➕➖", string.Concat(EmojiMarks.All.Select(e => e.Emoji)));

    [TestMethod] public void An_item_gets_the_emoji_in_place_of_its_bullet()
    {
        Assert.AreEqual("- ✅ |a", Put("- |a", "✅"));
        Assert.AreEqual("- ✅ |", Put("- |", "✅"));
        Assert.AreEqual("- ✅ ab|c", Put("- ab|c", "✅"));      // the cursor stays in its words
        Assert.AreEqual("- ✅ |**a**", Put("- |**a**", "✅"));
        Assert.AreEqual("- [ ] ✅ |a", Put("- [ ] |a", "✅"));      // a task stays a task
    }

    [TestMethod] public void Another_emoji_takes_its_place_and_the_same_one_goes()
    {
        Assert.AreEqual("- 🐞 |a", Put("- ✅ |a", "🐞"));
        Assert.AreEqual("- 🐞 |a", Put("- |✅ a", "🐞"));
        Assert.AreEqual("- **🐞 a|**", Put("- **✅ a|**", "🐞"));
        Assert.AreEqual("- |a", Put("- ✅ |a", "✅"));
        Assert.AreEqual("- a|", Put("- ✅a|", "✅"));
    }

    [TestMethod] public void The_bullet_takes_the_emoji_away()
    {
        Assert.AreEqual("- |a", Put("- ✅ |a", EmojiMarks.Bullet));
        Assert.AreEqual("- |a", Put("- |✅ a", EmojiMarks.Bullet));
        Assert.AreEqual("- |a", Put("- |a", EmojiMarks.Bullet));      // it has it already
        Assert.AreEqual("- «a\n- b»", Put("- ✅ «a\n- b»", EmojiMarks.Bullet));
    }

    [TestMethod]
    [DataRow("- |a", "1. |a")] [DataRow("- ✅ |a", "1. |a")] [DataRow("- x\n- |a", "- x\n1. |a")]
    public void An_item_becomes_a_number_without_its_emoji(string s, string now)
    {
        int at = s.IndexOf('|'); var text = s.Remove(at, 1);
        var c = EmojiMarks.Number(text, at, 0)!.Value;
        var made = text.Remove(c.Start, c.Length).Insert(c.Start, c.Text).Insert(c.SelStart, "|");
        Assert.AreEqual(now, made);
    }

    [TestMethod] public void A_numbered_item_becomes_a_bulleted_one_for_the_mark()
    {
        Assert.AreEqual("- 💡 |a", Put("1. |a", "💡"));
        Assert.AreEqual("- |a", Put("1. |a", EmojiMarks.Bullet));
        Assert.AreEqual("- 💡 |a", Put("1. |💡 a", "💡").Replace("|💡 ", "💡 |"));      // it has it already: it stays
        Assert.IsNull(EmojiMarks.Number("1. a", 3, 0));      // it is one
    }

    [TestMethod]
    [DataRow("|a", "✅", "- ✅ |a")] [DataRow("|", "✅", "- ✅ |")] [DataRow("x\n|a", "", "x\n- |a")]
    public void A_line_of_words_begins_a_list(string s, string emoji, string now)
    {
        int at = s.IndexOf('|'); var text = s.Remove(at, 1);
        Assert.IsTrue(EmojiMarks.Starts(MarkdownStyle.Of(text), at));
        var c = EmojiMarks.Begin(text, at, emoji)!.Value;
        Assert.AreEqual(now, text.Remove(c.Start, c.Length).Insert(c.Start, c.Text).Insert(c.SelStart, "|"));
    }

    [TestMethod] [DataRow("a|b")] [DataRow("# |a")] [DataRow("- |a")] [DataRow("```\n|a")]
    public void No_list_begins_elsewhere(string s) => Assert.IsFalse(EmojiMarks.Starts(MarkdownStyle.Of(s.Replace("|", "")), s.IndexOf('|')));

    [TestMethod] public void The_list_commands_take_an_items_emoji_away()
    {
        string Done(string s, MdCmd cmd)
        {
            int at = s.IndexOf('|'); var text = s.Remove(at, 1);
            return EmojiMarks.Command(text, at, 0, cmd) is { } c ? text.Remove(c.Start, c.Length).Insert(c.Start, c.Text).Insert(c.SelStart, "|") : "as ever";
        }
        Assert.AreEqual("- |a", Done("- ✅ |a", MdCmd.Bullet));
        Assert.AreEqual("1. |a", Done("- ✅ |a", MdCmd.Number));
        Assert.AreEqual("as ever", Done("- |a", MdCmd.Bullet));
        Assert.AreEqual("as ever", Done("- ✅ |a", MdCmd.Quote));
    }

    [TestMethod] public void A_selection_marks_every_item_it_reaches_and_loses_no_text()
    {
        Assert.AreEqual("- ✅ «a\n- ✅ b»\nc", Put("- «a\n- b»\nc", "✅"));
        Assert.AreEqual("- «a\n- b»", Put("- ✅ «a\n- ✅ b»", "✅"));
        Assert.AreEqual("- ✅ «a\n- ✅ b»", Put("- ✅ «a\n- b»", "✅"));      // not all have it: all get it
        Assert.AreEqual("💡|word", Put("«word»", "💡"));
    }

    [TestMethod] public void Elsewhere_it_is_typed_at_the_cursor()
    {
        Assert.AreEqual("ab💡|c", Put("ab|c", "💡"));
        Assert.AreEqual("1. a💡|b", Put("1. a|b", "💡"));
        Assert.AreEqual("```\n- 💡|a\n```", Put("```\n- |a\n```", "💡"));
        Assert.AreEqual("- 💡|a", Put("- |a", "💡", markdown: false));      // a plain text: nothing means anything
        Assert.AreEqual("💡|", Put("«word»", "💡", markdown: false));      // typed over the selection
    }

    [TestMethod]
    [DataRow("- |a", true)] [DataRow("  * |", true)] [DataRow("- ✅ |a", true)] [DataRow("- |✅ a", true)] [DataRow("- [ ] |a", true)]
    [DataRow("- a|", false)] [DataRow("1. |a", true)] [DataRow("1. a|", false)] [DataRow("plain\n|", false)] [DataRow("```\n- |a\n```", false)]
    public void The_button_is_offered_where_an_items_words_begin(string s, bool offered)
    {
        int at = s.IndexOf('|');
        Assert.AreEqual(offered, EmojiMarks.At(MarkdownStyle.Of(s.Remove(at, 1)), at) != null);
    }
}
