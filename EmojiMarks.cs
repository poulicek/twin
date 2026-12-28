namespace Twin;

// The emoji offered in a text, the first nine with Ctrl+1 … 9 in this order. In Markdown one stands in place of an item's bullet (MdLine.Sign): it is set, exchanged
// or, the same one again, taken away. Pure. Tests: tests/EmojiMarksTests.cs.
internal static class EmojiMarks
{
    public static readonly (string Emoji, string Label)[] All =
    {
        ("🔳", "To do"), ("✅", "Done"), ("⏳", "Waiting"), ("❌", "Rejected"), ("❔", "Question"), ("❗", "Important"), ("💡", "Idea"), ("🐞", "Bug"), ("👉", "Point"), ("➕", "Plus"), ("➖", "Minus"),
    };

    public const string Bullet = "";      // no emoji: the item has its plain bullet

    // Ctrl+1 … 9: which of them (-1: none).
    public static int Of(Keys key) => key >= (Keys.Control | Keys.D1) && key <= (Keys.Control | Keys.D9) ? key - (Keys.Control | Keys.D1) : -1;

    // The cursor where the words of a list item begin (else null). Words: that place, behind an emoji that stands for the bullet. Number: where the
    // number of a numbered item stands (-1: a bulleted one). Mark: the number or that emoji (null: the plain bullet).
    public static (int Words, int Number, string? Mark)? At(IReadOnlyList<MdLine> lines, int caret)
    {
        var l = lines.LastOrDefault(x => x.Start <= caret);
        if (l == null || l.Block is not (MdBlock.Bullet or MdBlock.Number)) return null;
        var item = MarkdownStyle.Item.Match(l.Text);
        var (from, sign) = Parts(l);
        bool number = l.Block == MdBlock.Number;
        if (number) sign = null;      // (the number is its mark: an emoji there is a word of it)
        int words = l.Start + (sign?.End ?? from);
        if (caret != words && caret != l.Start + from && caret != l.Start + item.Length) return null;
        if (number) return (l.Start + item.Length, l.Start + item.Groups[2].Index, item.Groups[2].Value);
        return (words, -1, sign is { } s ? l.Text.Substring(s.Start, s.Length) : null);
    }

    // Is the item of the cursor's line still without words (an emoji in place of its bullet and a task's box are none)? Its mark is then a button by itself.
    public static bool Empty(IReadOnlyList<MdLine> lines, int caret) =>
        At(lines, caret) is { } item && lines.Last(l => l.Start <= caret) is var line && Task.Replace(line.Text[(item.Words - line.Start)..], "", 1).Trim().Length == 0;

    private static readonly System.Text.RegularExpressions.Regex Task = new(@"^\s*\[[ xX]\]");

    // Where the words begin (behind the box of a task) and the emoji there.
    private static (int From, MdSign? Sign) Parts(MdLine l)
    {
        int from = MarkdownStyle.Item.Match(l.Text).Length;
        var rest = l.Text.AsSpan(from);
        if (rest.StartsWith("[ ] ") || rest.StartsWith("[x] ") || rest.StartsWith("[X] ")) from += 4;
        return (from, MarkdownStyle.Sign(l.Text, from, l.Runs));
    }

