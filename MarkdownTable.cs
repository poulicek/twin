using System.Text.RegularExpressions;

namespace Twin;

internal enum TableCmd { ColumnLeft, ColumnRight, RowAbove, RowBelow, DeleteColumn, DeleteRow, DeleteTable }

// Tables of Markdown source, edited as in OneNote: Tab makes one of a typed line, walks the cells and adds columns (to a single row) and rows; Enter adds a
// row. A table is lines starting with "|" (indented in a list item) with a rule line second; Markdown wants that line, the editor hides it. In the editor a
// cell ends with a tab ("view"), so that tab stops line the columns up in any font; the file keeps them lined up with spaces ("source"): ToView and
// ToSource go between the two. Every change is one replacement in the view. Text has "\n" line ends. Pure. Tests: tests/MarkdownTableTests.cs.
internal static class MarkdownTable
{
    // The table around the cursor: the rows without the rule line, and the cursor's row, cell and place in the cell's words.
    private sealed record Grid(int Start, int Length, List<List<string>> Rows, List<string> Aligns, int Row, int Col, int At, string Lead = "")
    {
        public int Columns => Aligns.Count;
    }

    private static Regex Pipe => MarkdownStyle.Bar;

    private static List<int> Pipes(string line) => Pipe.Matches(line).Select(m => m.Index).ToList();

    private static List<string> Split(string line)
    {
        var parts = Pipe.Split(line.Trim()).ToList();
        if (parts.Count > 1) parts.RemoveAt(0);
        if (parts.Count > 1 && parts[^1].Length == 0) parts.RemoveAt(parts.Count - 1);
        return parts;
    }

    private static bool IsRow(string line) => line.TrimStart().StartsWith('|');

    // the lines of the table around `line` (first, count); null if it is none
    private static (int First, int Count)? Block(string[] lines, int line)
    {
        if (!IsRow(lines[line])) return null;      // (most lines: no need to look at the whole text)
        var all = MarkdownStyle.Of(string.Join("\n", lines));
        bool Row(int i) => all[i].InTable;
        if (!Row(line)) return null;
        int a = line, b = line;
        while (all[a].Depth != 3) a--;
        while (b + 1 < lines.Length && Row(b + 1) && all[b + 1].Depth != 3) b++;
        return (a, b - a + 1);
    }


    private static Grid? Find(string text, int caret)
    {
        var lines = text.Split('\n');
        int line = MarkdownStyle.LineIndex(text, caret);
        if (Block(lines, line) is not var (first, count)) return null;
        var rows = new List<List<string>>();
        for (int i = first; i < first + count; i++) if (i != first + 1) rows.Add(Split(lines[i]));
        var aligns = Split(lines[first + 1]).Select(c => c.Trim()).ToList();
        int columns = Math.Max(aligns.Count, rows.Max(r => r.Count));
        while (aligns.Count < columns) aligns.Add("---");

        int row = Math.Max(0, line - first - (line > first ? 1 : 0)), column = caret - MarkdownStyle.Offset(lines, line);
        var pipes = Pipes(lines[line]);
        int col = Math.Clamp(pipes.Count(p => p < column) - 1, 0, columns - 1);
        int from = col < pipes.Count ? pipes[col] + 1 : 0;
        if (from < lines[line].Length && lines[line][from] == ' ') from++;
        int at = line == first + 1 ? 0 : Math.Max(0, column - from);

        for (int r = 0; r < rows.Count; r++)
        {
            var cells = rows[r];
            while (cells.Count < columns) cells.Add("");
            for (int c = 0; c < columns; c++)
            {
                var words = (cells[c].StartsWith(' ') ? cells[c][1..] : cells[c]).TrimEnd('\t');
                // spaces typed just now, before the cursor, stay
                int keep = r == row && c == col ? Math.Min(at, words.Length) : 0;
                cells[c] = words[..Math.Max(words.TrimEnd().Length, keep)];
            }
        }
        at = Math.Min(at, rows[row][col].Length);
        int start = MarkdownStyle.Offset(lines, first), end = MarkdownStyle.Offset(lines, first + count) - 1;
        return new(start, end - start, rows, aligns, row, col, at, lines[first][..(lines[first].Length - lines[first].TrimStart().Length)]);
    }

    private static List<string> ViewLines(Grid g)
    {
        var lines = g.Rows.Select(r => g.Lead + string.Concat(r.Select(c => "| " + c + "\t")) + "|").ToList();
        lines.Insert(1, g.Lead + "|" + string.Concat(g.Aligns.Select(a => Dashes(a, 1) + "|")));
        return lines;
    }

