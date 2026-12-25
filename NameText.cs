namespace Twin;

// File names with tabular digits. Segoe UI Variable Text (the font of the app on Windows 11) has proportional digits, so "202603" and "202611" do not line up;
// Segoe UI has digits of one width (as OneDrive on the web shows them). A name is drawn in runs: digits in Segoe UI, the rest in the font of the list.
internal static class NameText
{
    private const string Tabular = "Segoe UI";
    private const TextFormatFlags Measure = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
    private static readonly Dictionary<(float, FontStyle), Font> Fonts = new();      // (a font that was drawn with is not disposed)

    // The text cut into runs of digits and of everything else, in order.
    public static List<(string Text, bool Digits)> Runs(string s)
    {
        var runs = new List<(string, bool)>();
        for (int i = 0; i < s.Length;)
        {
            bool d = IsDigit(s[i]); int j = i + 1;
            while (j < s.Length && IsDigit(s[j]) == d) j++;
            runs.Add((s[i..j], d)); i = j;
        }
        return runs;
    }

    private static bool IsDigit(char c) => c is >= '0' and <= '9';

    private static bool Applies(string text) => Ui.Text != Tabular && text.Any(IsDigit);

    private static Font TabularOf(Font f)
    {
        if (!Fonts.TryGetValue((f.Size, f.Style), out var t)) Fonts[(f.Size, f.Style)] = t = new Font(Tabular, f.Size, f.Style, f.Unit);
        return t;
    }

    // Runs are measured once: a name full of digits has many, and all names are drawn again at every step of the cursor. By font object (a new size is a new
    // font), started anew when there are too many. Only the UI thread draws names.
    private static readonly Dictionary<Font, Dictionary<string, int>> Widths = new(ReferenceEqualityComparer.Instance);
    private static int _measured;
    private const int MostMeasured = 20000;

    // Width of a run including a trailing space (a measure of text alone leaves it out).
    private static int Wide(Graphics g, string run, Font f)
    {
        if (Widths.TryGetValue(f, out var known) && known.TryGetValue(run, out int w)) return w;
        w = Measured(g, run, f);
        if (++_measured > MostMeasured) { Widths.Clear(); _measured = 1; known = null; }
        if (known == null) Widths[f] = known = new(StringComparer.Ordinal);
        return known[run] = w;
    }

    private static int Measured(Graphics g, string run, Font f) => TextRenderer.MeasureText(g, run + "|", f, Size.Empty, Measure).Width - TextRenderer.MeasureText(g, "|", f, Size.Empty, Measure).Width;

    public static int Width(Graphics g, string text, Font f)
    {
        if (text.Length == 0) return 0;
        if (!Applies(text)) return TextRenderer.MeasureText(g, text, f, Size.Empty, Measure).Width;
        var tab = TabularOf(f);
        return Runs(text).Sum(r => Wide(g, r.Text, r.Digits ? tab : f));
    }

    // Like TextRenderer.DrawText(.., Gfx.Cell): one line, vertically centred, "…" at the end when it does not fit.
    public static void Draw(Graphics g, string text, Font f, Rectangle r, Color c)
    {
        if (!Applies(text)) { TextRenderer.DrawText(g, text, f, r, c, Gfx.Cell); return; }
        var tab = TabularOf(f); int x = r.X;
        foreach (var (run, digits) in Runs(text))
        {
            var font = digits ? tab : f; int w = Wide(g, run, font);
            if (x + w > r.Right) { TextRenderer.DrawText(g, run, font, new Rectangle(x, r.Y, Math.Max(0, r.Right - x), r.Height), c, Gfx.Cell); return; }
            TextRenderer.DrawText(g, run, font, new Rectangle(x, r.Y, w + 4, r.Height), c, Gfx.Cell & ~TextFormatFlags.EndEllipsis);
            x += w;
        }
    }
}
