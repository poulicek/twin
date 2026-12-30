namespace Twin;

// How long a text is, for the foot of its view: its lines (empty ones at the end are none) and its characters, without line ends; an emoji of two units is one. Pure. Tests: tests/TextLengthTests.cs.
internal static class TextLength
{
    public static string Say(string text)
    {
        int lines = 1, end = text.Length, characters = 0;
        while (end > 0 && text[end - 1] == '\n') end--;
        for (int i = 0; i < end; i++)
            if (text[i] == '\n') lines++;
            else if (!char.IsLowSurrogate(text[i])) characters++;
        return $"{lines:N0} line{(lines == 1 ? "" : "s")}  ·  {characters:N0} character{(characters == 1 ? "" : "s")}";
    }
}
