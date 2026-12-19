namespace Twin;

// What the list holds while the tiles view is on: only pictures and videos (GLOSSARY: Tiles view), the whole listing kept aside for the way back.
// Pure; PaneTiles carries it out. Tests: tests/MediaViewTests.cs.
internal static class MediaView
{
    // Entering: marks on what is left out go (the commands work on what is shown); the list keeps the pictures and videos.
    public static void Enter(List<Entry> items)
    {
        foreach (var e in items) if (!Media.Is(e)) e.Sel = false;
        items.RemoveAll(e => !Media.Is(e));
    }

    // Leaving: the kept listing in its order, its other items as they were, its pictures as they are now (with their marks; those gone meanwhile stay gone),
    // then the pictures that came while the tiles were shown.
    public static List<Entry> Leave(IEnumerable<Entry> kept, IEnumerable<Entry> shown)
    {
        var now = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var e in shown) now.TryAdd(PaneList.Key(e), e);
        var all = new List<Entry>();
        foreach (var e in kept)
        {
            if (!Media.Is(e)) all.Add(e);
            else if (now.Remove(PaneList.Key(e), out var still)) all.Add(still);
        }
        all.AddRange(now.Values);
        return all;
    }
}
