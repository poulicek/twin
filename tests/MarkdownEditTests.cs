using Twin;

namespace Twin.Tests;

// The formatting commands on Markdown source. In these strings [ ] is the selection, | the cursor.
[TestClass]
public class MarkdownEditTests
{
    // Every way a divider or a fence is written: nothing is joined onto it.
    [TestMethod] [DataRow("___")] [DataRow("* * *")] [DataRow("~~~")] [DataRow("----")]
    public void Backspace_at_an_item_under_a_divider_or_fence_keeps_its_line(string above)
    {
        var text = (above == "~~~" ? "~~~\ncode\n" : "") + above + "\n- x";
        var c = MarkdownEdit.Backspace(text, text.Length - 1)!.Value;
        Assert.AreEqual(text.Replace("- x", "x"), text[..c.Start] + c.Text + text[(c.Start + c.Length)..]);
    }

    private static (string Text, int Start, int Length) Read(string s)
    {
        int a = s.IndexOf('['), b = s.IndexOf(']');
        if (a >= 0) return (s.Remove(b, 1).Remove(a, 1), a, b - a - 1);
        int c = s.IndexOf('|'); return (s.Remove(c, 1), c, 0);
    }
    private static string Show(string t, int start, int length) => length == 0 ? t.Insert(start, "|") : t.Insert(start + length, "]").Insert(start, "[");
    private static string Done(string s, MdCmd cmd)
    {
        var (t, at, n) = Read(s);
        if (MarkdownEdit.Apply(t, at, n, cmd) is not { } c) return s;
        return Show(t.Remove(c.Start, c.Length).Insert(c.Start, c.Text), c.SelStart, c.SelLength);
    }

    [TestMethod] public void An_item_without_a_space_behind_its_dash_is_edited_like_the_others()
    {
        static string After(string s, Func<string, int, MdChange?> rule)
        {
            var (t, at, _) = Read(s); var c = rule(t, at)!.Value;
            return Show(t.Remove(c.Start, c.Length).Insert(c.Start, c.Text), c.SelStart, c.SelLength);
        }
        Assert.AreEqual("-one\n- |", After("-one|", MarkdownEdit.Enter));
        Assert.AreEqual("-one\n  |", After("-one|", (t, at) => MarkdownEdit.NewLine(t, at)));
        Assert.AreEqual("|one", After("-|one", MarkdownEdit.Backspace));
        Assert.AreEqual("-one\n  -t|wo", Done("-one\n-t|wo", MdCmd.Indent));
        Assert.AreEqual("o|ne", Done("-o|ne", MdCmd.Bullet));
    }

    // the reverse of the "+" button
    [TestMethod] public void An_empty_item_is_removed()
    {
        static string? After(string text, int caret) => MarkdownEdit.Remove(text, caret) is { } c ? text.Remove(c.Start, c.Length).Insert(c.Start, c.Text).Insert(c.SelStart, "|") : null;
        Assert.AreEqual("- a|", After("- a\n- ", 6));
        Assert.AreEqual("1. a|\n2. b", After("1. a\n2. \n3. b", 8));
        Assert.AreEqual("x|\n1. b", After("x\n1. \n2. b", 5));
        Assert.AreEqual("- |b", After("- \n- b", 2));
        Assert.AreEqual("- a\n  - b|", After("- a\n  - b\n  - [ ] ", 18));
        Assert.IsNull(After("- a", 3), "it has words");
        Assert.IsNull(After("- [ ]x", 6), "so has this: no box without a space behind it");
        Assert.IsNull(After("- \n  - b", 2), "something is under it");
    }

    [TestMethod] public void Bold_on_and_off()
    {
        Assert.AreEqual("a **[word]** b", Done("a [word] b", MdCmd.Bold));
        Assert.AreEqual("a [word] b", Done("a **[word]** b", MdCmd.Bold));
        Assert.AreEqual("a [word] b", Done("a [**word**] b", MdCmd.Bold));
        Assert.AreEqual("a **w|ord** b", Done("a w|ord b", MdCmd.Bold));      // no selection: the word
        Assert.AreEqual("a **|** b", Done("a | b", MdCmd.Bold));
    }

