namespace Twin;

// One row of crumbs in the address bar, laid out: from which crumb on it is shown (the ones before hide behind the "..." button), where each crumb is.
// X / W hold an entry for every crumb; those before Start are not shown. End = where the last one ends.
internal readonly record struct CrumbRow(int Start, int CutX, int[] X, int[] W, int End);

// The address bar's crumbs and the wipe that changes them, as numbers: PaneView.DrawCrumbRow only draws what comes from here. Tests: tests/CrumbLayoutTests.cs.
internal static class CrumbLayout
{
    // widths: of each crumb with its padding. The first crumbs are hidden behind the "..." button (cutW wide) until the rest fits between left and limit;
    // the last crumb is always shown, cut short at the limit when it alone is too wide (never narrower than minW).
    // lastOnly (a narrow bar): the last crumb alone, without the button.
    public static CrumbRow Fit(IReadOnlyList<int> widths, int left, int limit, int sep, int cutW, int minW, bool lastOnly = false)
    {
        int n = widths.Count, avail = limit - left, start = 0;
        int Total() { int t = 0; for (int i = start; i < n; i++) t += widths[i] + (i > start ? sep : 0); return t + (start > 0 ? cutW : 0); }
        if (lastOnly) start = Math.Max(0, n - 1); else while (start < n - 1 && Total() > avail) start++;
        int x = left, cutX = -1;
        if (start > 0 && !lastOnly) { cutX = x; x += cutW; }
        var xs = new int[n]; var ws = new int[n];
        for (int i = start; i < n; i++)
        {
            if (i > start) x += sep;
            xs[i] = x; ws[i] = Math.Min(widths[i], Math.Max(minW, limit - x));
            x += ws[i];
        }
        return new(start, cutX, xs, ws, x);
    }

    // The wipe when the place changes: the crumbs from `common` on change (with the icon when nothing is common, from boxLeft).
    // mode 1 = the new part, uncovered from the left; 2 = the old part, covered from the right; 0 = no wipe. e = 0..1 of its time.
    // X0 / TailW: the part that changes; Shown: how much of it is visible now (a soft edge of `soft` pixels travels past the end); never past `right`.
    public static (int X0, int TailW, int Shown) Wipe(CrumbRow r, int count, int common, int mode, double e, int boxLeft, int sep, int soft, int right)
    {
        if (mode == 0) return (0, 0, 0);
        int first = Math.Max(common, r.Start);
        int x0 = common <= 0 ? boxLeft : first >= count ? r.End : first > r.Start ? r.X[first] - sep : r.X[first];
        int tail = Math.Max(0, r.End - x0);
        int wipe = (int)Math.Round((tail + soft) * e);
        int shown = Math.Min(mode == 1 ? wipe : tail + soft - wipe, right - x0);
        return (x0, tail, shown);
    }
}
