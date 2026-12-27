namespace Twin;

// Where the things of a shown line stand, at 96 DPI and 100 %: what TextEditor draws beside the words is placed by these. Tests: tests/MarkdownLayoutTests.cs.
internal static class MarkdownLayout
{
    // Room in a table: left of the words (the grid stands that far before the pipes), above and below them in a cell, and around the whole table.
    public const int CellLeft = 4, Pad = 3, TableMargin = 6;

    // Where the words of a list's items begin; before them the mark, and between that and the line of the level above the arrow (TextEditor.Folds).
    public static int Words(int level) => 32 + 28 * level;

    public static int TableIndent(MdLine l) => CellLeft + 2 + (l.In > 0 ? Words(l.In - 1) : 0);

    // Where the words of a line begin.
    public static int Indent(MdLine l) => l.Block switch { MdBlock.Bullet or MdBlock.Number or MdBlock.Continuation => Words(l.Depth), MdBlock.Quote => 14, _ => 0 };

    // The line under a table's row: behind the first row the rule line is passed over.
    public static int RowUnder(IReadOnlyList<MdLine> lines, int n) =>
        lines[n].Depth == 3 && n + 2 < lines.Count && lines[n + 2] is { Block: MdBlock.Table, Depth: 1 } ? n + 2 : n + 1;

    // Is the row above `under` the last of its table?
    public static bool EndsTable(IReadOnlyList<MdLine> lines, int under) => under >= lines.Count || lines[under] is not { Block: MdBlock.Table, Depth: 1 };

    // In a list item: where its words begin in its text, behind the emoji that stands for the bullet.
    public static int WordsAt(MdLine l) => l.Sign?.End ?? MarkdownStyle.Item.Match(l.Text).Length;

    // The paragraph line n belongs to: a list item with its further lines (not the items under it), else the line itself. Null: an empty line, a table's row.
    public static (int First, int Last)? Paragraph(IReadOnlyList<MdLine> lines, int n)
    {
        if (n < 0 || n >= lines.Count || lines[n].Block == MdBlock.Table || lines[n].Text.Trim().Length == 0) return null;
        int first = n;
        while (first > 0 && lines[first].Block == MdBlock.Continuation) first--;
        int last = first;
        if (lines[first].Block is MdBlock.Bullet or MdBlock.Number or MdBlock.Continuation)
            while (last + 1 < lines.Count && lines[last + 1].Block == MdBlock.Continuation) last++;
        return (first, last);
    }

    // The place its mark is measured from: a number where its line's words begin, a bullet or emoji before the words.
    public static int MarkAt(MdLine l) => l.Block == MdBlock.Number ? l.Text.Length - l.Text.TrimStart().Length : WordsAt(l);

    // The height of a line's letters, which a mark beside them is centred on.
    public static int LetterRow(MdBlock block) => block switch { MdBlock.Heading1 => 27, MdBlock.Heading2 => 23, MdBlock.Heading3 => 19, _ => 18 };

    // The height in which a click is on the words of a line.
    public static int ClickRow(MdBlock block) => block switch { MdBlock.Heading1 => 30, MdBlock.Heading2 => 26, _ => 21 };
}
