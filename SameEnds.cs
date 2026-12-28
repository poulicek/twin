namespace Twin;

// How much two versions of a text have in common at their beginning and at their end (never more than the shorter one is long): between them lies what has
// changed. Of characters, lines, or keys of lines. Pure. Tests: tests/MovedLinesTests.cs.
internal readonly record struct SameEnds(int Head, int Tail)
{
    public static SameEnds Of<T>(ReadOnlySpan<T> old, ReadOnlySpan<T> now, int most = int.MaxValue) where T : IEquatable<T>
    {
        int head = Math.Min(most, old.CommonPrefixLength(now)), tail = 0, left = Math.Min(old.Length, now.Length) - head;
        while (tail < left && old[old.Length - 1 - tail].Equals(now[now.Length - 1 - tail])) tail++;
        return new(head, tail);
    }

    public static SameEnds Of(string old, string now) => Of(old.AsSpan(), now.AsSpan());
}
