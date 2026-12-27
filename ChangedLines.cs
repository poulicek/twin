namespace Twin;

// `Count` lines from the line `First` stand where `WasCount` lines from `Was` of the old text stood. Count 0: lines are missing before the line First (which
// may be the one behind the last); WasCount 0: they are new.
internal readonly record struct LineChange(int First, int Count, int Was, int WasCount);

// Which lines of an edited text are not as they were when it was opened: the fewest that explain the difference, so that a line put in does not make
// those under it changed; and the text with some of the changes taken back. Pure. Tests: tests/ChangedLinesTests.cs.
internal static class ChangedLines
{
    private const int Most = 600;      // lines put in and taken out that are still told apart exactly (asked after every key)

    // From the top, never two beside each other.
    public static List<LineChange> Of(string[] before, string[] now)
    {
        int head = 0, tail = 0;
        while (head < before.Length && head < now.Length && before[head] == now[head]) head++;
        while (tail < before.Length - head && tail < now.Length - head && before[^(tail + 1)] == now[^(tail + 1)]) tail++;
        int had = before.Length - head - tail;
        var was = Compare(before.AsSpan(head, had), now.AsSpan(head, now.Length - head - tail));

        var res = new List<LineChange>();
        for (int i = 0, old = 0; i <= was.Length; i++)
        {
            int from = i;
            while (i < was.Length && was[i] < 0) i++;
            int next = i < was.Length ? was[i] : had;
            if (i > from || next > old) res.Add(new(head + from, i - from, head + old, next - old));
            old = next + 1;
        }
        return res;
    }

    // The new text with these changes (of `Of`, from the top) taken back.
    public static string Undo(string[] before, string[] now, IEnumerable<LineChange> changes)
    {
        var res = new List<string>();
        int at = 0;
        foreach (var c in changes)
        {
            res.AddRange(now[at..c.First]);
            res.AddRange(before.AsSpan(c.Was, c.WasCount));
            at = c.First + c.Count;
        }
        res.AddRange(now[at..]);
        return string.Join('\n', res);
    }

    // The one line `line` of a change (null: which of the old lines it was cannot be told, their number is another).
    public static LineChange? Single(LineChange change, int line) =>
        change.Count == change.WasCount && line >= change.First && line < change.First + change.Count ? new(line, 1, change.Was + line - change.First, 1) : null;

    // What can be taken back of the changes marked at one place (more than one: under a folded item), `line` the one pointed at.
    public static List<(string Label, LineChange[] Changes)> Offers(IReadOnlyList<LineChange> there, int line)
    {
        var change = there[0];
        if (there.Count > 1) return [("Undo the changes under this item", there.ToArray())];
        if (change.Count == 0) return [(change.WasCount == 1 ? "Bring back the deleted line" : $"Bring back the {change.WasCount} deleted lines", [change])];
        if (change.WasCount == 0) return [(change.Count == 1 ? "Remove the added line" : $"Remove the {change.Count} added lines", [change])];
        if (change.Count == 1) return [("Undo the change of this line", [change])];
        var all = ($"Undo the change of all {change.Count} lines", new[] { change });
        return Single(change, line) is { } one ? [("Undo the change of this line", [one]), all] : [all];
    }

    // For each line of `b` which one of `a` it is (-1: none), in their order. (Myers' shortest way from one to the other.)
    private static int[] Compare(ReadOnlySpan<string> a, ReadOnlySpan<string> b)
    {
        var was = new int[b.Length];
        Array.Fill(was, -1);
        if (a.Length == 0 || b.Length == 0) return was;

        // reached[d][k + d]: how far in `a` one gets with d lines put in or taken out, on the diagonal k = x - y
        var reached = new List<int[]>();
        for (int d = 0; d <= Math.Min(Most, a.Length + b.Length); d++)
        {
            var row = new int[2 * d + 1];
            reached.Add(row);
            for (int k = -d; k <= d; k += 2)
            {
                int x = d == 0 ? 0 : Down(reached[d - 1], d, k) ? reached[d - 1][k + d] : reached[d - 1][k + d - 2] + 1, y = x - k;
                while (x < a.Length && y < b.Length && x >= 0 && y >= 0 && a[x] == b[y]) { x++; y++; }
                row[k + d] = x;
                if (x < a.Length || y < b.Length) continue;
                Back(reached, a.Length, b.Length, was);
                return was;
            }
        }

        // too much is different: as many lines as before are compared one by one, else each is the next one like it, if that is not far
        if (a.Length == b.Length) { for (int i = 0; i < b.Length; i++) if (a[i] == b[i]) was[i] = i; return was; }
        var places = new Dictionary<string, List<int>>();
        for (int i = 0; i < a.Length; i++) { if (!places.TryGetValue(a[i], out var at)) places[a[i]] = at = new(); at.Add(i); }
        for (int i = 0, next = 0; i < b.Length; i++)
        {
            if (!places.TryGetValue(b[i], out var at)) continue;
            int n = at.BinarySearch(next);
            if (n < 0) n = ~n;
            if (n == at.Count || at[n] - next > Most) continue;
            was[i] = at[n]; next = at[n] + 1;
        }
        return was;
    }

    // Is the diagonal k reached from the one above it (a line of `b` put in), not from the one below (a line of `a` taken out)?
    private static bool Down(int[] before, int d, int k) => k == -d || k != d && before[k + d - 2] < before[k + d];

    private static void Back(List<int[]> reached, int x, int y, int[] was)
    {
        for (int d = reached.Count - 1; d >= 0; d--)
        {
            int k = x - y;
            bool down = d > 0 && Down(reached[d - 1], d, k);
            int fromX = d == 0 ? 0 : down ? reached[d - 1][k + d] : reached[d - 1][k + d - 2], fromY = d == 0 ? 0 : fromX - (down ? k + 1 : k - 1);
            while (x > fromX + (d > 0 && !down ? 1 : 0) && y > fromY + (down ? 1 : 0)) { x--; y--; was[y] = x; }
            (x, y) = (fromX, fromY);
        }
    }
}