    [TestMethod] public void Italic_and_bold_share_the_asterisk()
    {
        Assert.AreEqual("***[x]***", Done("**[x]**", MdCmd.Italic));
        Assert.AreEqual("**[x]**", Done("***[x]***", MdCmd.Italic));
        Assert.AreEqual("*[x]*", Done("***[x]***", MdCmd.Bold));
    }

    [TestMethod] public void Strikethrough_and_code()
    {
        Assert.AreEqual("~~[x y]~~", Done("[x y]", MdCmd.Strike));
        Assert.AreEqual("**[x]**", Done("~~**[x]**~~", MdCmd.Strike));
        Assert.AreEqual("`[x]`", Done("[x]", MdCmd.Code));
    }

    [TestMethod] public void A_look_is_never_inside_itself()
    {
        // inside it: the outer one holds
        Assert.AreEqual("~~a [b] c~~", Done("~~a [b] c~~", MdCmd.Strike));
        Assert.AreEqual("**a [b] c**", Done("**a [b] c**", MdCmd.Bold));
        Assert.AreEqual("**a | c**", Done("**a | c**", MdCmd.Bold));
        // all of it: taken off
        Assert.AreEqual("[a b c]", Done("~~[a b c]~~", MdCmd.Strike));
        Assert.AreEqual("[a b c]", Done("[~~a b c~~]", MdCmd.Strike));
        Assert.AreEqual("[a b]", Done("**[a** **b]**", MdCmd.Bold));
        // what overlaps, lies in it or stands beside it becomes one
        Assert.AreEqual("**[a b c]**", Done("[a **b** c]", MdCmd.Bold));
        Assert.AreEqual("~~a [b c]~~", Done("~~a [b~~ c]", MdCmd.Strike));
        Assert.AreEqual("**[a b c]**", Done("[**a** b **c**]", MdCmd.Bold));
        Assert.AreEqual("**a [b]**", Done("**a** [b]", MdCmd.Bold));
    }

    [TestMethod] public void Several_lines_are_marked_one_by_one_and_keep_their_beginnings()
    {
        Assert.AreEqual("- **[one**\n\n## **two]**", Done("- [one\n\n## two]", MdCmd.Bold));
        Assert.AreEqual("- [one\n\n## two]", Done("- **[one**\n\n## **two]**", MdCmd.Bold));
    }

    [TestMethod] public void Headings_lists_and_quotes()
    {
        Assert.AreEqual("## ti|tle", Done("ti|tle", MdCmd.Heading2));
        Assert.AreEqual("ti|tle", Done("## ti|tle", MdCmd.Heading2));
        Assert.AreEqual("# ti|tle", Done("## ti|tle", MdCmd.Heading1));
        Assert.AreEqual("[- a\n- b]", Done("[a\nb]", MdCmd.Bullet));
        Assert.AreEqual("[1. a\n2. b]", Done("[- a\n- b]", MdCmd.Number));
        Assert.AreEqual("> a|", Done("a|", MdCmd.Quote));
    }

    [TestMethod] public void A_list_item_goes_under_the_one_before_and_back()
    {
        Assert.AreEqual("- a\n  - b|", Done("- a\n- b|", MdCmd.Indent));
        Assert.AreEqual("- a\n- b|", Done("- a\n  - b|", MdCmd.Outdent));
        Assert.AreEqual("- a|", Done("- a|", MdCmd.Indent));      // nothing to go under
        Assert.AreEqual("1. a\n   - b|", Done("1. a\n- b|", MdCmd.Indent));      // the step is the parent's: lists of both kinds nest
        Assert.AreEqual("- a\n  1. b|", Done("- a\n  - b|", MdCmd.Number));
        Assert.AreEqual("- a\n  - b|\n    - c", Done("- a\n- b|\n  - c", MdCmd.Indent));      // sub-items come along
        const string Code = "- a\n  ~~~\n  - x\n  ~~~\n";
        Assert.AreEqual(Code + "  - b|", Done(Code + "  - b|", MdCmd.Indent));      // a line of code is no item to go under
    }

