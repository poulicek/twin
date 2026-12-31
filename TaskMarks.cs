namespace Twin;

internal enum TaskState { None, Open, Done }

// Which emoji in place of an item's bullet make it a task: a square is one to be done, a check mark one that is done. Pure; TextEditor.Tasks draws them and
// completes one by a click. Tests: tests/TaskMarksTests.cs.
internal static class TaskMarks
{
    public const string Open = "🔳", Done = "✅";

    public static TaskState Of(string emoji) => emoji.TrimEnd('\uFE0F') switch
    {
        "🔳" or "🔲" or "⬜" or "⬛" or "◻" or "◼" or "◽" or "◾" or "▫" or "▪" or "☐" => TaskState.Open,
        "✅" or "☑" or "✔" => TaskState.Done,
        _ => TaskState.None,
    };

    public static TaskState Of(MdLine l) => l.Sign is { } s ? Of(l.Text.Substring(s.Start, s.Length)) : TaskState.None;

    // The open task becomes a done one, the cursor where its words begin. Null: it is none.
    public static MdChange? Complete(MdLine l) =>
        Of(l) == TaskState.Open && l.Sign is { } s ? new(l.Start + s.Start, s.Length, Done, l.Start + s.End - s.Length + Done.Length, 0) : null;

    // The mark (with what of the spaces behind it comes along) of an item begun after one with this mark: a task still to be done after a done one.
    public static string Next(string mark, int length) => Of(mark[..length]) == TaskState.Done ? Open + mark[length..] : mark;

    // The lines shown fainter: those of the done tasks with their own further lines (not the items under them, which may be open still).
    public static HashSet<int> Faint(IReadOnlyList<MdLine> lines)
    {
        var faint = new HashSet<int>();
        for (int i = 0; i < lines.Count; i++)
            if (Of(lines[i]) == TaskState.Done || lines[i].Block == MdBlock.Continuation && faint.Contains(i - 1)) faint.Add(i);
        return faint;
    }
}