    private static string Dashes(string align, int width) => (align.StartsWith(':') ? ":" : "-") + new string('-', width) + (align.EndsWith(':') ? ":" : "-");

    private static List<string> SourceLines(Grid g)
    {
        var widths = Enumerable.Range(0, g.Columns).Select(c => Math.Max(3, g.Rows.Max(r => r[c].Trim().Length))).ToList();
        var lines = g.Rows.Select(r => g.Lead + "| " + string.Join(" | ", r.Select((c, i) => c.Trim().PadRight(widths[i]))) + " |").ToList();
        lines.Insert(1, g.Lead + "|" + string.Join("|", g.Aligns.Select((a, i) => Dashes(a, widths[i]))) + "|");
        return lines;
    }

    // The table written out in the place of the old one, with the cursor at (row, col, at).
    private static MdChange Write(string text, Grid g, int row, int col, int at)
    {
        var lines = ViewLines(g);
        var all = text[..g.Start] + string.Join("\n", lines) + text[(g.Start + g.Length)..];
        int line = row == 0 ? 0 : row + 1;
        int caret = g.Start + lines.Take(line).Sum(l => l.Length + 1) + g.Lead.Length + 2 + g.Rows[row].Take(col).Sum(c => c.Length + 3) + Math.Min(at, g.Rows[row][col].Length);
        return MarkdownEdit.Change(text, all, caret, 0);
    }

    // Every table of `text` written the other way. `known` gets, or gives back, what a table looked like before, so that an untouched one is saved as it was.
    private static string Each(string text, Func<Grid, List<string>> write, Action<string, string>? seen = null, IReadOnlyDictionary<string, List<string>>? known = null)
    {
        var lines = text.Split('\n');
        var res = new List<string>();
        var met = new Dictionary<string, int>();      // tables that look alike: which of them this is
        for (int i = 0; i < lines.Length; i++)
        {
            if (Block(lines, i) is not var (first, count) || first != i) { res.Add(lines[i]); continue; }
            var old = string.Join("\n", lines, first, count);
            int nth = met.GetValueOrDefault(old);
            met[old] = nth + 1;
            var now = known != null && known.TryGetValue(old, out var was) ? was[Math.Min(nth, was.Count - 1)] : string.Join("\n", write(Find(text, MarkdownStyle.Offset(lines, i))!));
            seen?.Invoke(now, old);
            res.Add(now);
            i += count - 1;
        }
        return string.Join("\n", res);
    }

    // `known`: each table as shown -> how the file had it, in the order of the file.
    public static string ToView(string source, Dictionary<string, List<string>>? known = null) => Each(source, ViewLines, known == null ? null : (view, was) =>
    {
        if (!known.TryGetValue(view, out var list)) known[view] = list = new();
        list.Add(was);
    });
    public static string ToSource(string view, IReadOnlyDictionary<string, List<string>>? known = null) => Each(view, SourceLines, known: known);

    private static List<string> Empty(int columns) => Enumerable.Repeat("", columns).ToList();

    // Null: nothing to line up (not in a table, or it is in line already).
    public static MdChange? Align(string text, int caret)
    {
        if (Find(text, caret) is not { } g) return null;
        var c = Write(text, g, g.Row, g.Col, g.At);
        return c.Length == 0 && c.Text.Length == 0 ? null : c;
    }

    // Tab / Shift+Tab. Null: not a table's business.
    public static MdChange? Tab(string text, int caret, bool back)
    {
        if (Find(text, caret) is not { } g) return back ? null : Create(text, caret);
        int row = g.Row, col = g.Col + (back ? -1 : 1);
        if (col < 0) { if (row == 0) col = 0; else { row--; col = g.Columns - 1; } }
        else if (col >= g.Columns)
        {
            if (g.Rows.Count == 1) { g.Rows[0].Add(""); g.Aligns.Add("---"); }
            else { col = 0; if (++row == g.Rows.Count) g.Rows.Add(Empty(g.Columns)); }
        }
        // going back, to the end of the words; forward, to their start (they are read, or typed over after End)
        return Write(text, g, row, col, back ? g.Rows[row][col].Length : 0);
    }

    // A typed line becomes the first cell of a new table (the cursor at the end of the line, which is ordinary text).
    private static MdChange? Create(string text, int caret)
    {
        var line = MarkdownStyle.Of(text).FindLast(l => l.Start <= caret)!;
        if (line.Block is not (MdBlock.Text or MdBlock.Continuation) || line.Text.Trim().Length == 0 || line.Text.Contains('|') || caret != line.Start + line.Text.Length) return null;
        var g = new Grid(line.Start, line.Text.Length, new() { new() { line.Text.Trim(), "" } }, new() { "---", "---" }, 0, 1, 0, line.Text[..(line.Text.Length - line.Text.TrimStart().Length)]);
        return Write(text, g, 0, 1, 0);
    }