    // A numbered item with the cursor where its words begin becomes a bulleted one for the mark. Every bulleted item the cursor or the selection reaches is marked; where there is none the emoji is typed. Text of a Markdown file is never lost.
    public static MdChange Put(string text, int start, int length, string emoji, bool markdown)
    {
        if (!markdown) return new(start, length, emoji, start + emoji.Length, 0);
        if (length == 0 && At(MarkdownStyle.Of(text), start) is { Number: >= 0 } && MarkdownEdit.Apply(text, start, 0, MdCmd.Bullet) is { } bullet)
        {
            var bulleted = text.Remove(bullet.Start, bullet.Length).Insert(bullet.Start, bullet.Text);
            // (an emoji its words begin with already stays: nothing is taken away here)
            if (At(MarkdownStyle.Of(bulleted), bullet.SelStart) is { Mark: { } has } && has == emoji) return bullet;
            var marked = Put(bulleted, bullet.SelStart, 0, emoji, markdown);
            return MarkdownEdit.Change(text, bulleted.Remove(marked.Start, marked.Length).Insert(marked.Start, marked.Text), marked.SelStart, marked.SelLength);
        }
        int last = start + Math.Max(0, length - 1);
        var items = MarkdownStyle.Of(text).Where(l => l.Block == MdBlock.Bullet && l.Start <= last && l.Start + l.Text.Length >= start)
            .Select(l => (Line: l, Parts: Parts(l))).ToList();
        if (items.Count == 0) return new(start, 0, emoji, start + emoji.Length, 0);
        bool Has((MdLine Line, (int From, MdSign? Sign) Parts) i) => i.Parts.Sign is { } s && i.Line.Text.Substring(s.Start, s.Length) == emoji;
        bool off = emoji == Bullet || items.All(Has);

        var all = text;
        int a = start, b = start + length;
        for (int k = items.Count - 1; k >= 0; k--)      // (from the end: the places before stay)
        {
            var (l, (from, sign)) = items[k];
            int at = l.Start + (sign?.Start ?? from), remove = sign is { } s ? (off ? s.End - s.Start : s.Length) : 0;
            var insert = off ? "" : sign == null ? emoji + " " : emoji;
            // a bare cursor before the words goes behind the emoji: what is typed next belongs to the words
            if (length == 0 && !off && a >= l.Start && a <= l.Start + (sign?.End ?? from)) a = b = sign is { } old ? at + insert.Length + old.End - old.Start - old.Length : at + insert.Length;
            else { a = Moved(a, at, remove, insert.Length); b = Moved(b, at, remove, insert.Length); }
            all = all.Remove(at, remove).Insert(at, insert);
        }
        return MarkdownEdit.Change(text, all, a, b - a);
    }

    // The items reached become numbers, without the emoji that stood for their bullets. Null: nothing to change.
    public static MdChange? Number(string text, int start, int length)
    {
        if (length == 0 && At(MarkdownStyle.Of(text), start) is { Number: >= 0 }) return null;      // (it is one)
        var plain = Put(text, start, length, Bullet, markdown: true);
        var bare = text.Remove(plain.Start, plain.Length).Insert(plain.Start, plain.Text);
        if (MarkdownEdit.Apply(bare, plain.SelStart, plain.SelLength, MdCmd.Number) is not { } c) return null;
        return MarkdownEdit.Change(text, bare.Remove(c.Start, c.Length).Insert(c.Start, c.Text), c.SelStart, c.SelLength);
    }

    // The cursor before the first word of a line of plain words (or of an empty one): a list can begin there.
    public static bool Starts(IReadOnlyList<MdLine> lines, int caret) =>
        lines.LastOrDefault(x => x.Start <= caret) is { Block: MdBlock.Text } l && caret == l.Start + l.Text.Length - l.Text.TrimStart().Length;

    // The menu offers lists and their marks only there: at the start of an item's words or of a line of plain words.
    public static bool Lists(IReadOnlyList<MdLine> lines, int caret) => At(lines, caret) != null || Starts(lines, caret);

    // Such a line made a bulleted item, with the emoji (or Bullet).
    public static MdChange? Begin(string text, int caret, string emoji)
    {
        if (MarkdownEdit.Apply(text, caret, 0, MdCmd.Bullet) is not { } c) return null;
        var item = text.Remove(c.Start, c.Length).Insert(c.Start, c.Text);
        var marked = Put(item, c.SelStart, 0, emoji, markdown: true);
        return MarkdownEdit.Change(text, item.Remove(marked.Start, marked.Length).Insert(marked.Start, marked.Text), marked.SelStart, 0);
    }

    // The command for bulleted or numbered lists where items with an emoji are reached: the emoji goes, as with the menu. Null: there is none, the
    // command does what it always does.
    public static MdChange? Command(string text, int start, int length, MdCmd cmd)
    {
        if (cmd is not (MdCmd.Bullet or MdCmd.Number)) return null;
        int last = start + Math.Max(0, length - 1);
        if (!MarkdownStyle.Of(text).Any(l => l.Block == MdBlock.Bullet && l.Start <= last && l.Start + l.Text.Length >= start && Parts(l).Sign != null)) return null;
        return cmd == MdCmd.Bullet ? Put(text, start, length, Bullet, markdown: true) : Number(text, start, length);
    }

    private static int Moved(int p, int at, int remove, int insert) => p < at ? p : p >= at + remove ? p - remove + insert : at + insert;
}
