namespace Twin;

// Media (GLOSSARY): tiles as wide as they can be beside a narrow list of folders, both of the same place. Its rules: what the narrow list shows, when it begins and
// ends, where it can go. Pure; the panels (PaneView.Media) carry it out. Tests: tests/MediaBrowseTests.cs.

// What the narrow list beside the tiles shows. All = it is an ordinary list; Folders = beside the tiles; Media = beside the view of a picture or video.
internal enum Beside { All, Folders, Media }

internal static class MediaBrowse
{
    // What that list does not show (an item that is being named stays).
    public static bool PutAside(Entry e, Beside shows) => shows != Beside.All && !(e.IsUp || e.IsDir || e.IsDrive || e.IsNew || shows == Beside.Media && Media.Is(e));

    // on: it is Media now; narrow: the list beside the tiles has room for the names only; ended: it was ended while that list was narrow, and the list has been so since.
    //   Commanded   Media          Unenlarged   not Media
    //   Resized     a wide list: not Media; a narrow one: Media, unless it was ended there
    public static bool After(NotesCause cause, bool on, bool narrow, bool ended) => cause switch
    {
        NotesCause.Commanded => true,
        NotesCause.Unenlarged => false,
        NotesCause.Resized => narrow && (on || !ended),
        _ => on,
    };

    // Going to another place keeps it, except into an archive, which has no tiles.
    public static bool Goes(LocationKind to) => to != LocationKind.Zip;
}