    // Enter: a row below, at the start of a row above it; from an empty last row out of the table. Ctrl+Enter (below): always a row below. Null: no table.
    public static MdChange? Enter(string text, int caret, bool below)
    {
        if (Find(text, caret) is not { } g) return null;
        if (!below && g.Row > 0 && g.Row == g.Rows.Count - 1 && g.Rows[g.Row].All(c => c.Length == 0))
        {
            g.Rows.RemoveAt(g.Row);
            var c = Write(text, g, 0, 0, 0);
            var all = text.Remove(c.Start, c.Length).Insert(c.Start, c.Text);
            var lines = all.Split('\n');
            int first = MarkdownStyle.LineIndex(all, g.Start), end = MarkdownStyle.Offset(lines, first + g.Rows.Count + 1) - 1;
            var now = all[..end] + "\n" + all[end..];
            return MarkdownEdit.Change(text, now, end + 1, 0);
        }
        bool above = !below && g.Row > 0 && g.Col == 0 && g.At == 0;
        int row = above ? g.Row : g.Row + 1;
        g.Rows.Insert(row, Empty(g.Columns));
        return above ? Write(text, g, row + 1, 0, 0) : Write(text, g, row, 0, 0);
    }

    // Backspace / Delete in a table: an empty row goes; a pipe is never taken (the change then is nothing). Null: an ordinary key.
    public static MdChange? Erase(string text, int caret, bool backspace)
    {
        if (Find(text, caret) is not { } g) return Beside(text, caret, backspace);
        // the last row, and nothing in it: the table goes
        if (g.Rows.Count == 1 && g.Rows[0].All(c => c.Length == 0)) return new(g.Start, g.Length, "", g.Start, 0);
        bool edge = backspace ? g.At == 0 : g.At >= g.Rows[g.Row][g.Col].Length;
        if (!edge) return null;
        if (g.Row > 0 && g.Rows[g.Row].All(c => c.Length == 0))
        {
            g.Rows.RemoveAt(g.Row);
            return Write(text, g, g.Row - 1, g.Columns - 1, g.Rows[g.Row - 1][g.Columns - 1].Length);
        }
        return new(caret, 0, "", caret, 0);
    }

    // Backspace below a table / Delete above one: the line's words are not pulled into it (a new cell or a broken row would come of it).
    private static MdChange? Beside(string text, int caret, bool backspace)
    {
        var lines = text.Split('\n');
        int i = MarkdownStyle.LineIndex(text, caret), start = MarkdownStyle.Offset(lines, i), other = backspace ? i - 1 : i + 1;
        if (caret != (backspace ? start : start + lines[i].Length) || other < 0 || other >= lines.Length || Block(lines, other) == null) return null;
        if (lines[i].Trim().Length == 0) return null;      // an empty line just goes
        // Delete before a table with nothing in it: it goes, as an empty line would
        if (!backspace && Find(text, MarkdownStyle.Offset(lines, other)) is { } g && g.Start == MarkdownStyle.Offset(lines, other) && g.Rows.All(r => r.All(c => c.Length == 0)))
            return new(caret, g.Start + g.Length - caret, "", caret, 0);
        return new(caret, 0, "", backspace ? caret - 1 : caret, 0);
    }

    // What a selection that reaches into a table may lose: the words, never the pipes, the line ends or the rule line. A table selected as a whole goes.
    // Null: no table is touched, the selection goes as it is.
    public static MdChange? Clear(string text, int start, int length)
    {
        var lines = text.Split('\n');
        var kept = new bool[text.Length];
        bool any = false;
        for (int i = 0; i < lines.Length; i++)
        {
            if (Block(lines, i) is not var (first, count) || first != i) continue;
            int from = MarkdownStyle.Offset(lines, first), to = MarkdownStyle.Offset(lines, first + count) - 1;
            i += count - 1;
            if (start >= to + 1 || start + length <= from - 1 || start <= from && start + length >= to) continue;
            any = true;
            if (from > 0) kept[from - 1] = true;
            if (to < text.Length) kept[to] = true;
            for (int k = first; k < first + count; k++)
            {
                int at = MarkdownStyle.Offset(lines, k);
                var line = lines[k];
                var pipes = Pipes(line);
                for (int c = 0; c < line.Length; c++)
                    kept[at + c] = k == first + 1 || pipes.Count == 0 || c <= pipes[0] + 1 || line[c] is '|' or '\t' || pipes.Contains(c - 1) && line[c] == ' ';
                if (k + 1 < first + count) kept[at + line.Length] = true;
            }
        }
        if (!any) return null;
        var rest = string.Concat(Enumerable.Range(start, length).Where(k => kept[k]).Select(k => text[k]));
        // the cursor: where the first thing went
        int caret = Enumerable.Range(start, length).FirstOrDefault(k => !kept[k], start);
        return new(start, length, rest, caret, 0);
    }

