using System.Globalization;
using System.Text;

namespace Twin;

// A file as text: which files are taken for it, their bytes as characters. Knows nothing about drawing: what shows or edits a text starts here.
// Text is as in the file (line ends and tabs too) and Encoding writes it back with the same mark, so that a whole file (not Cut) can be saved as it was.
// Note: said instead of the text (not text, cannot be read). Tests: tests/TextFileTests.cs.
internal sealed record TextFile(string Text, Encoding Encoding, bool Cut = false, string Note = "")
{
    public const int PreviewBytes = 256 * 1024;
    private const FileAttributes Recall = (FileAttributes)0x440000;      // a file of a cloud service that is not on this disk: reading it fetches it

    // Shown and edited as Markdown: a text file, too.
    public static bool IsMarkdown(string path) => Path.GetExtension(path).ToLowerInvariant() is ".md" or ".markdown" or ".txt";

    // Of these the ones that become a .md file once Markdown is added (TextConvert).
    public static bool IsPlain(string path) => Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase);

    public static bool Offers(Entry e, string path) => (IsMarkdown(path) || EpubText.Is(path)) && !SlowStorage(e.Attr);      // (a book is only read)

    private static bool SlowStorage(FileAttributes a) => (a & FileAttributes.Offline) != 0 && (a & Recall) == 0;

    private static TextFile Instead(string note) => new("", new UTF8Encoding(false), Note: note);

    // Blocks: for a pool thread. `limit`: how much of the beginning is read.
    public static TextFile Load(string path, int limit = PreviewBytes)
    {
        try
        {
            if (OnlinePath.Is(path))
            {
                using var from = OnlineServices.Require(path).OpenRead(path);
                return Read(from, limit);
            }
            if (ZipPath.Inside(path) is { } packed) return ZipOps.Reading(packed.Zip, packed.Inner, from => Read(from, limit));
            if (SlowStorage(File.GetAttributes(path))) return Instead("Not on this PC");      // (the listing may be older than the file)
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Read(s, limit);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OnlineException) { return Instead(ex.Message); }
    }

    // By the byte order mark; without one UTF-8, else the ANSI code page of Windows. Zero bytes without a mark: not text.
    public static TextFile Read(Stream s, int limit = PreviewBytes)
    {
        var buffer = new byte[limit + 1];
        int n = s.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        bool cut = n > limit;
        ReadOnlySpan<byte> bytes = buffer.AsSpan(0, Math.Min(n, limit));
        if (bytes.StartsWith("\uFEFF"u8)) return Of(Encoding.UTF8, bytes[3..], cut);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Of(Encoding.Unicode, bytes[2..], cut);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Of(Encoding.BigEndianUnicode, bytes[2..], cut);
        if (bytes.Contains((byte)0)) return Instead("Not a text file");
        try { return Of(new UTF8Encoding(false, true), bytes, cut); }
        catch (DecoderFallbackException) { return Of(CodePagesEncodingProvider.Instance.GetEncoding(CultureInfo.CurrentCulture.TextInfo.ANSICodePage) ?? Encoding.Latin1, bytes, cut); }
    }

    // Of a cut file the last, halved character is left out.
    private static TextFile Of(Encoding enc, ReadOnlySpan<byte> bytes, bool cut)
    {
        var chars = new char[enc.GetMaxCharCount(bytes.Length)];
        return new(new string(chars, 0, enc.GetDecoder().GetChars(bytes, chars, flush: !cut)), enc, cut);
    }
}