    [TestMethod] public void Numbers_stay_in_order()
    {
        Assert.AreEqual("1. a\n   1. b|\n2. c", Done("1. a\n2. b|\n3. c", MdCmd.Indent));
        Assert.AreEqual("1. a\n2. b|\n3. c", Done("1. a\n   1. b|\n2. c", MdCmd.Outdent));
    }

    private static string Enter(string s)
    {
        var (t, at, _) = Read(s);
        if (MarkdownEdit.Enter(t, at) is not { } c) return s;
        return Show(t.Remove(c.Start, c.Length).Insert(c.Start, c.Text), c.SelStart, 0);
    }

    [TestMethod] public void Enter_makes_the_next_item_also_from_an_empty_one()
    {
        Assert.AreEqual("- a\n- |", Enter("- a|"));
        Assert.AreEqual("- a\n- |b", Enter("- a|b"));
        Assert.AreEqual("1. a\n2. |\n3. b", Enter("1. a|\n2. b"));
        Assert.AreEqual("\n- [ ] ", MarkdownEdit.Enter("- [x] a", 7)!.Value.Text);      // (the brackets are a task here, not a selection)
        Assert.AreEqual("- a\n  - \n  - |", Enter("- a\n  - |"));
        Assert.AreEqual("- a\n- \n- |", Enter("- a\n- |"));      // the list goes on
        Assert.AreEqual("plain|", Enter("plain|"));
        Assert.AreEqual("- a\n  1. |\n  2. b", Enter("- a|\n  1. b"));      // the first of its sub-items
    }

    [TestMethod] public void Enter_repeats_the_emoji_that_stands_for_the_bullet()
    {
        Assert.AreEqual("- 💡 a\n- 💡 |", Enter("- 💡 a|"));
        Assert.AreEqual("- ✅ a\n- 🔳 |", Enter("- ✅ a|"));      // the next task is still to be done
        Assert.AreEqual("- 💡a\n- 💡|b", Enter("- 💡a|b"));      // no space, as there
        Assert.AreEqual("- 💡 \n- 💡 |", Enter("- 💡 |"));
        Assert.AreEqual("- **💡 a**\n- 💡 |", Enter("- **💡 a**|"));
        Assert.AreEqual("- 💡 a\n  b\n- 💡 |", Enter("- 💡 a\n  b|"));
        Assert.AreEqual("- 💡 a\n  - 💡 |\n  - b", Enter("- 💡 a|\n  - b"));
        Assert.AreEqual("- 💡 a\n  1. |\n  2. b", Enter("- 💡 a|\n  1. b"));
        Assert.AreEqual("- \n- |💡 a", Enter("- |💡 a"));      // it goes along, not twice
        Assert.AreEqual("- 💡\n- 💡| a", Enter("- 💡| a"));
        Assert.AreEqual("1. 💡 a\n2. |", Enter("1. 💡 a|"));
    }

    [TestMethod] public void Shift_Enter_stays_in_the_item()
    {
        Assert.AreEqual(new MdChange(3, 0, "\n  ", 6, 0), MarkdownEdit.NewLine("- a", 3));
        Assert.AreEqual(new MdChange(1, 0, "\n", 2, 0), MarkdownEdit.NewLine("a", 1));
        Assert.AreEqual(MdBlock.Continuation, MarkdownStyle.Of("- a\n  ")[1].Block);
    }

    [TestMethod] public void A_divider_stands_between_empty_lines()
    {
        Assert.AreEqual("a\n***\n|b", Done("a|\nb", MdCmd.Divider));
        Assert.AreEqual("a\n***\n|", Done("a\n|", MdCmd.Divider));
        Assert.AreEqual("---\n|", Done("|", MdCmd.Divider));
        Assert.AreEqual("a\n\n---\n|b", Done("a\n\n|\nb", MdCmd.Divider));
        Assert.AreEqual(MdBlock.Rule, MarkdownStyle.Of("a\n***")[1].Block);
    }