    public static MdChange? Apply(string text, int caret, TableCmd cmd)
    {
        if (Find(text, caret) is not { } g) return null;
        int row = g.Row, col = g.Col;
        if (cmd == TableCmd.DeleteTable || cmd == TableCmd.DeleteColumn && g.Columns == 1 || cmd == TableCmd.DeleteRow && g.Rows.Count == 1)
            return new(g.Start, g.Length, "", g.Start, 0);
        switch (cmd)
        {
            case TableCmd.ColumnLeft or TableCmd.ColumnRight:
                if (cmd == TableCmd.ColumnRight) col++;
                foreach (var r in g.Rows) r.Insert(col, "");
                g.Aligns.Insert(col, "---"); break;
            case TableCmd.RowAbove or TableCmd.RowBelow:
                if (cmd == TableCmd.RowBelow) row++;
                g.Rows.Insert(row, Empty(g.Columns)); break;
            case TableCmd.DeleteColumn:
                foreach (var r in g.Rows) r.RemoveAt(col);
                g.Aligns.RemoveAt(col); col = Math.Min(col, g.Columns - 1); break;
            case TableCmd.DeleteRow: g.Rows.RemoveAt(row); row = Math.Min(row, g.Rows.Count - 1); break;
        }
        return Write(text, g, row, col, 0);
    }

    // Menu: an empty table of two columns and two rows on a line of its own; at a list item, under it.
    public static MdChange New(string text, int caret)
    {
        int end = text.IndexOf('\n', caret); if (end < 0) end = text.Length;
        int start = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        var line = text[start..end];
        var item = MarkdownStyle.Item.Match(line);
        var lead = item.Success ? new string(' ', Math.Max(2, item.Length)) : line[..(line.Length - line.TrimStart().Length)];
        bool empty = !item.Success && line.Trim().Length == 0;
        int from = empty ? start : end;
        var table = ViewLines(new Grid(0, 0, new() { Empty(2), Empty(2) }, new() { "---", "---" }, 0, 0, 0, lead));
        // no empty lines around it, but where the rows of a table right above or below would be taken for its own
        bool under = empty && start > 0 && text[..(start - 1)].Split('\n')[^1].TrimStart().StartsWith('|');
        bool over = end < text.Length && text[(end + 1)..].Split('\n')[0].TrimStart().StartsWith('|');
        var s = (empty && !under ? "" : "\n") + string.Join("\n", table) + (over ? "\n" : "");
        return new(from, end - from, s, from + s.IndexOf('|') + 2, 0);
    }

    // Where the cursor may stand: in a cell's room, never on the rule line. `from`: where it was (-1: it was put there, by the mouse).
    public static int Snap(string text, int caret, int from)
    {
        var lines = text.Split('\n');
        int line = MarkdownStyle.LineIndex(text, caret);
        if (Block(lines, line) is not var (first, count)) return caret;
        int start = MarkdownStyle.Offset(lines, line), column = caret - start;
        if (line == first + 1)
        {
            int next = from >= 0 && from > caret ? first : first + 2;
            if (next >= first + count) next = first;
            return Snap(text, MarkdownStyle.Offset(lines, next) + Math.Min(column, lines[next].Length), -1);
        }
        var pipes = Pipes(lines[line]);
        var cells = Enumerable.Range(0, pipes.Count - 1).Select(i => (A: Math.Min(pipes[i] + 2, pipes[i + 1]), B: Math.Max(Math.Min(pipes[i] + 2, pipes[i + 1]), pipes[i + 1] - 1))).ToList();
        if (cells.Count == 0 || cells.Any(c => column >= c.A && column <= c.B)) return caret;
        bool left = from >= start && from > caret, right = from >= start && from < caret;
        var before = cells.LastOrDefault(c => c.B < column);
        var after = cells.FirstOrDefault(c => c.A > column);
        if (column < cells[0].A) return left && line > first ? start - 1 > 0 ? Snap(text, start - 3, -1) : caret : start + cells[0].A;
        if (column > cells[^1].B) return right && line + 1 < first + count ? Snap(text, start + lines[line].Length + 1, -1) : start + cells[^1].B;
        return start + (left ? before.B : right ? after.A : column - before.B <= after.A - column ? before.B : after.A);
    }
}
