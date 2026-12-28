using Twin;

namespace Twin.Tests;

// Tables with OneNote's keys, on the Markdown source. | is a pipe of the table here, ^ the cursor.
[TestClass]
public class MarkdownTableTests
{
    // written and compared as the file has it (the rules themselves work on the view, where a cell ends with a tab)
    private static string Do(string s, Func<string, int, MdChange?> op)
    {
        int at = s.IndexOf('^'); var t = s.Remove(at, 1);
        var view = MarkdownTable.ToView(t);
        if (op(view, Map(t, view, at)) is not { } c) return s;
        var after = view.Remove(c.Start, c.Length).Insert(c.Start, c.Text);
        var source = MarkdownTable.ToSource(after);
        return source.Insert(Map(after, source, c.SelStart), "^");
    }

    // the same place in the other form: the same line, the same cell, as far into its words
    private static int Map(string from, string to, int at)
    {
        int line = from.AsSpan(0, at).Count('\n');
        var a = from.Split('\n')[line]; var all = to.Split('\n'); var b = all[Math.Min(line, all.Length - 1)];
        int start = all.Take(line).Sum(l => l.Length + 1), column = at - (at == 0 ? 0 : from.LastIndexOf('\n', at - 1) + 1);
        int pipes = a[..column].Count(c => c == '|');
        if (pipes == 0) return start + Math.Min(column, b.Length);
        int p = -1, q = -1;
        for (int i = 0; i < pipes; i++) { p = a.IndexOf('|', p + 1); q = b.IndexOf('|', q + 1); }
        return start + Math.Min(q + column - p, b.Length);
    }
    private static string Tab(string s) => Do(s, (t, at) => MarkdownTable.Tab(t, at, back: false));
    private static string Back(string s) => Do(s, (t, at) => MarkdownTable.Tab(t, at, back: true));
    private static string Enter(string s) => Do(s, (t, at) => MarkdownTable.Enter(t, at, below: false));

    [TestMethod] public void Tab_after_a_typed_line_makes_a_table_of_it()
    {
        Assert.AreEqual("| name | ^    |\n|------|-----|", Tab("name^"));
        Assert.AreEqual("na^me", Tab("na^me"));      // not in the middle
        Assert.AreEqual("# title^", Tab("# title^"));
    }

    [TestMethod] public void Tab_walks_the_cells_adds_a_column_to_a_single_row_and_a_row_at_the_end()
    {
        Assert.AreEqual("| a   | b   | ^    |\n|-----|-----|-----|", Tab("| a | b^ |\n|---|---|"));
        Assert.AreEqual("| a   | b   |\n|-----|-----|\n| 1   | ^2   |", Tab("| a | b |\n|---|---|\n| 1^ | 2 |"));
        Assert.AreEqual("| a   | b   |\n|-----|-----|\n| 1   | 2   |\n| ^    |     |", Tab("| a | b |\n|---|---|\n| 1 | 2^ |"));
        Assert.AreEqual("| a   | b   |\n|-----|-----|\n| 1^   | 2   |", Back("| a | b |\n|---|---|\n| 1 | ^2 |"));
    }

    [TestMethod] public void Enter_adds_a_row_below_or_above_and_leaves_the_table_from_an_empty_one()
    {
        Assert.AreEqual("| a   |\n|-----|\n| 1   |\n| ^    |", Enter("| a |\n|---|\n| 1^ |"));
        Assert.AreEqual("| a   |\n|-----|\n|     |\n| ^1   |", Enter("| a |\n|---|\n| ^1 |"));      // at the start of a row: above it
        Assert.AreEqual("| a   |\n|-----|\n^\nx", Enter("| a |\n|---|\n| ^ |\nx"));
    }

    [TestMethod] public void Saved_columns_line_up_whatever_was_typed()
    {
        Assert.AreEqual("| wide | b   |\n|------|-----|\n| 1    | 2   |", MarkdownTable.ToSource(MarkdownTable.ToView("| wide | b |\n|---|---|\n| 1 | 2 |")));
        Assert.IsNull(MarkdownTable.Align(MarkdownTable.ToView("|a|\n|-|\n|1|"), 3));      // nothing to mend while typing
    }

    [TestMethod] public void Rows_and_columns_are_added_and_deleted()
    {
        const string T = "| a   | b   |\n|-----|-----|\n| 1   | ^2   |";
        Assert.AreEqual("| a   |     | b   |\n|-----|-----|-----|\n| 1   | ^    | 2   |", Do(T, (t, at) => MarkdownTable.Apply(t, at, TableCmd.ColumnLeft)));
        Assert.AreEqual("| a   |\n|-----|\n| ^1   |", Do(T, (t, at) => MarkdownTable.Apply(t, at, TableCmd.DeleteColumn)));
        Assert.AreEqual("| a   | ^b   |\n|-----|-----|", Do(T, (t, at) => MarkdownTable.Apply(t, at, TableCmd.DeleteRow)));
        Assert.AreEqual("^", Do(T, (t, at) => MarkdownTable.Apply(t, at, TableCmd.DeleteTable)));
    }

