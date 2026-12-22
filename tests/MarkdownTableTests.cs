using Twin;

namespace Twin.Tests;

// Tables with OneNote's keys, on the Markdown source. | is a pipe of the table here, ^ the cursor.
[TestClass]
public class MarkdownTableTests
{
    private static string Do(string s, Func<string, int, MdChange?> op)
    {
        int at = s.IndexOf('^'); var t = s.Remove(at, 1);
        if (op(t, at) is not { } c) return s;
        return t.Remove(c.Start, c.Length).Insert(c.Start, c.Text).Insert(c.SelStart, "^");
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

    [TestMethod] public void Typing_keeps_the_columns_in_line_and_the_cursor_where_it_was()
    {
        Assert.AreEqual("| wide ^ | b   |\n|-------|-----|\n| 1     | 2   |", Do("| wide ^ | b |\n|---|---|\n| 1 | 2 |", MarkdownTable.Align));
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
        var at = MarkdownTable.Erase("| a | b |\n|---|---|", 6, backspace: true)!.Value;
        Assert.AreEqual((0, ""), (at.Length, at.Text));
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
