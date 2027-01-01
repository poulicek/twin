namespace Twin;

// Two panels of one place (GLOSSARY: Browsing): a narrow list of everything in it and, in the other panel, the tiles of its pictures and videos, seen while the list's
// cursor is on "..". When tiles that are enlarged begin that, and when it ends. Pure; the panels (PaneView.Pair) carry it out. Tests: tests/TilePairTests.cs.
internal static class TilePair
{
    // on: the tiles have such a list beside them; narrow: the panel beside them has room for the names only; ended: it was ended while that list was narrow, and the list has been so since.
    //   Commanded   begins         Unenlarged   ends
    //   Resized     a wide list: ends; a narrow one: begins, unless it was ended there
    public static bool After(WidthCause cause, bool on, bool narrow, bool ended) => cause switch
    {
        WidthCause.Commanded => true,
        WidthCause.Unenlarged => false,
        WidthCause.Resized => narrow && (on || !ended),
        _ => on,
    };
}
