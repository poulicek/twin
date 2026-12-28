using static Twin.Tests.UiThread;

namespace Twin.Tests;

// The height of a line is that of its style, whatever is in it: typing moves nothing below.
public partial class TextEditorTests
{
    // Each block has a "@" behind which something is typed; the line that follows it must stay where it is.
    private static void HeightsStay(string ext, params string[] blocks) => InWindow((editor, box) =>
    {
        var moved = new List<string>();
        for (int n = 0; n < blocks.Length; n++)
            foreach (var type in new[] { "5", "✅", "😀", "漢", "ก", "`x`" })
            {
                int Next() => box.GetPositionFromCharIndex(box.Text.IndexOf($"next{n}", StringComparison.Ordinal)).Y - box.GetPositionFromCharIndex(0).Y;
                int at = Enumerable.Range(0, box.TextLength).Where(i => box.Text[i] == '@').ElementAt(n) + 1;
                box.Select(at, 0); Settle();
                int before = Next();
                box.SelectedText = type; Settle();
                int after = Next();
                box.Select(at, type.Length); box.SelectedText = ""; Settle();
                if (after != before) moved.Add($"{blocks[n]} + {type}: {after - before}");
            }
        Assert.AreEqual("", string.Join("; ", moved));
    }, string.Concat(blocks.Select((b, i) => $"{b}\nnext{i}\n\n")), new(700, 500), ext: ext);

    [TestMethod] public void Typing_in_a_markdown_line_moves_nothing_below() => HeightsStay(".md", "word@", "# head@", "## second@", "### third@", "- item@", "1. one@", "> quote@", "**bold@**");

    [TestMethod] public void Typing_in_a_plain_line_moves_nothing_below() => HeightsStay(".txt", "word@", "more@");

    [TestMethod] public void Typing_in_a_table_moves_nothing_below() => HeightsStay(".md", "| aaa | b |\n|---|---|\n| c@ | d |", "- i\n  | a@ | b |\n  |---|---|\n  | c | d |");
}
