namespace Twin;

// Which lines of an edited text are not as they were when it was opened: the fewest that explain the difference, so that a line put in does not make
// those under it changed. Pure. Tests: tests/ChangedLinesTests.cs.
internal static class ChangedLines
{
    private const int Most = 600;      // lines put in and taken out that are still told apart exactly (asked after every key)

    // Stretches of `now`, from the top; Count 0: lines are missing before the line First (which may be the one behind the last).
    public static List<(int First, int Count)> Of(string[] before, string[] now)
    {
        int head = 0, tail = 0;
        while (head < before.Length && head < now.Length && before[head] == now[head]) head++;
        while (tail < before.Length - head && tail < now.Length - head && before[^(tail + 1)] == now[^(tail + 1)]) tail++;
        var (same, cut) = Compare(before.AsSpan(head, before.Length - head - tail), now.AsSpan(head, now.Length - head - tail));

        var res = new List<(int First, int Count)>();
        for (int i = 0; i <= same.Length; i++)
        {
            int from = i;
            bool missing = cut[i];
            while (i < same.Length && !same[i]) missing |= cut[++i];
            if (i > from || missing) res.Add((head + from, i - from));
        }
        return res;
    }

    // Same: the line of `b` was there. Cut: before that line of `b` (or behind its last) some of `a` are missing. (Myers' shortest way from one to the other.)
    private static (bool[] Same, bool[] Cut) Compare(ReadOnlySpan<string> a, ReadOnlySpan<string> b)
    {
        var same = new bool[b.Length];
        var cut = new bool[b.Length + 1];
        if (a.Length == 0) return (same, cut);
        if (b.Length == 0) { cut[0] = true; return (same, cut); }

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
                Back(reached, a.Length, b.Length, same, cut);
                return (same, cut);
            }
        }

        // too much is different: as many lines as before are compared one by one, else a line that was anywhere counts as unchanged
        var known = new HashSet<string>(a.ToArray());
        for (int i = 0; i < b.Length; i++) same[i] = a.Length == b.Length ? a[i] == b[i] : known.Contains(b[i]);
        return (same, cut);
    }

    // Is the diagonal k reached from the one above it (a line of `b` put in), not from the one below (a line of `a` taken out)?
    private static bool Down(int[] before, int d, int k) => k == -d || k != d && before[k + d - 2] < before[k + d];

    private static void Back(List<int[]> reached, int x, int y, bool[] same, bool[] cut)
    {
        for (int d = reached.Count - 1; d >= 0; d--)
        {
            int k = x - y;
            bool down = d > 0 && Down(reached[d - 1], d, k);
            int fromX = d == 0 ? 0 : down ? reached[d - 1][k + d] : reached[d - 1][k + d - 2], fromY = d == 0 ? 0 : fromX - (down ? k + 1 : k - 1);
            while (x > fromX + (d > 0 && !down ? 1 : 0) && y > fromY + (down ? 1 : 0)) { x--; y--; same[y] = true; }
            if (d > 0 && !down) cut[y] = true;
            (x, y) = (fromX, fromY);
        }
    }
}
