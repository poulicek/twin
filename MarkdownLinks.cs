namespace Twin;

internal readonly record struct MdLink(int From, int To, bool Child);      // two lines of a list; Child: To is the first item under From, else the next of its level

// Which items of a list are joined by a line: each with the next one of its level, and the first one under an item with that item. Whatever ends the list
// (a text, a heading, code) ends the lines, and bullets and numbers of one level apart by an empty line are two lists. Pure; TextEditor draws them (TextEditor.Look). Tests: tests/MarkdownLinksTests.cs.
internal static class MarkdownLinks
{
    public static List<MdLink> Of(List<MdLine> lines)
    {
        var links = new List<MdLink>();
        var open = new List<int>();      // the last item of each level: the place in the list is the level
        bool gap = false;      // an empty line since the last item
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (l.Block is MdBlock.Bullet or MdBlock.Number)
            {
                if (open.Count > l.Depth + 1) open.RemoveRange(l.Depth + 1, open.Count - l.Depth - 1);
                if (open.Count > l.Depth) { if (!gap || lines[open[l.Depth]].Block == l.Block) links.Add(new(open[l.Depth], i, false)); open[l.Depth] = i; }
                else
                {
                    if (open.Count > 0) links.Add(new(open[^1], i, true));
                    open.Add(i);
                }
                gap = false;
            }
            else if (l.Text.Trim().Length == 0) gap = true;
            else if (l.Block != MdBlock.Continuation && l.In == 0) open.Clear();
        }
        return links;
    }
}
