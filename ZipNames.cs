using System.Runtime.InteropServices;
using System.Text;

namespace Twin;

// How the names in an archive are read when it does not say that they are UTF-8. Programs do both: some write UTF-8 without saying so, the older
// ones (also Windows' own tar) the code page of the command line. Two different names must never look the same here: one of the files would be lost.
internal sealed class ZipNames : Encoding
{
    public static readonly ZipNames Any = new(GetOEMCP());
    private static readonly UTF8Encoding Strict = new(false, true);
    private readonly Encoding _old;

    public ZipNames(int page)
    {
        try { _old = CodePagesEncodingProvider.Instance.GetEncoding(page == 65001 ? 437 : page) ?? Latin1; } catch { _old = Latin1; }      // (65001: Windows itself set to UTF-8)
    }

    private string Read(byte[] bytes, int index, int count)
    {
        var name = bytes.AsSpan(index, count);
        try { return Strict.GetString(name); } catch (DecoderFallbackException) { }
        var s = _old.GetString(name);
        return name.SequenceEqual(_old.GetBytes(s)) ? s : Latin1.GetString(name);      // what this code page has no letter for
    }

    public override string GetString(byte[] bytes, int index, int count) => Read(bytes, index, count);
    public override int GetCharCount(byte[] bytes, int index, int count) => Read(bytes, index, count).Length;
    public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex) { var s = Read(bytes, byteIndex, byteCount); s.CopyTo(0, chars, charIndex, s.Length); return s.Length; }
    public override int GetMaxCharCount(int byteCount) => byteCount + 1;
    // names are always written as UTF-8
    public override int GetByteCount(char[] chars, int index, int count) => UTF8.GetByteCount(chars, index, count);
    public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex) => UTF8.GetBytes(chars, charIndex, charCount, bytes, byteIndex);
    public override int GetMaxByteCount(int charCount) => UTF8.GetMaxByteCount(charCount);

    [DllImport("kernel32.dll")] private static extern int GetOEMCP();
}