    [TestMethod] public void A_link_waits_for_what_is_missing()
    {
        Assert.AreEqual(new MdChange(0, 5, "[words](url)", 8, 3), MarkdownEdit.Apply("words", 0, 5, MdCmd.Link));
        Assert.AreEqual(new MdChange(0, 8, "[text](http://x)", 1, 4), MarkdownEdit.Apply("http://x", 0, 8, MdCmd.Link));
    }

    [TestMethod] public void Shift_Tab_without_a_list_goes_to_the_start_of_the_line()
    {
        var c = MarkdownEdit.Home("x\n   ab", 6);
        Assert.AreEqual((2, 3, 2), (c.Start, c.Length, c.SelStart));
        Assert.AreEqual(0, MarkdownEdit.Home("ab", 2).SelStart);
    }

    [TestMethod] public void Typing_the_other_mark_starts_a_sub_list()
    {
        static string Typed(string s) { var (x, at, _) = Read(s); return MarkdownEdit.Nest(x, at) is { } c ? Show(x.Remove(c.Start, c.Length).Insert(c.Start, c.Text), c.SelStart, 0) : s; }
        Assert.AreEqual("- a\n  1. |", Typed("- a\n- 1. |"));      // typed behind the bullet Enter made
        Assert.AreEqual("1. a\n   - |", Typed("1. a\n2. - |"));
        Assert.AreEqual("- a\n  1. |", Typed("- a\n1. |"));         // typed on a line of its own
        Assert.AreEqual("1. |", Typed("- 1. |"));                      // nothing to nest under
        Assert.AreEqual("- a\n- - |", Typed("- a\n- - |"));
        Assert.AreEqual("- a\n- b|", Typed("- a\n- b|"));
    }

    [TestMethod] public void Switching_an_item_by_command_keeps_its_level_and_the_numbers_go_on()
    {
        Assert.AreEqual("- a\n1. b|", Done("- a\n- b|", MdCmd.Number));
        Assert.AreEqual("1. a\n- b|", Done("1. a\n2. b|", MdCmd.Bullet));
        Assert.AreEqual("1. a|", Done("- a|", MdCmd.Number));
        Assert.AreEqual("1. a\n2. b|\n3. c", Done("1. a\n- b|\n3. c", MdCmd.Number));
        Assert.AreEqual("5. a\n6. b|", Done("5. a\n- b|", MdCmd.Number));
        Assert.AreEqual("1. x\n[2. a\n3. b]", Done("1. x\n[- a\n- b]", MdCmd.Number));
    }

    // The cursor ("|") in the text before an undo, and where it is after it.
    [TestMethod]
    [DataRow("- x\n  - a|b\n    - c\n- d", "- x\n- a|b\n  - c\n- d", DisplayName = "an item goes back with what is under it")]
    [DataRow("- x\n- a|b\n  - c\n- d", "- x\n  - a|b\n    - c\n- d", DisplayName = "and forth")]
    [DataRow("- x\n  - b\n    - c|c\n- d", "- x\n- b\n  - c|c\n- d", DisplayName = "from an item under it")]
    [DataRow("one abc|", "one |", DisplayName = "typed")]
    [DataRow("one | two", "one gone| two", DisplayName = "deleted")]
    [DataRow("|\nz", "a\nb\nc|\nz", DisplayName = "deleted lines")]
    [DataRow("**bo|ld** x", "bo|ld x", DisplayName = "a mark")]
    [DataRow("one abc\ntwo\nthr|ee", "one |\ntwo\nthree", DisplayName = "the cursor was elsewhere, below")]
    [DataRow("o|ne\ntwo abc", "one\ntwo |", DisplayName = "the cursor was elsewhere, above")]
    [DataRow("a|b", "a|b", DisplayName = "nothing")]
    public void After_an_undo_the_cursor_is_where_it_was(string before, string after)
    {
        var (old, at, _) = Read(before); var (now, _, _) = Read(after);
        Assert.AreEqual(after, Show(now, MarkdownEdit.CursorAfter(old, now, at), 0));
    }