    [TestMethod] public void Delete_takes_an_empty_row_and_never_a_pipe()
    {
        Assert.AreEqual("| a   |\n|-----|\n| 1^   |", Do("| a   |\n|-----|\n| 1   |\n| ^    |", (t, at) => MarkdownTable.Erase(t, at, backspace: true)));
        Assert.AreEqual("| a | ^b |", Do("| a | ^b |", (t, at) => MarkdownTable.Erase(t, at, backspace: true)));      // no table without a rule line
        var at = MarkdownTable.Erase("| a\t| b\t|\n|---|---|", 6, backspace: true)!.Value;
        Assert.AreEqual((0, ""), (at.Length, at.Text));
    }

    [TestMethod] public void The_file_keeps_spaces_and_an_untouched_table_stays_as_it_was()
    {
        const string S = "- item\n  |a|bb|\n  |-|-|\n  |1|2|\ntext";
        var known = new Dictionary<string, List<string>>();
        var view = MarkdownTable.ToView(S, known);
        Assert.AreEqual("- item\n  | a\t| bb\t|\n  |---|---|\n  | 1\t| 2\t|\ntext", view);
        Assert.AreEqual(S, MarkdownTable.ToSource(view, known));
        Assert.AreEqual("- item\n  | a   | bb  |\n  |-----|-----|\n  | 1   | 2   |\ntext", MarkdownTable.ToSource(view));
        var lines = MarkdownStyle.Of(view + "\n- next");
        Assert.AreEqual((MdBlock.Table, 1), (lines[1].Block, lines[1].In));      // in the item
        var under = MarkdownTable.New("- a", 3);
        Assert.AreEqual("\n  | \t| \t|\n  |---|---|\n  | \t| \t|", under.Text);
    }

    [TestMethod] public void A_new_table_has_no_empty_lines_around_it()
    {
        const string New = "| \t| \t|\n|---|---|\n| \t| \t|", Old = "| a |\n|---|";
        string Put(string text)
        {
            int at = text.IndexOf('^');
            var c = MarkdownTable.New(text.Remove(at, 1), at);
            return text.Remove(at, 1).Remove(c.Start, c.Length).Insert(c.Start, c.Text);
        }
        Assert.AreEqual("text\n" + New + "\nmore", Put("text^\nmore"));
        Assert.AreEqual("text\n" + New, Put("text\n^"));
        Assert.AreEqual(Old + "\n\n" + New, Put(Old + "\n^"), "not one table with the one above");
        Assert.AreEqual("a\n" + New + "\n\n" + Old, Put("a^\n" + Old), "nor with the one below");
        var lines = MarkdownStyle.Of(Put("text^"));
        Assert.AreEqual((MdBlock.Table, 3), (lines[1].Block, lines[1].Depth));
    }

    [TestMethod] public void No_edit_takes_a_pipe_or_pulls_a_line_in()
    {
        const string T = "x\n| a\t| b\t|\n|---|---|\n| cd\t| ef\t|\nyz";
        string After(MdChange? c) => c is { } m ? T.Remove(m.Start, m.Length).Insert(m.Start, m.Text).Insert(m.SelStart, "^") : "-";
        int cd = T.IndexOf("cd", StringComparison.Ordinal);
        Assert.AreEqual("x\n| a\t| b\t|\n|---|---|\n| ^\t| \t|\nyz", After(MarkdownTable.Clear(T, cd, 7)));
        Assert.AreEqual("^\n| \t| b\t|\n|---|---|\n| cd\t| ef\t|\nyz", After(MarkdownTable.Clear(T, 0, 5)));
        Assert.AreEqual("-", After(MarkdownTable.Clear(T, 0, T.Length)));      // the whole table goes with the rest
        Assert.AreEqual("-", After(MarkdownTable.Clear(T, T.Length - 2, 2)));
        int y = T.IndexOf('y'), end = y - 1;
        Assert.AreEqual(T.Insert(end, "^"), After(MarkdownTable.Erase(T, y, backspace: true)));
        Assert.AreEqual(T.Insert(1, "^"), After(MarkdownTable.Erase(T, 1, backspace: false)));
    }

    [TestMethod] public void An_empty_table_goes_like_an_empty_line()
    {
        const string T = "ab\n| \t| \t|\n|---|---|\ncd";
        string After(MdChange? c) => c is { } m ? T.Remove(m.Start, m.Length).Insert(m.Start, m.Text).Insert(m.SelStart, "^") : "-";
        Assert.AreEqual("ab^\ncd", After(MarkdownTable.Erase(T, 2, backspace: false)));      // Delete above it
        Assert.AreEqual("ab\n^\ncd", After(MarkdownTable.Erase(T, 5, backspace: true)));   // Backspace in it
    }

    [TestMethod] public void The_cursor_stays_in_the_cells()
    {
        const string T = "| a | b |\n|---|---|\n| 1 | 2 |";
        Assert.AreEqual(2, MarkdownTable.Snap(T, 0, -1));
        Assert.AreEqual(6, MarkdownTable.Snap(T, 4, 3));      // right past a cell's end: the next one
        Assert.AreEqual(3, MarkdownTable.Snap(T, 5, 6));      // left before a cell's start: the one before
        Assert.AreEqual(22, MarkdownTable.Snap(T, 12, 2));    // never on the rule line
    }
}
