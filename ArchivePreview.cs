using System.Collections.Concurrent;

namespace Twin;

// What the preview card and the F3 view need of a file inside an archive: a temporary copy on the disk (thumbnails, books) or its beginning
// (texts, TextFile). Nothing of it is ever written back. Tests: tests/ArchivePreviewTests.cs.
internal static class ArchivePreview
{
    // A larger file is not unpacked just because the cursor is on it. (A text is read only at its beginning: no limit.)
    public const long MaxCopy = 64L << 20;

    public static bool Is(string path) => !OnlinePath.Is(path) && ZipPath.Inside(path) != null;

    public static bool TooLarge(Entry e, string path) => e.Size > MaxCopy && Is(path);

    private static readonly ConcurrentDictionary<string, string> Made = new(StringComparer.OrdinalIgnoreCase);

    // The path itself, or for a file inside an archive its copy (unpacked once). Blocks: for a pool thread; throws when it cannot be unpacked.
    public static string Local(string path)
    {
        if (OnlinePath.Is(path) || ZipPath.Inside(path) is not { } at) return path;
        var key = $"{at.Zip}|{File.GetLastWriteTimeUtc(at.Zip).Ticks}|{at.Inner}";
        if (Made.TryGetValue(key, out var had) && File.Exists(had)) return had;
        return Made[key] = ZipOps.CopyToOpen(at.Zip, at.Inner);
    }
}
