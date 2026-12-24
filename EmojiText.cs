using System.Globalization;
using System.Text;

namespace Twin;

// Which stretches of a text are emoji to be shown in colour, as Unicode says it: a character that is a picture by itself (😀), or one that is made a
// picture by the selector behind it (❤ + U+FE0F); with its skin colour and everything joined to it, one stretch. A sign that is text by default (☺, ©)
// stays text, and so do country flags, for which Windows has no pictures, and keys (1 + U+FE0F U+20E3), to which the rich edit box gives only the room of
// the digit. Pure. Tests: tests/EmojiTextTests.cs.
internal static class EmojiText
{
    private const int Longest = 64;      // characters looked at before the stretch asked for: one that begins there is found whole

    // Emoji_Presentation without the letters of flags (U+1F1E6..1F1FF), first and last of each range
    private static readonly int[] Pictures =
    {
        0x231A, 0x231B, 0x23E9, 0x23EC, 0x23F0, 0x23F0, 0x23F3, 0x23F3, 0x25FD, 0x25FE, 0x2614, 0x2615, 0x2648, 0x2653, 0x267F, 0x267F, 0x2693, 0x2693,
        0x26A1, 0x26A1, 0x26AA, 0x26AB, 0x26BD, 0x26BE, 0x26C4, 0x26C5, 0x26CE, 0x26CE, 0x26D4, 0x26D4, 0x26EA, 0x26EA, 0x26F2, 0x26F3, 0x26F5, 0x26F5,
        0x26FA, 0x26FA, 0x26FD, 0x26FD, 0x2705, 0x2705, 0x270A, 0x270B, 0x2728, 0x2728, 0x274C, 0x274C, 0x274E, 0x274E, 0x2753, 0x2755, 0x2757, 0x2757,
        0x2795, 0x2797, 0x27B0, 0x27B0, 0x27BF, 0x27BF, 0x2B1B, 0x2B1C, 0x2B50, 0x2B50, 0x2B55, 0x2B55,
        0x1F004, 0x1F004, 0x1F0CF, 0x1F0CF, 0x1F18E, 0x1F18E, 0x1F191, 0x1F19A, 0x1F201, 0x1F201, 0x1F21A, 0x1F21A, 0x1F22F, 0x1F22F, 0x1F232, 0x1F236,
        0x1F238, 0x1F23A, 0x1F250, 0x1F251, 0x1F300, 0x1F320, 0x1F32D, 0x1F335, 0x1F337, 0x1F37C, 0x1F37E, 0x1F393, 0x1F3A0, 0x1F3CA, 0x1F3CF, 0x1F3D3,
        0x1F3E0, 0x1F3F0, 0x1F3F4, 0x1F3F4, 0x1F3F8, 0x1F43E, 0x1F440, 0x1F440, 0x1F442, 0x1F4FC, 0x1F4FF, 0x1F53D, 0x1F54B, 0x1F54E, 0x1F550, 0x1F567,
        0x1F57A, 0x1F57A, 0x1F595, 0x1F596, 0x1F5A4, 0x1F5A4, 0x1F5FB, 0x1F64F, 0x1F680, 0x1F6C5, 0x1F6CC, 0x1F6CC, 0x1F6D0, 0x1F6D2, 0x1F6D5, 0x1F6D8,
        0x1F6DC, 0x1F6DF, 0x1F6EB, 0x1F6EC, 0x1F6F4, 0x1F6FC, 0x1F7E0, 0x1F7EB, 0x1F7F0, 0x1F7F0, 0x1F90C, 0x1F93A, 0x1F93C, 0x1F945, 0x1F947, 0x1F9FF,
        0x1FA70, 0x1FAFF,
    };

    // The emoji of text[from..to], also one that only begins or ends there.
    public static List<(int Start, int Length)> In(string text, int from, int to)
    {
        var found = new List<(int, int)>();
        (from, to) = (Math.Clamp(from, 0, text.Length), Math.Clamp(to, 0, text.Length));
        // from the line's start, or from not too far before
        int at = from;
        while (at > 0 && from - at < Longest && text[at - 1] != '\n') at--;
        if (at > 0 && at < text.Length && char.IsLowSurrogate(text[at])) at--;
        while (at < to)
        {
            // (most text is plain: only what can begin or carry a picture is taken apart)
            if (text[at] < 0x2000 && (at + 1 >= text.Length || text[at + 1] < 0x200D)) { at++; continue; }
            int length = StringInfo.GetNextTextElementLength(text.AsSpan(at));
            if (at + length > from && Is(text.AsSpan(at, length))) found.Add((at, length));
            at += length;
        }
        return found;
    }

    // Is this one character, as a reader counts them, a picture?
    private static bool Is(ReadOnlySpan<char> one)
    {
        if (Rune.DecodeFromUtf16(one, out var first, out int length) != System.Buffers.OperationStatus.Done) return false;
        char next = length < one.Length ? one[length] : '\0';
        if (next == '\uFE0E') return false;      // (asked for as text)
        if (next == '\uFE0F') return first.Value > 0x7F;
        if (Picture(first.Value)) return true;
        return first.Value > 0x7F && Rune.DecodeFromUtf16(one[length..], out var second, out _) == System.Buffers.OperationStatus.Done && second.Value is >= 0x1F3FB and <= 0x1F3FF;      // (a skin colour)
    }

    private static bool Picture(int c)
    {
        for (int i = 0; i < Pictures.Length; i += 2) if (c <= Pictures[i + 1]) return c >= Pictures[i];
        return false;
    }
}