    [TestMethod] public void Delete_at_the_end_brings_up_the_words_only()
    {
        static string Del(string s) { var (x, at, _) = Read(s); return MarkdownEdit.Delete(x, at) is { } c ? Show(x.Remove(c.Start, c.Length).Insert(c.Start, c.Text), c.SelStart, 0) : s; }
        Assert.AreEqual("- a|b", Del("- a|\n- b"));
        Assert.AreEqual("- a|b", Del("- a|\n  - b"));
        Assert.AreEqual("1. a|b\n2. c", Del("1. a|\n2. b\n3. c"));
        Assert.AreEqual("- a|b", Del("- a|\n  b"));
        Assert.AreEqual("- |b", Del("|\n- b"));
        Assert.AreEqual("a|\nb", Del("a|\nb"));
        // an emoji in place of the bullet goes with it; one that is a word stays
        Assert.AreEqual("- a|b\n- c", Del("- a|\n- ✅ b\n- c"));
        Assert.AreEqual("- ✅ a|b", Del("- ✅ a|\n  - ❌ b"));
        Assert.AreEqual("- a|", Del("- a|\n- ✅ "));
        Assert.AreEqual("x|**b**", Del("x|\n- **✅ b**"));
        Assert.AreEqual("- a|b ✅", Del("- a|\n- b ✅"));
        Assert.AreEqual("1. a|✅ b", Del("1. a|\n2. ✅ b"));
        Assert.AreEqual("|a", Done("- a|", MdCmd.Outdent));      // out of the list
    }

    [TestMethod] public void Backspace_at_the_start_of_an_item_removes_the_bullet_and_the_cursor_skips_it()
    {
        static string Back(string s) { var (t, at, _) = Read(s); return MarkdownEdit.Backspace(t, at) is { } c ? Show(t.Remove(c.Start, c.Length).Insert(c.Start, c.Text), c.SelStart, 0) : s; }
        Assert.AreEqual("|a", Back("- |a"));
        Assert.AreEqual("- x\n|\n- z", Back("- x\n- |\n- z"));      // the list is left, the line stays
        Assert.AreEqual("1. x\n|y\n2. z", Back("1. x\n2. |y\n2. z"));
        Assert.AreEqual("- a\n- |b", Back("- a\n  - |b"));      // a level back first
        Assert.AreEqual("x\n|a", Back("x\n- ✅ |a"));
        Assert.AreEqual("|a", Back("- |✅ a"));
        Assert.AreEqual("|**a**", Back("- **✅ |a**").Replace("**|a", "|**a"));
        Assert.AreEqual("- a|b", Back("- a\n  |b"));
        Assert.AreEqual("- a|b", Back("- a|b"));
        var lines = MarkdownStyle.Of("x\n- a");
        Assert.AreEqual(4, MarkdownEdit.Snap(lines, 2, 0));       // into the item's text
        Assert.AreEqual(1, MarkdownEdit.Snap(lines, 3, 4));       // going left: to the line before
        lines = MarkdownStyle.Of("x\n- ✅ a");
        Assert.AreEqual(6, MarkdownEdit.Snap(lines, 4, 0));       // an emoji in place of the bullet is skipped with it
        Assert.AreEqual(1, MarkdownEdit.Snap(lines, 5, 6));
        Assert.AreEqual(5, MarkdownEdit.Snap(MarkdownStyle.Of("x\n1. ✅ a"), 5, 0));       // behind a number it is a word
        Assert.AreEqual(5, MarkdownEdit.Snap(MarkdownStyle.Of("- [ ] ✅ a"), 5, 0));       // the box of a task can be reached
    }
}
